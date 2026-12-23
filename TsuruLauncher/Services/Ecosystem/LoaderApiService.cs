using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TsuruLauncher.ViewModels;

namespace TsuruLauncher.Services.Ecosystem
{
    public class LoaderApiService
    {
        private const string BMCLAPI = "https://bmclapi2.bangbang93.com";

        private static readonly HttpClient _httpClient = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient(new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
            })
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TsuruLauncher/2.x");
            return client;
        }

        private static string FetchStringSync(string url, int timeoutSeconds)
        {
            return Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                return await _httpClient.GetStringAsync(url, cts.Token).ConfigureAwait(false);
            }).GetAwaiter().GetResult();
        }

        public List<LoaderVersionItem> GetForgeVersions(string mcVersion)
        {
            var results = new List<LoaderVersionItem>();
            try
            {
                string url = $"{BMCLAPI}/forge/minecraft/{Uri.EscapeDataString(mcVersion)}";
                string json = FetchStringSync(url, 8);
                var versions = Newtonsoft.Json.Linq.JArray.Parse(json);

                foreach (var v in versions.OrderByDescending(v =>
                {
                    int.TryParse(v["build"]?.ToString(), out int b);
                    return b;
                }).Take(15))
                {
                    results.Add(new LoaderVersionItem { Version = v["version"]?.ToString() ?? "", Type = "正式版" });
                }
            }
            catch { }

            return results;
        }

        public List<LoaderVersionItem> GetFabricVersions(string mcVersion)
        {
            var results = new List<LoaderVersionItem>();
            try
            {
                string url = $"{BMCLAPI}/fabric-meta/v2/versions/loader/{Uri.EscapeDataString(mcVersion)}";
                string json = FetchStringSync(url, 10);
                var versions = Newtonsoft.Json.Linq.JArray.Parse(json);

                foreach (var v in versions)
                {
                    var loader = v["loader"];
                    if (loader == null) continue;
                    string ver = loader["version"]?.ToString() ?? "";
                    bool isStable = loader["stable"]?.ToObject<bool>() == true;
                    results.Add(new LoaderVersionItem { Version = ver, Type = isStable ? "稳定版" : "测试版" });
                }
            }
            catch { }

            return results;
        }

        public List<LoaderVersionItem> GetOptiFineVersions(string mcVersion)
        {
            var results = new List<LoaderVersionItem>();
            try
            {
                string url = $"{BMCLAPI}/optifine/versionList";
                string json = FetchStringSync(url, 8);
                var versions = Newtonsoft.Json.Linq.JArray.Parse(json);

                foreach (var v in versions.Where(v => v["mcversion"]?.ToString() == mcVersion)
                    .OrderByDescending(v => v["type"]?.ToString())
                    .ThenByDescending(v => v["patch"]?.ToString()))
                {
                    string typeStr = v["type"]?.ToString() ?? "";
                    string patch = v["patch"]?.ToString() ?? "";
                    string displayVer = string.IsNullOrEmpty(patch) ? typeStr : $"{typeStr}_{patch}";
                    results.Add(new LoaderVersionItem { Version = displayVer, Type = typeStr });
                }
            }
            catch { }

            return results;
        }
    }
}
