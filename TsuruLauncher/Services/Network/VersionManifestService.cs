using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using TsuruLauncher.Models;
using Newtonsoft.Json.Linq;

namespace TsuruLauncher.Services.Network
{
    public class VersionManifestService
    {
        private static readonly Dictionary<string, string> Sources = new()
        {
            { "BMCLAPI", "https://bmclapi2.bangbang93.com/mc/game/version_manifest.json" },
            { "Official", "https://piston-meta.mojang.com/mc/game/version_manifest.json" },
            { "FastMirror", "https://download.fastmirror.net/mc/game/version_manifest.json" },
            { "MCMirror", "https://mirrors.mcfx.net/mc/game/version_manifest.json" }
        };

        public static List<string> AvailableSources => Sources.Keys.ToList();

        private static readonly Dictionary<string, (List<DownloadableVersion> versions, DateTime fetched)> _cache = new();
        private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);
        private static readonly object _cacheLock = new();

        public async Task<List<DownloadableVersion>> GetVersionsAsync(string source = "BMCLAPI")
        {
            lock (_cacheLock)
            {
                if (_cache.TryGetValue(source, out var entry) && (DateTime.Now - entry.fetched) < CacheDuration)
                {
                    return entry.versions;
                }
            }

            // SWR 磁盘缓存：命中即毫秒返回；若超 TTL 则在后台静默刷新
            string diskKey = $"version_manifest_{source.ToLowerInvariant()}";
            if (DiskCacheService.TryReadJson<List<DownloadableVersion>>(
                diskKey, CacheDuration, out var diskVersions, out bool isFresh) &&
                diskVersions != null && diskVersions.Count > 0)
            {
                lock (_cacheLock)
                {
                    _cache[source] = (diskVersions, isFresh ? DateTime.Now : DateTime.Now - CacheDuration + TimeSpan.FromSeconds(15));
                }

                if (!isFresh)
                {
                    _ = Task.Run(() => FetchWithFallbackAsync(source, diskKey));
                }
                return diskVersions;
            }

            return await FetchWithFallbackAsync(source, diskKey).ConfigureAwait(false);
        }

        private async Task<List<DownloadableVersion>> FetchWithFallbackAsync(string source, string diskKey)
        {
            var versions = await TryFetchAsync(source, diskKey).ConfigureAwait(false);
            if (versions != null) return versions;

            foreach (var s in Sources.Keys.Where(k => k != source))
            {
                versions = await TryFetchAsync(s, diskKey).ConfigureAwait(false);
                if (versions != null)
                {
                    lock (_cacheLock) { _cache[source] = (versions, DateTime.Now); }
                    return versions;
                }
            }

            lock (_cacheLock)
            {
                if (_cache.TryGetValue(source, out var entry)) return entry.versions;
                return new List<DownloadableVersion>();
            }
        }

        private async Task<List<DownloadableVersion>?> TryFetchAsync(string sourceName, string diskKey)
        {
            if (!Sources.TryGetValue(sourceName, out var url)) return null;

            try
            {
                var json = await HttpClientFactory.Client.GetStringAsync(url).ConfigureAwait(false);
                var jObject = JObject.Parse(json);
                var versions = jObject["versions"]?.ToObject<List<DownloadableVersion>>();

                if (versions != null && versions.Any())
                {
                    lock (_cacheLock)
                    {
                        _cache[sourceName] = (versions, DateTime.Now);
                    }
                    DiskCacheService.WriteJson(diskKey, versions);
                    return versions;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to fetch from {sourceName}: {ex.Message}");
            }
            return null;
        }
    }
}
