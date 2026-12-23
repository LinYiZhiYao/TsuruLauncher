using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;

namespace TsuruLauncher.Services.Network
{
    public class DownloadRequest
    {
        public string Url { get; set; } = string.Empty;
        public string DestinationPath { get; set; } = string.Empty;
        public string? Sha1 { get; set; }
        public long Size { get; set; }

        public DownloadRequest() { }
        public DownloadRequest(string url, string path, string? sha1 = null, long size = 0)
        {
            Url = url;
            DestinationPath = path;
            Sha1 = sha1;
            Size = size;
        }
    }

    public class DownloadService
    {
        private static readonly HttpClient _sharedHttpClient = CreateSharedHttpClient();
        private readonly HttpClient _httpClient;
        private readonly SemaphoreSlim _semaphore;

        private static HttpClient CreateSharedHttpClient()
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(3),
                MaxConnectionsPerServer = 128,
                ConnectTimeout = TimeSpan.FromSeconds(30),
                AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromMinutes(5)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TsuruLauncher/2.x");
            return client;
        }

        public DownloadService(int maxConcurrency = 64)
        {
            _httpClient = _sharedHttpClient;
            _semaphore = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        }

        public async Task<string> DownloadStringAsync(string url)
        {
            return await _httpClient.GetStringAsync(url);
        }

        public async Task DownloadFileAsync(string url, string path, string? expectedSha1 = null, IProgress<long>? progress = null, CancellationToken ct = default)
        {
            // Ensure directory exists
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // Check if file exists and is valid
            if (File.Exists(path))
            {
                 if (string.IsNullOrEmpty(expectedSha1) || VerifyFile(path, expectedSha1))
                 {
                     return; 
                 }
                 // Invalid file, delete and redownload
                 File.Delete(path);
            }

            string partialPath = path + ".partial";
            
            // Retry logic
            int maxRetries = 3;
            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    await DownloadInternalAsync(url, path, partialPath, progress, ct);
                    
                    // Verify after download
                    if (!string.IsNullOrEmpty(expectedSha1) && !VerifyFile(path, expectedSha1))
                    {
                        // Corruption? Delete and maybe retry without resume next time?
                        File.Delete(path);
                        if (File.Exists(partialPath)) File.Delete(partialPath);
                        throw new IOException($"SHA1 mismatch for {url}");
                    }
                    
                    return; // Success
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    if (i == maxRetries - 1) throw; // Rethrow on last attempt
                    await Task.Delay(1000 * (i + 1), ct); // Backoff
                }
            }
        }
        
        private async Task DownloadInternalAsync(string url, string finalPath, string partialPath, IProgress<long>? progress, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.IsWellFormedUriString(url, UriKind.Absolute))
                throw new ArgumentException($"无效的下载URL: {(url ?? "空")}");

            long startOffset = 0;
            if (File.Exists(partialPath))
            {
                startOffset = new FileInfo(partialPath).Length;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (startOffset > 0)
            {
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(startOffset, null);
            }

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            
            if (response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                 // Server doesn't like range, reset
                 startOffset = 0;
                 File.Delete(partialPath);
                 using var freshResponse = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                 freshResponse.EnsureSuccessStatusCode();
                 await SaveStream(freshResponse, partialPath, false, progress, ct);
            }
            else
            {
                response.EnsureSuccessStatusCode();
                // Some servers ignore the Range header and reply 200 with the FULL body.
                // In that case we must overwrite the partial file, not append to it,
                // otherwise the file ends up with duplicated content.
                bool append = startOffset > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                if (startOffset > 0 && !append && File.Exists(partialPath))
                {
                    startOffset = 0;
                    File.Delete(partialPath);
                }
                await SaveStream(response, partialPath, append, progress, ct);
            }

            File.Move(partialPath, finalPath, true);
        }

        private async Task SaveStream(HttpResponseMessage response, string path, bool append, IProgress<long>? progress, CancellationToken ct)
        {
            var expectedLength = response.Content.Headers.ContentLength;
            using var contentStream = await response.Content.ReadAsStreamAsync(ct);
            using var fileStream = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 65536, true);
            
            var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
            int bytesRead;
            long totalSavedInThisSession = 0;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    // 复用同一个 Linked CTS 并重设 30s 读超时，避免每个 64KB 块分配一次 CTS 与内核定时器
                    cts.CancelAfter(TimeSpan.FromSeconds(30));

                    try
                    {
                        bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, cts.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new TimeoutException("读取数据流超时（30秒内无数据）");
                    }

                    if (bytesRead <= 0) break;

                    await fileStream.WriteAsync(buffer, 0, bytesRead, ct);
                    totalSavedInThisSession += bytesRead;
                    progress?.Report(bytesRead);
                }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
            }

            // Final safety check if we have Content-Length (applies to both 200 full body and 206 partial range)
            if (expectedLength.HasValue && totalSavedInThisSession < expectedLength.Value)
            {
                throw new IOException($"下载不完整: 预期 {expectedLength.Value} 字节, 实际收到 {totalSavedInThisSession} 字节");
            }
        }

        /// <summary>
        /// 给「预筛选」用的哈希校验入口（VerifyFile 本身是私有的）。
        /// 预筛选必须能验证已存在文件，否则磁盘上损坏的 client.jar / library
        /// 会被当成已完成，永远不重修。
        /// </summary>
        internal bool VerifyFileInternal(string path, string expectedSha1) => VerifyFile(path, expectedSha1);
        private bool VerifyFile(string path, string expectedSha1)
        {
            try
            {
                using var sha1 = SHA1.Create();
                using var stream = File.OpenRead(path);
                var hash = sha1.ComputeHash(stream);
                var hashString = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                return hashString.Equals(expectedSha1, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public async Task DownloadBatchAsync(List<DownloadRequest> requests, IProgress<double> progress, IProgress<long>? byteProgress = null, CancellationToken ct = default)
        {
            int completedCount = 0;
            object lockObj = new object();

            var tasks = requests.Select(req => Task.Run(async () =>
            {
                await _semaphore.WaitAsync(ct);
                try
                {
                    await DownloadFileAsync(req.Url, req.DestinationPath, req.Sha1, byteProgress, ct);
                    // Only count successful downloads; a failed file rethrows below
                    // and should not inflate the progress.
                    Interlocked.Increment(ref completedCount);
                    progress.Report((double)completedCount / requests.Count);
                }
                finally
                {
                    _semaphore.Release();
                }
            }, ct));

            await Task.WhenAll(tasks);
        }
    }
}