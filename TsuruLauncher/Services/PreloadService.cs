using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TsuruLauncher.Models;
using TsuruLauncher.Services.Network;
using TsuruLauncher.Models.Ecosystem;

namespace TsuruLauncher.Services
{
    public class PreloadTask
    {
        public string Name { get; set; } = null!;
        public string Description { get; set; } = null!;
        public double Weight { get; set; } = 1.0;
        public Func<CancellationToken, Task> Action { get; set; } = null!;
        public bool IsCompleted { get; private set; }
        public bool HasError { get; private set; }
        public string? ErrorMessage { get; private set; }

        internal async Task ExecuteAsync(CancellationToken ct)
        {
            try
            {
                await Action(ct);
                IsCompleted = true;
            }
            catch (OperationCanceledException)
            {
                HasError = true;
                ErrorMessage = "Cancelled";
            }
            catch (Exception ex)
            {
                HasError = true;
                ErrorMessage = ex.Message;
            }
        }

        internal void Reset()
        {
            IsCompleted = false;
            HasError = false;
            ErrorMessage = null;
        }
    }

    public class PreloadProgressEventArgs : EventArgs
    {
        public string CurrentTask { get; set; } = "";
        public int CompletedTasks { get; set; }
        public int TotalTasks { get; set; }
        public double OverallProgress { get; set; }
        public bool IsComplete { get; set; }
    }

    internal sealed class FeaturedModsCachePayload
    {
        public List<ModProject> Trending { get; set; } = new();
        public List<ModProject> Newest { get; set; } = new();
    }

    public static class PreloadService
    {
        private const string FeaturedCacheKey = "featured_mods_v1";
        private static readonly TimeSpan FeaturedCacheTtl = TimeSpan.FromMinutes(15);

        private static readonly List<PreloadTask> _tasks = new();
        private static CancellationTokenSource? _cts;
        private static int _completedCount;
        private static double _totalWeight;
        private static bool _isRunning;

        public static event EventHandler<PreloadProgressEventArgs>? ProgressChanged;

        public static bool IsPreloaded => _tasks.All(t => t.IsCompleted) && !_isRunning;
        public static IReadOnlyList<PreloadTask> Tasks => _tasks.AsReadOnly();

        static PreloadService()
        {
            RegisterDefaultTasks();
        }

        private static void RegisterDefaultTasks()
        {
            Register("VersionManifest", "正在获取版本列表", 2.0, async ct =>
            {
                var manifestService = new VersionManifestService();
                string src = "BMCLAPI";
                try
                {
                    var configured = ConfigService.Instance.Settings.DownloadSource;
                    if (!string.IsNullOrWhiteSpace(configured)) src = configured;
                }
                catch { }
                _cachedVersionList = await manifestService.GetVersionsAsync(src);
            });

            Register("ResourceData", "正在加载资源数据", 3.0, async ct =>
            {
                // SWR：先读本地磁盘缓存实现秒开，过期则在后台静默刷新，不阻塞开屏
                if (DiskCacheService.TryReadJson<FeaturedModsCachePayload>(
                    FeaturedCacheKey, FeaturedCacheTtl, out var cachedPayload, out bool isFresh) &&
                    cachedPayload != null && cachedPayload.Trending.Count > 0)
                {
                    _cachedTrendingMods = cachedPayload.Trending;
                    _cachedNewestMods = cachedPayload.Newest;

                    await LoadIconsAsync(_cachedTrendingMods.Concat(_cachedNewestMods), ct).ConfigureAwait(false);

                    if (!isFresh)
                    {
                        _ = Task.Run(() => RefreshFeaturedFromNetworkAsync(CancellationToken.None));
                    }
                    return;
                }

                await RefreshFeaturedFromNetworkAsync(ct).ConfigureAwait(false);
            });
        }

        private static async Task RefreshFeaturedFromNetworkAsync(CancellationToken ct)
        {
            var modrinthService = new Ecosystem.ModrinthService();
            // 明确传 projectType: "mod"，避免热门/最新混入光影和整合包
            var trendingTask = modrinthService.GetTrendingAsync(6, "mod", null, null, ct);
            var newestTask = modrinthService.GetNewestAsync(6, "mod", null, null, ct);
            await Task.WhenAll(trendingTask, newestTask).ConfigureAwait(false);

            var trending = trendingTask.Result;
            var newest = newestTask.Result;

            if (trending.Count > 0 || newest.Count > 0)
            {
                _cachedTrendingMods = trending;
                _cachedNewestMods = newest;
                DiskCacheService.WriteJson(FeaturedCacheKey, new FeaturedModsCachePayload
                {
                    Trending = trending,
                    Newest = newest
                });

                await LoadIconsAsync(trending.Concat(newest), ct).ConfigureAwait(false);
            }
        }

        private static async Task LoadIconsAsync(IEnumerable<ModProject> mods, CancellationToken ct)
        {
            var imageTasks = mods.Select(async mod =>
            {
                if (!string.IsNullOrEmpty(mod.IconUrl) && !ct.IsCancellationRequested)
                {
                    var img = await ImageCache.GetOrLoadAsync(mod.IconUrl, 180).ConfigureAwait(false);
                    if (img != null && !ct.IsCancellationRequested)
                        mod.IconImage = img;
                }
            });
            await Task.WhenAll(imageTasks).ConfigureAwait(false);
        }

        public static System.Windows.Media.Imaging.BitmapImage LoadDefaultBackground()
        {
            var bitmap = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/Images/cirno_bg.png"));
            bitmap.Freeze();
            return bitmap;
        }

        public static void Register(string name, string description, double weight, Func<CancellationToken, Task> action)
        {
            _tasks.Add(new PreloadTask
            {
                Name = name,
                Description = description,
                Weight = weight,
                Action = action
            });
            _totalWeight = _tasks.Sum(t => t.Weight);
        }

        private static Task? _runningTask;

        public static Task PreloadAllAsync(CancellationToken ct = default)
        {
            if (_isRunning && _runningTask != null) return _runningTask;
            _runningTask = RunAllInternalAsync(ct);
            return _runningTask;
        }

        private static async Task RunAllInternalAsync(CancellationToken ct)
        {
            _isRunning = true;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _completedCount = 0;

            foreach (var task in _tasks) task.Reset();

            OnProgressChanged(new PreloadProgressEventArgs
            {
                CurrentTask = _tasks.Count > 0 ? _tasks[0].Description : "",
                CompletedTasks = 0,
                TotalTasks = _tasks.Count,
                OverallProgress = 0,
                IsComplete = false
            });

            double doneWeight = 0;
            object progLock = new object();

            var jobs = _tasks.Select(async task =>
            {
                if (_cts.Token.IsCancellationRequested) return;
                await task.ExecuteAsync(_cts.Token).ConfigureAwait(false);

                int completed;
                double progress;
                string nextDesc;
                lock (progLock)
                {
                    _completedCount++;
                    completed = _completedCount;
                    doneWeight += task.Weight;
                    progress = Math.Clamp(doneWeight / Math.Max(_totalWeight, 1.0), 0.0, 1.0);
                    nextDesc = _tasks.FirstOrDefault(t => !t.IsCompleted && !t.HasError)?.Description ?? "资源就绪";
                }

                OnProgressChanged(new PreloadProgressEventArgs
                {
                    CurrentTask = nextDesc,
                    CompletedTasks = completed,
                    TotalTasks = _tasks.Count,
                    OverallProgress = progress,
                    IsComplete = completed >= _tasks.Count
                });
            }).ToArray();

            await Task.WhenAll(jobs).ConfigureAwait(false);

            OnProgressChanged(new PreloadProgressEventArgs
            {
                CurrentTask = "Ready",
                CompletedTasks = _completedCount,
                TotalTasks = _tasks.Count,
                OverallProgress = 1.0,
                IsComplete = true
            });

            _isRunning = false;
        }

        public static void Cancel() => _cts?.Cancel();

        private static void OnProgressChanged(PreloadProgressEventArgs e) => ProgressChanged?.Invoke(null, e);

        #region Cached Data

        private static readonly object _cacheLock = new object();
        private static volatile List<GameInstance> _cachedVersions = new();
        private static volatile List<DownloadableVersion> _cachedVersionList = new();
        private static volatile List<ModProject> _cachedTrendingMods = new();
        private static volatile List<ModProject> _cachedNewestMods = new();

        public static List<GameInstance> CachedVersions { get { lock (_cacheLock) { return _cachedVersions; } } }
        public static List<DownloadableVersion> CachedVersionList { get { lock (_cacheLock) { return _cachedVersionList; } } }
        public static List<ModProject> CachedTrendingMods { get { lock (_cacheLock) { return _cachedTrendingMods; } } }
        public static List<ModProject> CachedNewestMods { get { lock (_cacheLock) { return _cachedNewestMods; } } }

        #endregion
    }
}
