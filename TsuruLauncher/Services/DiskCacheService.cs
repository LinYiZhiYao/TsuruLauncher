using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace TsuruLauncher.Services
{
    /// <summary>
    /// 统一本地磁盘缓存（%LOCALAPPDATA%\TsuruLauncher\cache），支持 SWR（先读盘秒开、过期再后台刷新）、
    /// 图标二进制缓存、预模糊壁纸缓存及总容量统计与清理。
    /// </summary>
    public static class DiskCacheService
    {
        private static readonly string _rootDir = ResolveRootDir();
        private static readonly string _jsonDir = Path.Combine(_rootDir, "json");
        private static readonly string _iconDir = Path.Combine(_rootDir, "icons");
        private static readonly string _blurDir = Path.Combine(_rootDir, "blur");

        private const long MaxIconCacheBytes = 120L * 1024 * 1024; // 120 MB
        private const long MaxBlurCacheBytes = 80L * 1024 * 1024;  // 80 MB

        public static string RootDirectory => _rootDir;
        public static string IconsDirectory => _iconDir;
        public static string BlurDirectory => _blurDir;

        private static string ResolveRootDir()
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TsuruLauncher", "cache");
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                string fallback = Path.Combine(Path.GetTempPath(), "TsuruLauncherCache");
                try { Directory.CreateDirectory(fallback); } catch { }
                return fallback;
            }
        }

        public static string ComputeSha1Hex(string input)
        {
            byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        /// <summary>
        /// SWR 读盘：只要缓存文件存在就能读出来（isFresh 指示是否在 TTL 内）。
        /// </summary>
        public static bool TryReadJson<T>(string key, TimeSpan ttl, out T? value, out bool isFresh) where T : class
        {
            value = null;
            isFresh = false;
            try
            {
                string path = GetJsonPath(key);
                if (!File.Exists(path)) return false;

                var info = new FileInfo(path);
                if (info.Length == 0) return false;

                string raw = File.ReadAllText(path, Encoding.UTF8);
                var parsed = JsonConvert.DeserializeObject<T>(raw);
                if (parsed == null) return false;

                value = parsed;
                isFresh = (DateTime.UtcNow - info.LastWriteTimeUtc) < ttl;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void WriteJson<T>(string key, T value)
        {
            try
            {
                Directory.CreateDirectory(_jsonDir);
                string path = GetJsonPath(key);
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                string json = JsonConvert.SerializeObject(value);
                File.WriteAllText(tmp, json, Encoding.UTF8);
                File.Move(tmp, path, overwrite: true);
            }
            catch { }
        }

        public static bool TryReadIconBytes(string url, out byte[]? bytes)
        {
            bytes = null;
            try
            {
                string path = GetIconPath(url);
                if (!File.Exists(path)) return false;

                var info = new FileInfo(path);
                if (info.Length == 0 || (DateTime.UtcNow - info.LastWriteTimeUtc) > TimeSpan.FromDays(14))
                    return false;

                bytes = File.ReadAllBytes(path);
                return bytes.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        public static void WriteIconBytes(string url, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return;
            try
            {
                Directory.CreateDirectory(_iconDir);
                string path = GetIconPath(url);
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, path, overwrite: true);
                MaybePruneDirectory(_iconDir, MaxIconCacheBytes);
            }
            catch { }
        }

        public static string GetBlurCachePath(string cacheKey)
        {
            Directory.CreateDirectory(_blurDir);
            return Path.Combine(_blurDir, ComputeSha1Hex(cacheKey) + ".png");
        }

        public static void PruneBlurCache() => MaybePruneDirectory(_blurDir, MaxBlurCacheBytes);

        public static long GetTotalCacheBytes()
        {
            try
            {
                if (!Directory.Exists(_rootDir)) return 0;
                long total = 0;
                foreach (var file in Directory.EnumerateFiles(_rootDir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(file).Length; } catch { }
                }
                return total;
            }
            catch
            {
                return 0;
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / (1024.0 * 1024.0):F1} MB";
        }

        public static void ClearAll()
        {
            try
            {
                ImageCache.Clear();
                Ecosystem.ModrinthService.ClearCache();
                if (!Directory.Exists(_rootDir)) return;
                foreach (var file in Directory.EnumerateFiles(_rootDir, "*", SearchOption.AllDirectories))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }

        private static string GetJsonPath(string key) => Path.Combine(_jsonDir, SanitizeKey(key) + ".json");
        private static string GetIconPath(string url) => Path.Combine(_iconDir, ComputeSha1Hex(url) + ".bin");

        private static string SanitizeKey(string key)
        {
            var sb = new StringBuilder(key.Length);
            foreach (char c in key)
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            return sb.ToString();
        }

        private static long _lastPruneTicks;

        private static void MaybePruneDirectory(string dir, long maxBytes)
        {
            // 每 60 秒最多巡检一次，避免每次写图标都扫盘
            long now = Environment.TickCount64;
            long prev = System.Threading.Interlocked.Read(ref _lastPruneTicks);
            if (now - prev < 60_000) return;
            if (System.Threading.Interlocked.CompareExchange(ref _lastPruneTicks, now, prev) != prev) return;

            try
            {
                if (!Directory.Exists(dir)) return;
                var files = new DirectoryInfo(dir).GetFiles();
                long total = files.Sum(f => f.Length);
                if (total <= maxBytes) return;

                long target = (long)(maxBytes * 0.75);
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc))
                {
                    if (total <= target) break;
                    try
                    {
                        long len = f.Length;
                        f.Delete();
                        total -= len;
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}
