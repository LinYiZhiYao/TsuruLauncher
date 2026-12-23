using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace TsuruLauncher.Services
{
    public static class ImageCache
    {
        private static readonly ConcurrentDictionary<string, BitmapImage> _cache = new();
        private static readonly ConcurrentDictionary<string, long> _cacheSizes = new();
        private static readonly ConcurrentDictionary<string, Task<BitmapImage?>> _inFlight = new();
        private static readonly LinkedList<string> _lruList = new();
        private static readonly Dictionary<string, LinkedListNode<string>> _lruNodes = new();
        private static readonly object _lruLock = new();
        private static long _totalMemoryBytes;
        private const long MaxMemoryBytes = 80 * 1024 * 1024;
        private const int MaxCacheCount = 200;

        private static readonly HttpClient _httpClient = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient(new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                MaxConnectionsPerServer = 8,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
            })
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TsuruLauncher/2.x");
            return client;
        }

        public static Task<BitmapImage?> GetOrLoadAsync(string url, int decodeWidth = 0)
        {
            if (string.IsNullOrEmpty(url)) return Task.FromResult<BitmapImage?>(null);

            string cacheKey = decodeWidth > 0 ? $"{url}|w={decodeWidth}" : url;
            if (_cache.TryGetValue(cacheKey, out var cached))
            {
                TouchLru(cacheKey);
                return Task.FromResult<BitmapImage?>(cached);
            }

            // 并发去重：同一图片在列表快速滚动时只发起一次网络请求
            return _inFlight.GetOrAdd(cacheKey, _ => LoadInternalAsync(url, cacheKey, decodeWidth));
        }

        private static async Task<BitmapImage?> LoadInternalAsync(string url, string cacheKey, int decodeWidth)
        {
            try
            {
                var bytes = await _httpClient.GetByteArrayAsync(url).ConfigureAwait(false);
                if (bytes == null || bytes.Length == 0) return null;

                var bitmap = await Task.Run(() =>
                {
                    using var ms = new MemoryStream(bytes);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }).ConfigureAwait(false);

                AddToCache(cacheKey, bitmap, bytes.Length);
                return bitmap;
            }
            catch (Exception ex)
            {
                TsuruLauncher.Utilities.Logger.LogInfo("[ImgCache] FAIL " + url + " :: " + ex.GetType().Name + " :: " + ex.Message);
                return null;
            }
            finally
            {
                _inFlight.TryRemove(cacheKey, out _);
            }
        }

        private static void AddToCache(string key, BitmapImage bitmap, int rawDataSize)
        {
            long estimatedSize = EstimateBitmapSize(bitmap, rawDataSize);

            if (_cache.TryAdd(key, bitmap))
            {
                _cacheSizes.TryAdd(key, estimatedSize);
                Interlocked.Add(ref _totalMemoryBytes, estimatedSize);

                lock (_lruLock)
                {
                    var node = _lruList.AddLast(key);
                    _lruNodes[key] = node;
                }

                EvictIfNeeded();
            }
        }

        // O(1) LRU 命中提升
        private static void TouchLru(string key)
        {
            lock (_lruLock)
            {
                if (_lruNodes.TryGetValue(key, out var node))
                {
                    _lruList.Remove(node);
                    _lruList.AddLast(node);
                }
            }
        }

        private static void EvictIfNeeded()
        {
            while ((_totalMemoryBytes > MaxMemoryBytes || _cache.Count > MaxCacheCount) && _cache.Count > 10)
            {
                string? oldest;
                lock (_lruLock)
                {
                    if (_lruList.First == null) break;
                    oldest = _lruList.First.Value;
                    _lruList.RemoveFirst();
                    _lruNodes.Remove(oldest);
                }

                if (_cache.TryRemove(oldest, out _))
                {
                    if (_cacheSizes.TryRemove(oldest, out var size))
                        Interlocked.Add(ref _totalMemoryBytes, -size);
                }
            }
        }

        private static long EstimateBitmapSize(BitmapImage bitmap, int rawDataSize)
        {
            int width = bitmap.PixelWidth;
            int height = bitmap.PixelHeight;
            if (width > 0 && height > 0)
                return (long)width * height * 4;
            return rawDataSize;
        }

        public static void Clear()
        {
            _cache.Clear();
            _cacheSizes.Clear();
            Interlocked.Exchange(ref _totalMemoryBytes, 0);
            lock (_lruLock)
            {
                _lruList.Clear();
                _lruNodes.Clear();
            }
        }
    }
}
