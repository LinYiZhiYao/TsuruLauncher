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
            var candidateUrls = BuildFailoverUrls(url);

            // Retry logic with automatic Modrinth/CurseForge CDN <-> MCIM mirror failover
            int maxRetries = Math.Max(3, candidateUrls.Count + 1);
            for (int i = 0; i < maxRetries; i++)
            {
                string attemptUrl = candidateUrls[i % candidateUrls.Count];
                try
                {
                    await DownloadInternalAsync(attemptUrl, path, partialPath, progress, ct);
                    
                    // Verify after download
                    if (!string.IsNullOrEmpty(expectedSha1) && !VerifyFile(path, expectedSha1))
                    {
                        File.Delete(path);
                        if (File.Exists(partialPath)) File.Delete(partialPath);
                        throw new IOException($"SHA1 mismatch for {attemptUrl}");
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
                    // 切换镜像源时立即重试，避免不必要的等待；同源重试再退避
                    if (candidateUrls.Count <= 1 || i >= candidateUrls.Count - 1)
                        await Task.Delay(1000 * (i + 1), ct);
                }
            }
        }

        /// <summary>
        /// 为 Modrinth / CurseForge CDN 自动构造主备镜像候选列表（尊重 UseMcimMirror 设置，失败时无缝切换）。
        /// </summary>
        private static List<string> BuildFailoverUrls(string url)
        {
            var list = new List<string>(2);
            if (string.IsNullOrWhiteSpace(url))
            {
                list.Add(url);
                return list;
            }

            bool preferMirror = false;
            try { preferMirror = ConfigService.Instance.Settings.PreferModrinthMirror; } catch { }

            string? mirrorUrl = null;
            string? officialUrl = null;

            const string modrinthCdn = "https://cdn.modrinth.com/";
            const string mcimModrinthCdn = "https://mod.mcimirror.top/cdn/";
            const string cfEdgeCdn = "https://edge.forgecdn.net/";
            const string cfMediaCdn = "https://mediafilez.forgecdn.net/";
            const string mcimCfCdn = "https://mod.mcimirror.top/curseforge/cdn/";

            if (url.StartsWith(modrinthCdn, StringComparison.OrdinalIgnoreCase))
            {
                officialUrl = url;
                mirrorUrl = mcimModrinthCdn + url[modrinthCdn.Length..];
            }
            else if (url.StartsWith(mcimModrinthCdn, StringComparison.OrdinalIgnoreCase))
            {
                mirrorUrl = url;
                officialUrl = modrinthCdn + url[mcimModrinthCdn.Length..];
            }
            else if (url.StartsWith(cfEdgeCdn, StringComparison.OrdinalIgnoreCase))
            {
                officialUrl = url;
                mirrorUrl = mcimCfCdn + url[cfEdgeCdn.Length..];
            }
            else if (url.StartsWith(cfMediaCdn, StringComparison.OrdinalIgnoreCase))
            {
                officialUrl = url;
                mirrorUrl = mcimCfCdn + url[cfMediaCdn.Length..];
            }

            if (mirrorUrl != null && officialUrl != null)
            {
                if (preferMirror) { list.Add(mirrorUrl); list.Add(officialUrl); }
                else { list.Add(officialUrl); list.Add(mirrorUrl); }
            }
            else
            {
                list.Add(url);
            }
            return list;
        }
        
        private const long RangeChunkThresholdBytes = 8L * 1024 * 1024; // >= 8 MB 启用多连接分片
        private const int RangeChunkConcurrency = 4;

        private async Task DownloadInternalAsync(string url, string finalPath, string partialPath, IProgress<long>? progress, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.IsWellFormedUriString(url, UriKind.Absolute))
                throw new ArgumentException($"无效的下载URL: {(url ?? "空")}");

            long startOffset = 0;
            if (File.Exists(partialPath))
            {
                startOffset = new FileInfo(partialPath).Length;
            }

            // 全新大文件下载（无旧 partial）：探测 HEAD，支持 Accept-Ranges: bytes 且 >= 8MB 则自动走 4 路分片并行拉满带宽
            if (startOffset == 0 && await TryParallelChunkDownloadAsync(url, partialPath, progress, ct).ConfigureAwait(false))
            {
                File.Move(partialPath, finalPath, true);
                return;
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

        private async Task<bool> TryParallelChunkDownloadAsync(string url, string partialPath, IProgress<long>? progress, CancellationToken ct)
        {
            try
            {
                using var headReq = new HttpRequestMessage(HttpMethod.Head, url);
                using var headResp = await _httpClient.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!headResp.IsSuccessStatusCode) return false;

                long? totalLength = headResp.Content.Headers.ContentLength;
                bool acceptsBytes = headResp.Headers.AcceptRanges.Any(r => string.Equals(r, "bytes", StringComparison.OrdinalIgnoreCase));
                if (!acceptsBytes || !totalLength.HasValue || totalLength.Value < RangeChunkThresholdBytes)
                    return false;

                long size = totalLength.Value;
                int chunks = RangeChunkConcurrency;
                long chunkSize = size / chunks;

                // 预先创建目标占位文件，各分片按独立偏移并行写盘
                using (var preAlloc = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    preAlloc.SetLength(size);
                }

                var tasks = new Task[chunks];
                for (int i = 0; i < chunks; i++)
                {
                    long rangeStart = i * chunkSize;
                    long rangeEnd = (i == chunks - 1) ? size - 1 : (rangeStart + chunkSize - 1);
                    tasks[i] = DownloadChunkAsync(url, partialPath, rangeStart, rangeEnd, progress, ct);
                }

                await Task.WhenAll(tasks).ConfigureAwait(false);
                return new FileInfo(partialPath).Length == size;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                try { if (File.Exists(partialPath)) File.Delete(partialPath); } catch { }
                throw;
            }
            catch
            {
                // 分片探测/下载失败时清理残片并无缝退回单连接下载
                try { if (File.Exists(partialPath)) File.Delete(partialPath); } catch { }
                return false;
            }
        }

        private async Task DownloadChunkAsync(string url, string partialPath, long rangeStart, long rangeEnd, IProgress<long>? progress, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(rangeStart, rangeEnd);

            using var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode != System.Net.HttpStatusCode.PartialContent)
                throw new IOException("Server did not honor byte range for chunk");

            long expected = rangeEnd - rangeStart + 1;
            using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var fs = new FileStream(partialPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 65536, true);
            fs.Position = rangeStart;

            var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
            long written = 0;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (written < expected)
                {
                    cts.CancelAfter(TimeSpan.FromSeconds(30));
                    int toRead = (int)Math.Min(buffer.Length, expected - written);
                    int read = await stream.ReadAsync(buffer, 0, toRead, cts.Token).ConfigureAwait(false);
                    if (read <= 0) break;
                    await fs.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                    written += read;
                    progress?.Report(read);
                }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
            }

            if (written != expected)
                throw new IOException($"Chunk incomplete: expected {expected}, got {written}");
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
            if (requests == null || requests.Count == 0)
            {
                progress?.Report(1.0);
                return;
            }
            int completedCount = 0;

            var tasks = requests.Select(req => Task.Run(async () =>
            {
                await _semaphore.WaitAsync(ct);
                try
                {
                    await DownloadFileAsync(req.Url, req.DestinationPath, req.Sha1, byteProgress, ct);
                    // Only count successful downloads; a failed file rethrows below
                    // and should not inflate the progress.
                    int done = Interlocked.Increment(ref completedCount);
                    progress?.Report((double)done / requests.Count);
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