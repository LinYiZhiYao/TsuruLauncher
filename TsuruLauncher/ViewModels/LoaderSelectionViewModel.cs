using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TsuruLauncher.Models;
using TsuruLauncher.Services;
using TsuruLauncher.Services.Ecosystem;
using TsuruLauncher.Services.Network;

namespace TsuruLauncher.ViewModels
{
    public partial class LoaderSelectionViewModel : ObservableObject
    {
        [ObservableProperty] private string _mcVersion = string.Empty;
        [ObservableProperty] private DownloadableVersion? _selectedVersion;

        [ObservableProperty] private bool _isForgeLoading;
        [ObservableProperty] private bool _isFabricLoading;
        [ObservableProperty] private bool _isOptifineLoading;

        [ObservableProperty] private bool _forgeExpanded;
        [ObservableProperty] private bool _fabricExpanded;
        [ObservableProperty] private bool _optifineExpanded;

        [ObservableProperty] private string _forgeSelectedVersion = string.Empty;
        [ObservableProperty] private string _fabricSelectedVersion = string.Empty;
        [ObservableProperty] private string _optifineSelectedVersion = string.Empty;

        [ObservableProperty] private LoaderVersionItem? _selectedForgeItem;
        [ObservableProperty] private LoaderVersionItem? _selectedFabricItem;
        [ObservableProperty] private LoaderVersionItem? _selectedOptifineItem;

        [ObservableProperty] private bool _isDownloading;
        [ObservableProperty] private string _downloadStatus = string.Empty;
        [ObservableProperty] private double _downloadProgress;
        [ObservableProperty] private string _downloadSpeedText = string.Empty;

        [ObservableProperty] private string _forgeFilterText = string.Empty;
        [ObservableProperty] private string _fabricFilterText = string.Empty;
        [ObservableProperty] private string _optifineFilterText = string.Empty;

        public ObservableCollection<LoaderVersionItem> ForgeVersions { get; } = new();
        public ObservableCollection<LoaderVersionItem> FabricVersions { get; } = new();
        public ObservableCollection<LoaderVersionItem> OptiFineVersions { get; } = new();

        public ObservableCollection<LoaderVersionItem> FilteredForgeVersions { get; } = new();
        public ObservableCollection<LoaderVersionItem> FilteredFabricVersions { get; } = new();
        public ObservableCollection<LoaderVersionItem> FilteredOptiFineVersions { get; } = new();

        public bool HasLoaderSelected =>
            !string.IsNullOrEmpty(ForgeSelectedVersion) ||
            !string.IsNullOrEmpty(FabricSelectedVersion) ||
            !string.IsNullOrEmpty(OptifineSelectedVersion);

        public string ActiveSelectionSummary
        {
            get
            {
                if (!string.IsNullOrEmpty(ForgeSelectedVersion)) return $"Forge {ForgeSelectedVersion}";
                if (!string.IsNullOrEmpty(FabricSelectedVersion)) return $"Fabric {FabricSelectedVersion}";
                if (!string.IsNullOrEmpty(OptifineSelectedVersion)) return $"OptiFine {OptifineSelectedVersion}";
                return "纯原版 Vanilla（未附加加载器）";
            }
        }

        public string ForgeSubtitle => IsForgeLoading
            ? "正在获取版本列表…"
            : !string.IsNullOrEmpty(ForgeSelectedVersion)
                ? $"已选择 {ForgeSelectedVersion}"
                : (_forgeLoaded && ForgeVersions.Count == 0 ? "当前游戏版本暂无可用构建" : "经典大型模组生态 · 点击展开选择");

        public string FabricSubtitle => IsFabricLoading
            ? "正在获取版本列表…"
            : !string.IsNullOrEmpty(FabricSelectedVersion)
                ? $"已选择 {FabricSelectedVersion}"
                : (_fabricLoaded && FabricVersions.Count == 0 ? "当前游戏版本暂无可用构建" : "轻量高速现代加载器 · 点击展开选择");

        public string OptifineSubtitle => IsOptifineLoading
            ? "正在获取版本列表…"
            : !string.IsNullOrEmpty(OptifineSelectedVersion)
                ? $"已选择 {OptifineSelectedVersion}"
                : (_optifineLoaded && OptiFineVersions.Count == 0 ? "当前游戏版本暂无可用构建" : "高清光影与性能优化 · 点击展开选择");

        public bool IsForgeEmpty => _forgeLoaded && !IsForgeLoading && FilteredForgeVersions.Count == 0;
        public bool IsFabricEmpty => _fabricLoaded && !IsFabricLoading && FilteredFabricVersions.Count == 0;
        public bool IsOptifineEmpty => _optifineLoaded && !IsOptifineLoading && FilteredOptiFineVersions.Count == 0;

        private readonly LoaderApiService _loaderApiService = new();
        private bool _forgeLoaded, _fabricLoaded, _optifineLoaded;
        private bool _suppressCrossClear;
        private DownloadTask? _currentDownloadTask;

        public void Initialize(DownloadableVersion version)
        {
            SelectedVersion = version;
            McVersion = version.Id;
        }

        private void NotifySelectionSummary()
        {
            OnPropertyChanged(nameof(HasLoaderSelected));
            OnPropertyChanged(nameof(ActiveSelectionSummary));
            OnPropertyChanged(nameof(ForgeSubtitle));
            OnPropertyChanged(nameof(FabricSubtitle));
            OnPropertyChanged(nameof(OptifineSubtitle));
        }

        partial void OnIsForgeLoadingChanged(bool value) { OnPropertyChanged(nameof(ForgeSubtitle)); OnPropertyChanged(nameof(IsForgeEmpty)); }
        partial void OnIsFabricLoadingChanged(bool value) { OnPropertyChanged(nameof(FabricSubtitle)); OnPropertyChanged(nameof(IsFabricEmpty)); }
        partial void OnIsOptifineLoadingChanged(bool value) { OnPropertyChanged(nameof(OptifineSubtitle)); OnPropertyChanged(nameof(IsOptifineEmpty)); }

        partial void OnSelectedForgeItemChanged(LoaderVersionItem? value)
        {
            ForgeSelectedVersion = value?.Version ?? "";
            if (!_suppressCrossClear && value != null)
            {
                _suppressCrossClear = true;
                SelectedFabricItem = null;
                SelectedOptifineItem = null;
                _suppressCrossClear = false;
            }
            NotifySelectionSummary();
        }

        partial void OnSelectedFabricItemChanged(LoaderVersionItem? value)
        {
            FabricSelectedVersion = value?.Version ?? "";
            if (!_suppressCrossClear && value != null)
            {
                _suppressCrossClear = true;
                SelectedForgeItem = null;
                SelectedOptifineItem = null;
                _suppressCrossClear = false;
            }
            NotifySelectionSummary();
        }

        partial void OnSelectedOptifineItemChanged(LoaderVersionItem? value)
        {
            OptifineSelectedVersion = value?.Version ?? "";
            if (!_suppressCrossClear && value != null)
            {
                _suppressCrossClear = true;
                SelectedForgeItem = null;
                SelectedFabricItem = null;
                _suppressCrossClear = false;
            }
            NotifySelectionSummary();
        }

        partial void OnForgeFilterTextChanged(string value)
        {
            ApplyFilter(ForgeVersions, FilteredForgeVersions, value);
            OnPropertyChanged(nameof(IsForgeEmpty));
        }

        partial void OnFabricFilterTextChanged(string value)
        {
            ApplyFilter(FabricVersions, FilteredFabricVersions, value);
            OnPropertyChanged(nameof(IsFabricEmpty));
        }

        partial void OnOptifineFilterTextChanged(string value)
        {
            ApplyFilter(OptiFineVersions, FilteredOptiFineVersions, value);
            OnPropertyChanged(nameof(IsOptifineEmpty));
        }

        private static void ApplyFilter(ObservableCollection<LoaderVersionItem> source, ObservableCollection<LoaderVersionItem> target, string filter)
        {
            target.Clear();
            IEnumerable<LoaderVersionItem> filtered = string.IsNullOrWhiteSpace(filter)
                ? source
                : source.Where(v => v.Version.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase));

            foreach (var item in filtered) target.Add(item);
        }

        [RelayCommand]
        private void ClearLoaderSelection()
        {
            _suppressCrossClear = true;
            SelectedForgeItem = null;
            SelectedFabricItem = null;
            SelectedOptifineItem = null;
            _suppressCrossClear = false;
            NotifySelectionSummary();
        }

        [RelayCommand]
        private async Task ToggleForgeAsync()
        {
            ForgeExpanded = !ForgeExpanded;
            if (!ForgeExpanded || _forgeLoaded) return;

            _forgeLoaded = true;
            IsForgeLoading = true;
            try
            {
                var list = await _loaderApiService.GetForgeVersionsAsync(McVersion);
                ForgeVersions.Clear();
                foreach (var v in list) ForgeVersions.Add(v);
                ApplyFilter(ForgeVersions, FilteredForgeVersions, ForgeFilterText);
                // 仅当用户尚未选择其他加载器时自动预选推荐版，避免覆盖已有选择
                if (!HasLoaderSelected && ForgeVersions.Count > 0)
                    SelectedForgeItem = ForgeVersions[0];
            }
            catch { }
            finally
            {
                IsForgeLoading = false;
                OnPropertyChanged(nameof(IsForgeEmpty));
                NotifySelectionSummary();
            }
        }

        [RelayCommand]
        private async Task ToggleFabricAsync()
        {
            FabricExpanded = !FabricExpanded;
            if (!FabricExpanded || _fabricLoaded) return;

            _fabricLoaded = true;
            IsFabricLoading = true;
            try
            {
                var list = await _loaderApiService.GetFabricVersionsAsync(McVersion);
                FabricVersions.Clear();
                foreach (var v in list) FabricVersions.Add(v);
                ApplyFilter(FabricVersions, FilteredFabricVersions, FabricFilterText);
                if (!HasLoaderSelected && FabricVersions.Count > 0)
                    SelectedFabricItem = FabricVersions[0];
            }
            catch { }
            finally
            {
                IsFabricLoading = false;
                OnPropertyChanged(nameof(IsFabricEmpty));
                NotifySelectionSummary();
            }
        }

        [RelayCommand]
        private async Task ToggleOptifineAsync()
        {
            OptifineExpanded = !OptifineExpanded;
            if (!OptifineExpanded || _optifineLoaded) return;

            _optifineLoaded = true;
            IsOptifineLoading = true;
            try
            {
                var list = await _loaderApiService.GetOptiFineVersionsAsync(McVersion);
                OptiFineVersions.Clear();
                foreach (var v in list) OptiFineVersions.Add(v);
                ApplyFilter(OptiFineVersions, FilteredOptiFineVersions, OptifineFilterText);
                if (!HasLoaderSelected && OptiFineVersions.Count > 0)
                    SelectedOptifineItem = OptiFineVersions[0];
            }
            catch { }
            finally
            {
                IsOptifineLoading = false;
                OnPropertyChanged(nameof(IsOptifineEmpty));
                NotifySelectionSummary();
            }
        }

        [RelayCommand]
        private async Task StartDownload()
        {
            if (IsDownloading || SelectedVersion == null) return;
            IsDownloading = true;
            DownloadStatus = "正在准备安装…";
            DownloadProgress = 0;
            DownloadSpeedText = "";

            PropertyChangedEventHandler? taskHandler = null;
            try
            {
                string loaderChoice = "Vanilla";
                string loaderVersion = "";

                if (!string.IsNullOrEmpty(ForgeSelectedVersion))
                {
                    loaderChoice = "Forge";
                    loaderVersion = ForgeSelectedVersion;
                }
                else if (!string.IsNullOrEmpty(FabricSelectedVersion))
                {
                    loaderChoice = "Fabric";
                    loaderVersion = FabricSelectedVersion;
                }
                else if (!string.IsNullOrEmpty(OptifineSelectedVersion))
                {
                    loaderChoice = "OptiFine";
                    loaderVersion = OptifineSelectedVersion;
                }

                var downloadSource = ConfigService.Instance.Settings.DownloadSource;

                _currentDownloadTask = new DownloadTask
                {
                    Name = loaderChoice == "Vanilla" ? SelectedVersion.Id : $"{SelectedVersion.Id}-{loaderChoice}",
                    Status = "正在下载游戏核心…",
                    Cts = new CancellationTokenSource(),
                    VersionId = SelectedVersion.Id,
                    LoaderChoice = loaderChoice,
                    LoaderVersion = loaderVersion,
                    Source = downloadSource
                };

                // 实时把 DownloadTask 的进度/状态/速度同步回界面胶囊
                taskHandler = (s, e) =>
                {
                    if (_currentDownloadTask == null) return;
                    var t = _currentDownloadTask;
                    void Sync()
                    {
                        DownloadProgress = Math.Clamp(t.Progress, 0, 1);
                        if (!string.IsNullOrWhiteSpace(t.Status)) DownloadStatus = t.Status;
                        DownloadSpeedText = t.SpeedText ?? "";
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null && !disp.CheckAccess()) disp.BeginInvoke(new Action(Sync));
                    else Sync();
                };
                _currentDownloadTask.PropertyChanged += taskHandler;

                DownloadManagerService.Instance.EnqueueTask(_currentDownloadTask);

                await DownloadManagerService.Instance.EnqueueGameDownloadWithLoader(
                    _currentDownloadTask, SelectedVersion, loaderChoice, loaderVersion, downloadSource);

                if (_currentDownloadTask.IsCompleted)
                {
                    DownloadStatus = "下载并安装完成！";
                    DownloadProgress = 1.0;
                    if (loaderChoice != "Vanilla")
                        await OpenModManagerForInstalledVersionAsync(loaderChoice);
                }
                else
                {
                    DownloadStatus = _currentDownloadTask.ErrorMessage ?? "下载未完成";
                }
            }
            catch (OperationCanceledException)
            {
                DownloadStatus = "已取消下载";
                if (_currentDownloadTask != null)
                {
                    _currentDownloadTask.Status = "已取消";
                    _currentDownloadTask.IsFailed = true;
                }
            }
            catch (Exception ex)
            {
                DownloadStatus = $"下载失败: {ex.Message}";
                if (_currentDownloadTask != null)
                {
                    _currentDownloadTask.Status = "Failed";
                    _currentDownloadTask.IsFailed = true;
                    _currentDownloadTask.ErrorMessage = ex.Message;
                }
            }
            finally
            {
                if (_currentDownloadTask != null && taskHandler != null)
                    _currentDownloadTask.PropertyChanged -= taskHandler;
                IsDownloading = false;
            }
        }

        private async Task OpenModManagerForInstalledVersionAsync(string loaderChoice)
        {
            try
            {
                var mainVM = Application.Current?.MainWindow?.DataContext as MainViewModel;
                if (mainVM == null) return;

                await mainVM.LoadVersionsAsync();

                string mcVersion = SelectedVersion?.Id ?? "";
                var installed = mainVM.GameVersions.FirstOrDefault(v =>
                        v.Id == _currentDownloadTask?.VersionId &&
                        v.Id.Contains(loaderChoice, StringComparison.OrdinalIgnoreCase))
                    ?? mainVM.GameVersions.FirstOrDefault(v =>
                        v.Id.StartsWith(mcVersion, StringComparison.OrdinalIgnoreCase) &&
                        v.Id.Contains(loaderChoice, StringComparison.OrdinalIgnoreCase))
                    ?? mainVM.GameVersions.FirstOrDefault(v => v.Id == _currentDownloadTask?.VersionId);

                if (installed != null && Application.Current?.MainWindow is MainWindow mw)
                {
                    mw.RootFrame.Navigate(new Views.VersionSettingsPage(installed, "mods"));
                }
            }
            catch { }
        }

        [RelayCommand]
        private void CancelDownload()
        {
            if (_currentDownloadTask != null && !_currentDownloadTask.IsCompleted && !_currentDownloadTask.IsFailed)
            {
                _currentDownloadTask.Cts.Cancel();
                _currentDownloadTask.Status = "已取消";
                _currentDownloadTask.IsFailed = true;
                DownloadStatus = "下载已取消";
                IsDownloading = false;
            }
        }

        [RelayCommand]
        private void GoBack()
        {
            if (Application.Current?.MainWindow is MainWindow mw && mw.RootFrame.CanGoBack)
                mw.RootFrame.GoBack();
        }
    }

    public class LoaderVersionItem
    {
        public string Version { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Date { get; set; } = string.Empty;
        public bool IsRecommended { get; set; }
        public bool IsLatest { get; set; }
    }
}
