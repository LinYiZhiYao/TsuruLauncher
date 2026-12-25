using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TsuruLauncher.ViewModels;

namespace TsuruLauncher.Services.Ecosystem
{
    public class LoaderApiService
    {
        private const string BMCLAPI = "https://bmclapi2.bangbang93.com";
        private const string FABRIC_OFFICIAL = "https://meta.fabricmc.net";

        private static readonly HttpClient _httpClient = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient(new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
            })
            {
                Timeout = TimeSpan.FromSeconds(12)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TsuruLauncher/1.2.0");
            return client;
        }

        private static async Task<string?> FetchFirstAvailableAsync(string[] urls, int timeoutSeconds, CancellationToken ct)
        {
            foreach (var url in urls)
            {
                try
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    linked.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                    return await _httpClient.GetStringAsync(url, linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch { }
            }
            return null;
        }

        public async Task<List<LoaderVersionItem>> GetForgeVersionsAsync(string mcVersion, CancellationToken ct = default)
        {
            var results = new List<LoaderVersionItem>();
            if (string.IsNullOrWhiteSpace(mcVersion)) return results;

            try
            {
                string escaped = Uri.EscapeDataString(mcVersion);
                string? json = await FetchFirstAvailableAsync(new[]
                {
                    $"{BMCLAPI}/forge/minecraft/{escaped}"
                }, 10, ct).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(json)) return results;
                var versions = JArray.Parse(json);

                var ordered = versions.OrderByDescending(v =>
                {
                    int.TryParse(v["build"]?.ToString(), out int b);
                    return b;
                }).Take(30).ToList();

                for (int i = 0; i < ordered.Count; i++)
                {
                    var v = ordered[i];
                    string ver = v["version"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(ver)) continue;
                    string modified = v["modified"]?.ToString() ?? "";
                    string shortDate = modified.Length >= 10 ? modified[..10] : "";
                    results.Add(new LoaderVersionItem
                    {
                        Version = ver,
                        Type = i == 0 ? "最新推荐" : "正式版",
                        Date = shortDate,
                        IsLatest = i == 0,
                        IsRecommended = i == 0
                    });
                }
            }
            catch { }

            return results;
        }

        public async Task<List<LoaderVersionItem>> GetFabricVersionsAsync(string mcVersion, CancellationToken ct = default)
        {
            var results = new List<LoaderVersionItem>();
            if (string.IsNullOrWhiteSpace(mcVersion)) return results;

            try
            {
                string escaped = Uri.EscapeDataString(mcVersion);
                // BMCLAPI 与官方 Fabric Meta 自动双源回退
                string? json = await FetchFirstAvailableAsync(new[]
                {
                    $"{BMCLAPI}/fabric-meta/v2/versions/loader/{escaped}",
                    $"{FABRIC_OFFICIAL}/v2/versions/loader/{escaped}"
                }, 10, ct).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(json)) return results;
                var versions = JArray.Parse(json);

                bool firstStableMarked = false;
                foreach (var v in versions.Take(40))
                {
                    var loader = v["loader"];
                    if (loader == null) continue;
                    string ver = loader["version"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(ver)) continue;
                    bool isStable = loader["stable"]?.ToObject<bool>() == true;
                    bool isRec = isStable && !firstStableMarked;
                    if (isRec) firstStableMarked = true;

                    results.Add(new LoaderVersionItem
                    {
                        Version = ver,
                        Type = isRec ? "稳定推荐" : (isStable ? "稳定版" : "测试版"),
                        IsRecommended = isRec,
                        IsLatest = results.Count == 0
                    });
                }
            }
            catch { }

            return results;
        }

        public async Task<List<LoaderVersionItem>> GetOptiFineVersionsAsync(string mcVersion, CancellationToken ct = default)
        {
            var results = new List<LoaderVersionItem>();
            if (string.IsNullOrWhiteSpace(mcVersion)) return results;

            try
            {
                string? json = await FetchFirstAvailableAsync(new[]
                {
                    $"{BMCLAPI}/optifine/{Uri.EscapeDataString(mcVersion)}",
                    $"{BMCLAPI}/optifine/versionList"
                }, 10, ct).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(json)) return results;
                var versions = JArray.Parse(json);

                var matched = versions
                    .Where(v => string.Equals(v["mcversion"]?.ToString(), mcVersion, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(v => v["type"]?.ToString())
                    .ThenByDescending(v => v["patch"]?.ToString())
                    .Take(25)
                    .ToList();

                for (int i = 0; i < matched.Count; i++)
                {
                    var v = matched[i];
                    string typeStr = v["type"]?.ToString() ?? "";
                    string patch = v["patch"]?.ToString() ?? "";
                    string displayVer = string.IsNullOrEmpty(patch) ? typeStr : $"{typeStr}_{patch}";
                    if (string.IsNullOrWhiteSpace(displayVer)) continue;
                    results.Add(new LoaderVersionItem
                    {
                        Version = displayVer,
                        Type = i == 0 ? "最新推荐" : typeStr,
                        IsLatest = i == 0,
                        IsRecommended = i == 0
                    });
                }
            }
            catch { }

            return results;
        }

        // 保留同步包装以兼容既有调用
        public List<LoaderVersionItem> GetForgeVersions(string mcVersion) => GetForgeVersionsAsync(mcVersion).GetAwaiter().GetResult();
        public List<LoaderVersionItem> GetFabricVersions(string mcVersion) => GetFabricVersionsAsync(mcVersion).GetAwaiter().GetResult();
        public List<LoaderVersionItem> GetOptiFineVersions(string mcVersion) => GetOptiFineVersionsAsync(mcVersion).GetAwaiter().GetResult();
    }
}
