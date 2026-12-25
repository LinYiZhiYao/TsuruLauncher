using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using TsuruLauncher.Controls;
using TsuruLauncher.Models;
using TsuruLauncher.Services;
using TsuruLauncher.Services.Animation;
using TsuruLauncher.ViewModels;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace TsuruLauncher.Views
{
    public partial class VersionSettingsPage : Page
    {
        private readonly GameInstance _version;
        private VersionSettings _settings = new();
        private string _startTab = "general";
        private string _currentTabTag = "general";
        private bool _syncingUi;
        private int _jvmPresetCursor;

        private static readonly (string Name, string Args)[] JvmPresets =
        {
            ("Java 21+ 分代 ZGC（极低卡顿）", "-XX:+UseZGC -XX:+ZGenerational -XX:+AlwaysPreTouch"),
            ("Aikar G1GC（大型整合包推荐）", "-XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200 -XX:+UnlockExperimentalVMOptions -XX:+DisableExplicitGC -XX:G1NewSizePercent=30 -XX:G1MaxNewSizePercent=40 -XX:G1HeapRegionSize=8M"),
            ("极简低内存占用", "-XX:+UseG1GC -XX:MaxGCPauseMillis=100 -XX:G1ReservePercent=15")
        };

        public VersionSettingsPage(GameInstance version)
        {
            _version = version;
            _syncingUi = true;
            InitializeComponent();
            Loaded += (_, __) => RefreshMemoryBarVisual();
            InitializePage();
        }

        public VersionSettingsPage(GameInstance version, string startTab) : this(version)
        {
            _startTab = NormalizeTab(startTab);
            ApplyStartTab();
        }

        private static string NormalizeTab(string? tab) => (tab ?? "general").ToLowerInvariant() switch
        {
            "overview" or "general" => "general",
            "install" => "install",
            "mods" or "content" => "mods",
            "window" => "window",
            "java" or "settings" => "java",
            "hooks" or "maintenance" => "hooks",
            _ => "general"
        };

        private void InitializePage()
        {
            _settings = LoadVersionSettings(_version.Id);
            HeaderVersionName.Text = _version.Id;
            BindAllControlsFromSettings();
            ApplyStartTab();
        }

        private void ApplyStartTab()
        {
            RadioButton target = _startTab switch
            {
                "install" => TabInstall,
                "mods" => TabMods,
                "window" => TabWindow,
                "java" => TabJava,
                "hooks" => TabHooks,
                _ => TabGeneral
            };
            target.IsChecked = true;
            ShowTab(_startTab, animate: false);
        }

        // ═════════════════════════ 配置读写（全字段落盘 tsuru_profile.json） ═════════════════════════

        private VersionSettings LoadVersionSettings(string versionId)
        {
            var s = new VersionSettings
            {
                VersionId = versionId,
                CustomName = _version.Id,
                VersionIsolation = true,
                MemoryMode = MemoryAllocation.FollowGlobal,
                MinMemoryMB = 512,
                MaxMemoryMB = 4096,
                WindowWidth = 854,
                WindowHeight = 480,
                UpdateChannel = "release",
                LaunchTimeoutSeconds = 60
            };

            try
            {
                string configPath = GameService.ResolveProfilePath(_version.GameDir);
                if (File.Exists(configPath))
                {
                    var json = JObject.Parse(File.ReadAllText(configPath));
                    if (json.ContainsKey("UseGlobalSettings"))
                        s.MemoryMode = (bool?)json["UseGlobalSettings"] == false ? MemoryAllocation.Custom : MemoryAllocation.FollowGlobal;
                    if (json.ContainsKey("CustomMemoryMb")) s.MaxMemoryMB = Math.Max(512, (int?)json["CustomMemoryMb"] ?? 4096);
                    if (json.ContainsKey("CustomMinMemoryMb")) s.MinMemoryMB = Math.Max(256, (int?)json["CustomMinMemoryMb"] ?? 512);
                    if (json.ContainsKey("CustomJavaPath")) s.JavaPath = json["CustomJavaPath"]?.ToString() ?? "";
                    if (json.ContainsKey("CustomJvmArgs")) s.Description = json["CustomJvmArgs"]?.ToString() ?? "";
                    if (json.ContainsKey("WindowTitle")) s.WindowTitle = json["WindowTitle"]?.ToString() ?? "";
                    if (json.ContainsKey("CustomInfo")) s.CustomInfo = json["CustomInfo"]?.ToString() ?? "";
                    if (json.ContainsKey("GameArgs")) s.GameArgs = json["GameArgs"]?.ToString() ?? "";
                    if (json.ContainsKey("PreLaunchCommand")) s.PreLaunchCommand = json["PreLaunchCommand"]?.ToString() ?? "";
                    if (json.ContainsKey("VersionIsolation")) s.VersionIsolation = (bool?)json["VersionIsolation"] ?? true;
                    if (json.ContainsKey("DisableModUpdate")) s.DisableModUpdate = (bool?)json["DisableModUpdate"] ?? false;
                    if (json.ContainsKey("IgnoreJavaCompatibility")) s.IgnoreJavaCompatibility = (bool?)json["IgnoreJavaCompatibility"] ?? false;
                    if (json.ContainsKey("DisableFileVerify")) s.DisableFileVerify = (bool?)json["DisableFileVerify"] ?? false;
                    if (json.ContainsKey("DisableLaunchWrapper")) s.DisableLaunchWrapper = (bool?)json["DisableLaunchWrapper"] ?? false;

                    if (json.ContainsKey("CustomIconPath")) s.IconPath = json["CustomIconPath"]?.ToString() ?? "";
                    if (json.ContainsKey("UpdateChannel")) s.UpdateChannel = json["UpdateChannel"]?.ToString() ?? "release";
                    if (json.ContainsKey("CustomWindowSettings")) s.CustomWindowSettings = (bool?)json["CustomWindowSettings"] ?? false;
                    if (json.ContainsKey("CustomWindowWidth")) s.WindowWidth = Math.Max(320, (int?)json["CustomWindowWidth"] ?? 854);
                    if (json.ContainsKey("CustomWindowHeight")) s.WindowHeight = Math.Max(240, (int?)json["CustomWindowHeight"] ?? 480);
                    if (json.ContainsKey("CustomFullscreen")) s.Fullscreen = (bool?)json["CustomFullscreen"] ?? false;
                    if (json.ContainsKey("CustomMaximizeWindow")) s.MaximizeWindow = (bool?)json["CustomMaximizeWindow"] ?? false;
                    if (json.ContainsKey("UseCustomJava")) s.UseCustomJava = (bool?)json["UseCustomJava"] ?? !string.IsNullOrWhiteSpace(s.JavaPath);
                    if (json.ContainsKey("UseCustomJvmArgs")) s.UseCustomJvmArgs = (bool?)json["UseCustomJvmArgs"] ?? !string.IsNullOrWhiteSpace(s.Description);
                    if (json.ContainsKey("CustomEnvVars")) s.CustomEnvVars = json["CustomEnvVars"]?.ToString() ?? "";
                    s.UseCustomEnvVars = !string.IsNullOrWhiteSpace(s.CustomEnvVars);
                    if (json.ContainsKey("UseCustomHooks")) s.UseCustomHooks = (bool?)json["UseCustomHooks"] ?? !string.IsNullOrWhiteSpace(s.PreLaunchCommand);
                    if (json.ContainsKey("LaunchTimeoutSeconds")) s.LaunchTimeoutSeconds = Math.Clamp((int?)json["LaunchTimeoutSeconds"] ?? 60, 30, 600);
                    s.UseCustomTimeout = s.LaunchTimeoutSeconds != 60;
                }
            }
            catch { }

            return s;
        }

        private void SaveVersionSettings()
        {
            try
            {
                // 同步写回内存 GameInstance 对象，避免本次不重启启动器时取到旧值
                _version.UseGlobalSettings = _settings.MemoryMode != MemoryAllocation.Custom;
                _version.CustomMemoryMb = _settings.MaxMemoryMB;
                _version.CustomMinMemoryMb = _settings.MinMemoryMB;
                _version.CustomJavaPath = _settings.UseCustomJava ? _settings.JavaPath : "";
                _version.CustomJvmArgs = _settings.UseCustomJvmArgs ? _settings.Description : "";
                _version.WindowTitle = _settings.WindowTitle;
                _version.GameArgs = _settings.GameArgs;
                _version.PreLaunchCommand = _settings.UseCustomHooks ? _settings.PreLaunchCommand : "";
                _version.DisableModUpdate = _settings.DisableModUpdate;
                _version.IgnoreJavaCompatibility = _settings.IgnoreJavaCompatibility;
                _version.DisableFileVerify = _settings.DisableFileVerify;
                _version.DisableLaunchWrapper = _settings.DisableLaunchWrapper;
                _version.CustomIconPath = _settings.IconPath;
                _version.UpdateChannel = _settings.UpdateChannel;
                _version.CustomWindowSettings = _settings.CustomWindowSettings;
                _version.CustomWindowWidth = _settings.WindowWidth;
                _version.CustomWindowHeight = _settings.WindowHeight;
                _version.CustomFullscreen = _settings.Fullscreen;
                _version.CustomMaximizeWindow = _settings.MaximizeWindow;
                _version.UseCustomJava = _settings.UseCustomJava;
                _version.UseCustomJvmArgs = _settings.UseCustomJvmArgs;
                _version.CustomEnvVars = _settings.UseCustomEnvVars ? _settings.CustomEnvVars : "";
                _version.UseCustomHooks = _settings.UseCustomHooks;
                _version.LaunchTimeoutSeconds = _settings.UseCustomTimeout ? _settings.LaunchTimeoutSeconds : 60;

                var json = new JObject
                {
                    ["UseGlobalSettings"] = _version.UseGlobalSettings,
                    ["CustomMemoryMb"] = _settings.MaxMemoryMB,
                    ["CustomMinMemoryMb"] = _settings.MinMemoryMB,
                    ["CustomJavaPath"] = _settings.JavaPath,
                    ["CustomJvmArgs"] = _settings.Description,
                    ["WindowTitle"] = _settings.WindowTitle,
                    ["CustomInfo"] = _settings.CustomInfo,
                    ["GameArgs"] = _settings.GameArgs,
                    ["PreLaunchCommand"] = _settings.PreLaunchCommand,
                    ["VersionIsolation"] = _settings.VersionIsolation,
                    ["DisableModUpdate"] = _settings.DisableModUpdate,
                    ["IgnoreJavaCompatibility"] = _settings.IgnoreJavaCompatibility,
                    ["DisableFileVerify"] = _settings.DisableFileVerify,
                    ["DisableLaunchWrapper"] = _settings.DisableLaunchWrapper,
                    ["CustomIconPath"] = _settings.IconPath,
                    ["UpdateChannel"] = _settings.UpdateChannel,
                    ["CustomWindowSettings"] = _settings.CustomWindowSettings,
                    ["CustomWindowWidth"] = _settings.WindowWidth,
                    ["CustomWindowHeight"] = _settings.WindowHeight,
                    ["CustomFullscreen"] = _settings.Fullscreen,
                    ["CustomMaximizeWindow"] = _settings.MaximizeWindow,
                    ["UseCustomJava"] = _settings.UseCustomJava,
                    ["UseCustomJvmArgs"] = _settings.UseCustomJvmArgs,
                    ["CustomEnvVars"] = _settings.CustomEnvVars,
                    ["UseCustomHooks"] = _settings.UseCustomHooks,
                    ["LaunchTimeoutSeconds"] = _settings.LaunchTimeoutSeconds
                };

                Directory.CreateDirectory(_version.GameDir);
                string configPath = Path.Combine(_version.GameDir, GameService.ProfileFileName);
                File.WriteAllText(configPath, json.ToString(Newtonsoft.Json.Formatting.Indented));

                try
                {
                    string legacyPath = Path.Combine(_version.GameDir, GameService.LegacyProfileFileName);
                    if (File.Exists(legacyPath)) File.Delete(legacyPath);
                }
                catch { }
            }
            catch { }
        }

        private void BindAllControlsFromSettings()
        {
            _syncingUi = true;
            try
            {
                // 1. 通用
                GeneralNameBox.Text = _version.Id;
                GeneralGameDirText.Text = _version.GameDir;
                GeneralGameDirText.ToolTip = _version.GameDir;
                GeneralIsolationSwitch.IsChecked = _settings.VersionIsolation;
                ApplyIconPreview(_settings.IconPath);

                ChannelRelease.IsChecked = _settings.UpdateChannel == "release";
                ChannelBeta.IsChecked = _settings.UpdateChannel == "beta";
                ChannelAlpha.IsChecked = _settings.UpdateChannel == "alpha";
                UpdateChannelHint(_settings.UpdateChannel);

                // 2. 安装信息
                InstallPlatformText.Text = DetectLoaderDisplayName(_version);
                InstallGameVerText.Text = InferMinecraftVersion(_version.Id) ?? _version.Id;
                InstallJavaReqText.Text = $"Java {Math.Max(8, _version.RequiredJavaVersion)}+";
                var mainVm = Application.Current?.MainWindow?.DataContext as MainViewModel;
                InstallPlayStatText.Text = mainVm != null
                    ? $"{mainVm.PlayTimeText} · 启动 {mainVm.LaunchCountText} 次 · 上次 {mainVm.LastPlayedText}"
                    : "尚未游玩";

                // 4. 游戏窗口
                ChkCustomWindow.IsChecked = _settings.CustomWindowSettings;
                SwitchFullscreen.IsChecked = _settings.Fullscreen;
                SwitchMaximize.IsChecked = _settings.MaximizeWindow;
                WindowWidthBox.Text = _settings.WindowWidth.ToString();
                WindowHeightBox.Text = _settings.WindowHeight.ToString();
                WindowTitleBox.Text = _settings.WindowTitle;
                SyncWindowFieldsState();

                // 5. Java 及内存
                ChkCustomJava.IsChecked = _settings.UseCustomJava;
                string displayJava = !string.IsNullOrWhiteSpace(_settings.JavaPath)
                    ? _settings.JavaPath
                    : (ConfigService.Instance.Settings.JavaPath ?? "");
                JavaPathBox.Text = displayJava;
                JavaPathBox.IsEnabled = _settings.UseCustomJava;
                RefreshJavaValidityBadge(displayJava);

                var (totalMb, _, _) = LaunchService.GetSystemMemorySnapshotMB();
                long sliderMax = Math.Max(4096, totalMb);
                RamSlider.Maximum = sliderMax;
                RamMaxLabel.Text = $"{sliderMax} MB";
                ChkCustomMemory.IsChecked = _settings.MemoryMode == MemoryAllocation.Custom;
                int effectiveGlobalRam = Math.Clamp(Math.Max(1024, ConfigService.Instance.Settings.MaxRam), 512, (int)sliderMax);
                int curRam = _settings.MemoryMode == MemoryAllocation.Custom
                    ? Math.Clamp(_settings.MaxMemoryMB, 512, (int)sliderMax)
                    : effectiveGlobalRam;
                RamSlider.Value = curRam;
                RamNumericBox.Text = curRam.ToString();
                SyncMemoryControlsState();
                RefreshMemoryBarVisual();

                ChkCustomJvmArgs.IsChecked = _settings.UseCustomJvmArgs;
                JvmArgsInput.Text = _settings.Description;
                JvmArgsInput.IsEnabled = _settings.UseCustomJvmArgs;

                ChkCustomEnv.IsChecked = _settings.UseCustomEnvVars;
                EnvVarsInput.Text = _settings.CustomEnvVars;
                EnvVarsInput.IsEnabled = _settings.UseCustomEnvVars;

                // 6. 启动准备
                ChkCustomHooks.IsChecked = _settings.UseCustomHooks;
                ChkCustomTimeout.IsChecked = _settings.UseCustomTimeout;
                HookTimeoutBox.Text = _settings.LaunchTimeoutSeconds.ToString();
                PreLaunchCmdBox.Text = _settings.PreLaunchCommand;
                ExtraGameArgsBox.Text = _settings.GameArgs;
                SyncHooksFieldsState();

                SwitchIgnoreJava.IsChecked = _settings.IgnoreJavaCompatibility;
                SwitchDisableVerify.IsChecked = _settings.DisableFileVerify;
                SwitchDisableModUpdate.IsChecked = _settings.DisableModUpdate;
            }
            finally
            {
                _syncingUi = false;
            }
        }

        // ═════════════════════════ 导航切换（平滑液态淡入 + 微上浮） ═════════════════════════

        private void TabButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not RadioButton rb || rb.Tag is not string tag) return;
            if (string.Equals(_currentTabTag, tag, StringComparison.Ordinal)) return;
            ShowTab(tag, animate: true);
        }

        private void ShowTab(string tag, bool animate)
        {
            _currentTabTag = tag;
            RightScroll.ScrollToTop();

            FrameworkElement active = tag switch
            {
                "install" => PanelInstall,
                "mods" => PanelContent,
                "window" => PanelWindow,
                "java" => PanelJava,
                "hooks" => PanelHooks,
                _ => PanelGeneral
            };

            PanelGeneral.Visibility = ReferenceEquals(active, PanelGeneral) ? Visibility.Visible : Visibility.Collapsed;
            PanelInstall.Visibility = ReferenceEquals(active, PanelInstall) ? Visibility.Visible : Visibility.Collapsed;
            PanelContent.Visibility = ReferenceEquals(active, PanelContent) ? Visibility.Visible : Visibility.Collapsed;
            PanelWindow.Visibility = ReferenceEquals(active, PanelWindow) ? Visibility.Visible : Visibility.Collapsed;
            PanelJava.Visibility = ReferenceEquals(active, PanelJava) ? Visibility.Visible : Visibility.Collapsed;
            PanelHooks.Visibility = ReferenceEquals(active, PanelHooks) ? Visibility.Visible : Visibility.Collapsed;

            if (tag == "mods") ShowContentTab(_contentCategory);
            if (tag == "java") RefreshMemoryBarVisual();

            if (animate)
                PageTransition.PlayContentFadeIn(active, staggerChildren: false, offsetY: 14, fromScale: 0.99);
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            SaveVersionSettings();
            if (NavigationService?.CanGoBack == true) NavigationService.GoBack();
            else if (Application.Current.MainWindow is MainWindow mw) mw.NavigateTo("home");
        }

        private void QuickLaunch_Click(object sender, RoutedEventArgs e)
        {
            SaveVersionSettings();
            if (Application.Current.MainWindow is MainWindow { DataContext: MainViewModel vm })
            {
                var match = vm.GameVersions.FirstOrDefault(v => v.Id == _version.Id);
                if (match != null)
                {
                    vm.SelectedVersion = match;
                    if (vm.LaunchGameCommand.CanExecute(null))
                        vm.LaunchGameCommand.Execute(null);
                    return;
                }
            }
            iOS26Dialog.Show("未找到对应版本，请返回主页选择版本。", "提示", DialogIcon.Warning);
        }

        // ═════════════════════════ 1. 通用 Tab 交互 ═════════════════════════

        private void ApplyIconPreview(string? path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 192;
                    bmp.UriSource = new Uri(path, UriKind.Absolute);
                    bmp.EndInit();
                    bmp.Freeze();

                    BigIconImage.Source = bmp;
                    BigIconImage.Visibility = Visibility.Visible;
                    BigFallbackIcon.Visibility = Visibility.Collapsed;

                    HeaderIconImage.Source = bmp;
                    HeaderIconImage.Visibility = Visibility.Visible;
                    HeaderFallbackIcon.Visibility = Visibility.Collapsed;
                    return;
                }
            }
            catch { }

            BigIconImage.Visibility = Visibility.Collapsed;
            BigFallbackIcon.Visibility = Visibility.Visible;
            HeaderIconImage.Visibility = Visibility.Collapsed;
            HeaderFallbackIcon.Visibility = Visibility.Visible;
        }

        private void PickIcon_Click(object sender, MouseButtonEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择实例自定义图标",
                Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                Directory.CreateDirectory(_version.GameDir);
                string ext = Path.GetExtension(dlg.FileName);
                string dest = Path.Combine(_version.GameDir, "tsuru_icon" + ext);
                File.Copy(dlg.FileName, dest, overwrite: true);
                _settings.IconPath = dest;
                ApplyIconPreview(dest);
                SaveVersionSettings();
            }
            catch (Exception ex)
            {
                iOS26Dialog.Show($"更换图标失败：{ex.Message}", "错误", DialogIcon.Error);
            }
        }

        private void ResetIcon_Click(object sender, RoutedEventArgs e)
        {
            _settings.IconPath = "";
            ApplyIconPreview(null);
            SaveVersionSettings();
        }

        private void CreateShortcut_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string exePath = Environment.ProcessPath
                    ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TsuruLauncher.exe");
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string safeName = string.Join("_", _version.Id.Split(Path.GetInvalidFileNameChars()));
                string lnkPath = Path.Combine(desktop, $"MC - {safeName}.lnk");

                Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) throw new InvalidOperationException("系统缺少 WScript.Shell 组件");

                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(lnkPath);
                shortcut.TargetPath = exePath;
                shortcut.Arguments = $"--launch \"{_version.Id}\"";
                shortcut.WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppDomain.CurrentDomain.BaseDirectory;
                shortcut.Description = $"通过 Tsuru Launcher 一键启动 {_version.Id}";
                shortcut.IconLocation = exePath + ",0";
                shortcut.Save();

                (Application.Current?.MainWindow?.DataContext as MainViewModel)?.NotificationService
                    .ShowSuccess("快捷方式已创建", $"桌面已生成「MC - {safeName}」，双击即可直启！");
            }
            catch (Exception ex)
            {
                iOS26Dialog.Show($"创建桌面快捷方式失败：{ex.Message}", "错误", DialogIcon.Error);
            }
        }

        private void GeneralIsolation_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.VersionIsolation = GeneralIsolationSwitch.IsChecked == true;
            SaveVersionSettings();
        }

        private void UpdateChannel_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncingUi || sender is not RadioButton rb || rb.Tag is not string ch) return;
            _settings.UpdateChannel = ch;
            UpdateChannelHint(ch);
            SaveVersionSettings();
        }

        private void UpdateChannelHint(string ch)
        {
            if (ChannelHintText == null) return;
            ChannelHintText.Text = ch switch
            {
                "beta" => "将同时检查正式版与 Beta 测试版更新。",
                "alpha" => "将检查所有渠道更新（包含实验性 Alpha 构建）。",
                _ => "只有正式版会被显示为可用更新。"
            };
        }

        private void OpenDir_Click(object sender, RoutedEventArgs e) => OpenFolder(_version.GameDir);

        private async void CloneInstance_Click(object sender, RoutedEventArgs e)
        {
            string versionsRoot = Path.Combine(_version.RootPath, "versions");
            string srcDir = Path.Combine(versionsRoot, _version.Id);
            if (!Directory.Exists(srcDir))
            {
                iOS26Dialog.Show("未找到源实例目录。", "克隆失败", DialogIcon.Warning);
                return;
            }
            string newId = _version.Id + "-copy";
            int n = 2;
            while (Directory.Exists(Path.Combine(versionsRoot, newId))) newId = $"{_version.Id}-copy{n++}";

            if (iOS26Dialog.Show($"将实例「{_version.Id}」克隆为「{newId}」（包含版本核心、Mods 与配置）？",
                "克隆实例", DialogIcon.Info, DialogButtons.YesNo) != true) return;

            try
            {
                string destDir = Path.Combine(versionsRoot, newId);
                await Task.Run(() =>
                {
                    CopyDirRecursive(srcDir, destDir, new[] { "natives", "logs", "crash-reports", "saves" });
                    string oldJson = Path.Combine(destDir, _version.Id + ".json");
                    string newJson = Path.Combine(destDir, newId + ".json");
                    if (File.Exists(oldJson))
                    {
                        var j = JObject.Parse(File.ReadAllText(oldJson));
                        j["id"] = newId;
                        File.WriteAllText(newJson, j.ToString(Newtonsoft.Json.Formatting.Indented));
                        File.Delete(oldJson);
                    }
                    string oldJar = Path.Combine(destDir, _version.Id + ".jar");
                    string newJar = Path.Combine(destDir, newId + ".jar");
                    if (File.Exists(oldJar) && !File.Exists(newJar)) File.Move(oldJar, newJar);
                });

                if (Application.Current.MainWindow?.DataContext is MainViewModel vm)
                {
                    await vm.LoadVersionsAsync();
                    vm.NotificationService.ShowSuccess("克隆完成", $"已生成新实例「{newId}」");
                }
            }
            catch (Exception ex)
            {
                iOS26Dialog.Show($"克隆失败：{ex.Message}", "错误", DialogIcon.Error);
            }
        }

        private static void CopyDirRecursive(string src, string dst, string[] skip)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), overwrite: true);
            foreach (var d in Directory.GetDirectories(src))
            {
                string name = Path.GetFileName(d);
                if (skip.Any(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase))) continue;
                CopyDirRecursive(d, Path.Combine(dst, name), skip);
            }
        }

        private async void ExportInstance_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Modrinth 整合包 (*.mrpack)|*.mrpack|压缩包 (*.zip)|*.zip",
                FileName = $"{_version.Id}.mrpack",
                Title = "导出整合包"
            };
            if (dlg.ShowDialog() != true) return;

            var vm = Application.Current.MainWindow?.DataContext as MainViewModel;
            vm?.NotificationService.ShowInfo("正在导出", $"正在打包「{_version.Id}」…");
            try
            {
                if (dlg.FileName.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase))
                {
                    var svc = new Services.Ecosystem.ModpackService();
                    await svc.ExportMrPackAsync(_version, dlg.FileName);
                }
                else
                {
                    await GameExportService.ExportGameAsync(_version, new ExportOptions
                    {
                        ExportPath = dlg.FileName,
                        ModpackName = _version.Id,
                        ModpackVersion = "1.0.0",
                        IncludeGameCore = true,
                        IncludeGameSettings = true,
                        IncludeMods = true,
                        IncludeResourcePacks = true,
                        IncludeShaderPacks = true
                    }, progress: null);
                }
                iOS26Dialog.Show($"导出完成：\n{dlg.FileName}", "导出成功", DialogIcon.Success);
            }
            catch (Exception ex)
            {
                iOS26Dialog.Show($"导出失败：{ex.Message}", "错误", DialogIcon.Error);
            }
        }

        private async void DeleteInstance_Click(object sender, RoutedEventArgs e)
        {
            if (iOS26Dialog.Show($"确定要永久删除实例「{_version.Id}」吗？此操作不可恢复！",
                "删除实例", DialogIcon.Warning, DialogButtons.YesNo) != true) return;

            try
            {
                await Task.Run(() =>
                {
                    string path = Path.Combine(_version.RootPath, "versions", _version.Id);
                    if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                });
                if (Application.Current.MainWindow?.DataContext is MainViewModel vm)
                    await vm.LoadVersionsAsync();
                if (NavigationService?.CanGoBack == true) NavigationService.GoBack();
            }
            catch (Exception ex)
            {
                iOS26Dialog.Show($"删除失败：{ex.Message}", "错误", DialogIcon.Error);
            }
        }

        // ═════════════════════════ 2. 安装信息 Tab 交互 ═════════════════════════

        private void OpenLoaderInstaller_Click(object sender, RoutedEventArgs e)
        {
            string mcVer = InferMinecraftVersion(_version.Id) ?? _version.Id;
            NavigationService?.Navigate(new LoaderSelectionPage(new DownloadableVersion { Id = mcVer, Type = _version.Type }));
        }

        // ═════════════════════════ 4. 游戏窗口 Tab 交互 ═════════════════════════

        private void SyncWindowFieldsState()
        {
            if (ChkCustomWindow == null || WindowFieldsPanel == null) return;
            bool on = ChkCustomWindow.IsChecked == true;
            WindowFieldsPanel.IsEnabled = on;
            WindowFieldsPanel.Opacity = on ? 1.0 : 0.45;
        }

        private void WindowSettings_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.CustomWindowSettings = ChkCustomWindow.IsChecked == true;
            _settings.Fullscreen = SwitchFullscreen.IsChecked == true;
            _settings.MaximizeWindow = SwitchMaximize.IsChecked == true;
            SyncWindowFieldsState();
            SaveVersionSettings();
        }

        private void WindowField_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            if (int.TryParse(WindowWidthBox.Text.Trim(), out int w) && w >= 320 && w <= 7680)
                _settings.WindowWidth = w;
            else
                WindowWidthBox.Text = _settings.WindowWidth.ToString();

            if (int.TryParse(WindowHeightBox.Text.Trim(), out int h) && h >= 240 && h <= 4320)
                _settings.WindowHeight = h;
            else
                WindowHeightBox.Text = _settings.WindowHeight.ToString();

            _settings.WindowTitle = (WindowTitleBox.Text ?? "").Trim();
            SaveVersionSettings();
        }

        // ═════════════════════════ 5. Java 及内存 Tab 交互 ═════════════════════════

        private void JavaToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.UseCustomJava = ChkCustomJava.IsChecked == true;
            JavaPathBox.IsEnabled = _settings.UseCustomJava;
            RefreshJavaValidityBadge(JavaPathBox.Text);
            SaveVersionSettings();
        }

        private void RefreshJavaValidityBadge(string? path)
        {
            if (JavaValidBadge == null || JavaValidIcon == null) return;
            bool valid = !string.IsNullOrWhiteSpace(path) && File.Exists(path.Trim());
            if (valid)
            {
                JavaValidBadge.Background = new SolidColorBrush(Color.FromArgb(34, 16, 185, 129));
                JavaValidBadge.BorderBrush = Themed("SuccessBrush");
                JavaValidIcon.Symbol = SymbolRegular.Checkmark24;
                JavaValidIcon.Foreground = Themed("SuccessBrush");
                JavaValidBadge.ToolTip = "Java 可执行文件有效";
            }
            else
            {
                JavaValidBadge.Background = new SolidColorBrush(Color.FromArgb(34, 245, 158, 11));
                JavaValidBadge.BorderBrush = Themed("WarningBrush");
                JavaValidIcon.Symbol = SymbolRegular.Warning24;
                JavaValidIcon.Foreground = Themed("WarningBrush");
                JavaValidBadge.ToolTip = "未检测到有效的 Java 路径（可点击自动匹配或安装推荐版本）";
            }
        }

        private async void InstallRecommendedJava_Click(object sender, RoutedEventArgs e)
        {
            int need = Math.Max(8, _version.RequiredJavaVersion);
            BtnInstallJava.IsEnabled = false;
            JavaHelperStatusText.Text = $"正在自动下载并配置 Java {need}…";
            try
            {
                var status = new Progress<string>(s => JavaHelperStatusText.Text = s);
                var progress = new Progress<double>(_ => { });
                string exe = await JavaRuntimeService.EnsureAsync(need, progress, status);
                new JavaService().ClearCache();

                ChkCustomJava.IsChecked = true;
                JavaPathBox.Text = exe;
                _settings.UseCustomJava = true;
                _settings.JavaPath = exe;
                RefreshJavaValidityBadge(exe);
                SaveVersionSettings();
                JavaHelperStatusText.Text = $"Java {need} 已安装就绪！";
            }
            catch (Exception ex)
            {
                JavaHelperStatusText.Text = $"安装失败：{ex.Message}";
            }
            finally
            {
                BtnInstallJava.IsEnabled = true;
            }
        }

        private void AutoSelectJava_Click(object sender, RoutedEventArgs e)
        {
            var svc = new JavaService();
            svc.ClearCache();
            string? best = svc.AutoDetectBestJava(_version.RequiredJavaVersion) ?? svc.AutoDetectBestJava(0);
            if (string.IsNullOrEmpty(best))
            {
                JavaHelperStatusText.Text = "本机未搜索到合适 Java，可点击「安装推荐版本」自动获取。";
                return;
            }
            ChkCustomJava.IsChecked = true;
            JavaPathBox.Text = best;
            _settings.UseCustomJava = true;
            _settings.JavaPath = best;
            RefreshJavaValidityBadge(best);
            SaveVersionSettings();
            JavaHelperStatusText.Text = "已匹配本机最佳 Java 运行时。";
        }

        private void BrowseJava_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择 Java 可执行文件",
                Filter = "Java (javaw.exe;java.exe)|javaw.exe;java.exe|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            ChkCustomJava.IsChecked = true;
            JavaPathBox.Text = dlg.FileName;
            _settings.UseCustomJava = true;
            _settings.JavaPath = dlg.FileName;
            RefreshJavaValidityBadge(dlg.FileName);
            SaveVersionSettings();
        }

        private void MemoryToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.MemoryMode = ChkCustomMemory.IsChecked == true ? MemoryAllocation.Custom : MemoryAllocation.FollowGlobal;
            SyncMemoryControlsState();
            _syncingUi = true;
            try
            {
                int displayMb = _settings.MemoryMode == MemoryAllocation.Custom
                    ? Math.Clamp(_settings.MaxMemoryMB, 512, (int)RamSlider.Maximum)
                    : Math.Clamp(Math.Max(1024, ConfigService.Instance.Settings.MaxRam), 512, (int)RamSlider.Maximum);
                RamSlider.Value = displayMb;
                RamNumericBox.Text = displayMb.ToString();
            }
            finally { _syncingUi = false; }
            RefreshMemoryBarVisual();
            SaveVersionSettings();
        }

        private void SyncMemoryControlsState()
        {
            if (ChkCustomMemory == null || RamSlider == null || RamNumericBox == null) return;
            bool custom = ChkCustomMemory.IsChecked == true;
            RamSlider.IsEnabled = custom;
            RamNumericBox.IsEnabled = custom;
        }

        private void RamSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_syncingUi || RamNumericBox == null) return;
            int mb = (int)Math.Round(RamSlider.Value);
            _settings.MaxMemoryMB = mb;
            _syncingUi = true;
            RamNumericBox.Text = mb.ToString();
            _syncingUi = false;
            RefreshMemoryBarVisual();
            SaveVersionSettings();
        }

        private void RamNumeric_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            if (int.TryParse(RamNumericBox.Text.Trim(), out int mb))
            {
                mb = Math.Clamp(mb, 512, (int)RamSlider.Maximum);
                _settings.MaxMemoryMB = mb;
                _syncingUi = true;
                RamSlider.Value = mb;
                RamNumericBox.Text = mb.ToString();
                _syncingUi = false;
                RefreshMemoryBarVisual();
                SaveVersionSettings();
            }
            else
            {
                RamNumericBox.Text = _settings.MaxMemoryMB.ToString();
            }
        }

        private void RefreshMemoryBarVisual()
        {
            if (RamColUsed == null || RamColGame == null || RamColFree == null) return;
            var (totalMb, availMb, usedMb) = LaunchService.GetSystemMemorySnapshotMB();
            long gameMb = _settings.MemoryMode == MemoryAllocation.Custom
                ? _settings.MaxMemoryMB
                : Math.Max(1024, ConfigService.Instance.Settings.MaxRam);

            long clampedGame = Math.Min(gameMb, Math.Max(0, totalMb - usedMb));
            long freeAfter = Math.Max(0, availMb - gameMb);

            double usedStar = Math.Max(1, usedMb);
            double gameStar = Math.Max(0.5, clampedGame);
            double freeStar = Math.Max(0.2, Math.Max(0, totalMb - usedMb - clampedGame));

            RamColUsed.Width = new GridLength(usedStar, GridUnitType.Star);
            RamColGame.Width = new GridLength(gameStar, GridUnitType.Star);
            RamColFree.Width = new GridLength(freeStar, GridUnitType.Star);

            RamLegendUsed.Text = $"已使用内存 {usedMb / 1024.0:F1} GB / {totalMb / 1024.0:F1} GB";
            RamLegendGame.Text = _settings.MemoryMode == MemoryAllocation.Custom
                ? $"游戏分配 {gameMb / 1024.0:F1} GB"
                : $"游戏分配 {gameMb / 1024.0:F1} GB（跟随全局）";
            RamLegendFree.Text = freeAfter > 0
                ? $"分配后剩余 {freeAfter / 1024.0:F1} GB"
                : "警告：接近系统可用上限";
        }

        private void JvmArgsToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.UseCustomJvmArgs = ChkCustomJvmArgs.IsChecked == true;
            JvmArgsInput.IsEnabled = _settings.UseCustomJvmArgs;
            SaveVersionSettings();
        }

        private void EnvToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.UseCustomEnvVars = ChkCustomEnv.IsChecked == true;
            EnvVarsInput.IsEnabled = _settings.UseCustomEnvVars;
            SaveVersionSettings();
        }

        private void CycleJvmPreset_Click(object sender, RoutedEventArgs e)
        {
            var preset = JvmPresets[_jvmPresetCursor % JvmPresets.Length];
            _jvmPresetCursor++;
            ChkCustomJvmArgs.IsChecked = true;
            JvmArgsInput.IsEnabled = true;
            JvmArgsInput.Text = preset.Args;
            _settings.UseCustomJvmArgs = true;
            _settings.Description = preset.Args;
            SaveVersionSettings();
            JavaHelperStatusText.Text = $"已套用预设：{preset.Name}";
        }

        private void JavaField_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.JavaPath = (JavaPathBox.Text ?? "").Trim();
            _settings.Description = (JvmArgsInput.Text ?? "").Trim();
            _settings.CustomEnvVars = (EnvVarsInput.Text ?? "").Trim();
            RefreshJavaValidityBadge(_settings.JavaPath);
            SaveVersionSettings();
        }

        // ═════════════════════════ 6. 启动准备 Tab 交互 ═════════════════════════

        private void SyncHooksFieldsState()
        {
            if (ChkCustomHooks == null || HooksFieldsPanel == null || HookTimeoutBox == null || ChkCustomTimeout == null) return;
            bool on = ChkCustomHooks.IsChecked == true;
            HooksFieldsPanel.IsEnabled = on;
            HooksFieldsPanel.Opacity = on ? 1.0 : 0.45;
            HookTimeoutBox.IsEnabled = on && ChkCustomTimeout.IsChecked == true;
        }

        private void HooksToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.UseCustomHooks = ChkCustomHooks.IsChecked == true;
            _settings.UseCustomTimeout = ChkCustomTimeout.IsChecked == true;
            SyncHooksFieldsState();
            SaveVersionSettings();
        }

        private void HooksField_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            if (int.TryParse(HookTimeoutBox.Text.Trim(), out int sec))
                _settings.LaunchTimeoutSeconds = Math.Clamp(sec, 30, 600);
            HookTimeoutBox.Text = _settings.LaunchTimeoutSeconds.ToString();
            _settings.PreLaunchCommand = (PreLaunchCmdBox.Text ?? "").Trim();
            _settings.GameArgs = (ExtraGameArgsBox.Text ?? "").Trim();
            SaveVersionSettings();
        }

        private void AdvancedSwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingUi) return;
            _settings.IgnoreJavaCompatibility = SwitchIgnoreJava.IsChecked == true;
            _settings.DisableFileVerify = SwitchDisableVerify.IsChecked == true;
            _settings.DisableModUpdate = SwitchDisableModUpdate.IsChecked == true;
            SaveVersionSettings();
        }

        // ═════════════════════════ 3. 内容与 Mod 管理（美西螈极简行样式） ═════════════════════════

        private string _contentCategory = "mods";
        private Grid? _contentPillRow;
        private readonly List<RadioButton> _contentPillButtons = new();

        private static readonly (string Key, string Label, string Dir, string Hint)[] ContentCategories =
        {
            ("mods", "模组", "mods", "管理本实例的 Mod（支持一键批量更新）"),
            ("resourcepacks", "资源包", "resourcepacks", "材质、声音与字体"),
            ("shaderpacks", "光影", "shaderpacks", "需要 Iris / OptiFine 生效"),
            ("worlds", "世界", "saves", "本地单人存档"),
            ("screenshots", "截图", "screenshots", "游戏内 F2 截图"),
            ("logs", "日志", "logs", "运行与崩溃日志")
        };

        private string GetContentPath(string key)
        {
            string baseDir = string.IsNullOrEmpty(_version.GameDir) ? _version.RootPath : _version.GameDir;
            var match = ContentCategories.FirstOrDefault(c => c.Key == key);
            return Path.Combine(baseDir, string.IsNullOrEmpty(match.Dir) ? key : match.Dir);
        }

        private int CountContent(string key)
        {
            try
            {
                string dir = GetContentPath(key);
                if (!Directory.Exists(dir)) return 0;
                if (key == "worlds") return Directory.GetDirectories(dir).Length;
                return Directory.GetFiles(dir).Count(f => IsContentFile(f) && MatchesCategory(f, key));
            }
            catch { return 0; }
        }

        private static bool IsContentFile(string file)
        {
            string name = Path.GetFileName(file);
            return !name.StartsWith(".", StringComparison.Ordinal) &&
                   !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                   !name.EndsWith(".part", StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesCategory(string file, string key)
        {
            string name = Path.GetFileName(file).ToLowerInvariant();
            if (name.EndsWith(".disabled")) name = name[..^9];
            return key switch
            {
                "mods" => name.EndsWith(".jar") || name.EndsWith(".zip"),
                "resourcepacks" => name.EndsWith(".zip") || name.EndsWith(".jar"),
                "shaderpacks" => name.EndsWith(".zip"),
                "screenshots" => name.EndsWith(".png") || name.EndsWith(".jpg") || name.EndsWith(".jpeg"),
                "logs" => name.EndsWith(".log") || name.EndsWith(".txt") || name.EndsWith(".log.gz"),
                _ => true
            };
        }

        private Grid BuildContentPillRow(string activeKey)
        {
            if (_contentPillRow == null)
            {
                var indicator = new Border { CornerRadius = new CornerRadius(10), Opacity = 0.0 };
                indicator.SetResourceReference(Border.BackgroundProperty, "LiquidAccentBrush");

                var canvas = new Canvas { IsHitTestVisible = false };
                canvas.Children.Add(indicator);

                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var pillStyle = (Style)FindResource("SegTab");
                foreach (var item in ContentCategories)
                {
                    string k = item.Key;
                    var pill = new RadioButton
                    {
                        Style = pillStyle,
                        GroupName = "VersionContentCategory",
                        Tag = k,
                        ToolTip = item.Hint
                    };
                    pill.Click += (_, __) => ShowContentTab(k);
                    _contentPillButtons.Add(pill);
                    row.Children.Add(pill);
                }

                _contentPillRow = new Grid { Margin = new Thickness(0, 0, 0, 14) };
                SegmentedIndicator.SetHost(_contentPillRow, true);
                SegmentedIndicator.SetAxis(_contentPillRow, SegmentAxis.Both);
                SegmentedIndicator.SetIndicator(_contentPillRow, indicator);
                _contentPillRow.Children.Add(canvas);
                _contentPillRow.Children.Add(row);
            }
            else if (_contentPillRow.Parent is Panel oldParent)
            {
                oldParent.Children.Remove(_contentPillRow);
            }

            for (int i = 0; i < _contentPillButtons.Count && i < ContentCategories.Length; i++)
            {
                var item = ContentCategories[i];
                _contentPillButtons[i].Content = $"{item.Label} · {CountContent(item.Key)}";
                _contentPillButtons[i].IsChecked = string.Equals(item.Key, activeKey, StringComparison.Ordinal);
            }
            return _contentPillRow;
        }

        private void ShowContentTab(string category)
        {
            _contentCategory = category;
            DynamicContentHost.Children.Clear();
            DynamicContentHost.Children.Add(BuildContentPillRow(category));

            string path = GetContentPath(category);
            var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            var pillStyle = (Style)FindResource("SoftActionPill");

            if (category == "mods")
            {
                var updBtn = MakeToolbarPill("检查 Mod 更新", SymbolRegular.ArrowSync24, pillStyle, async () => await CheckAndUpdateModsAsync(path));
                toolbar.Children.Add(updBtn);
            }
            if (category == "mods" || category == "resourcepacks" || category == "shaderpacks")
            {
                toolbar.Children.Add(MakeToolbarPill("获取资源", SymbolRegular.ArrowDownload24, pillStyle, () =>
                {
                    if (Application.Current.MainWindow is MainWindow mw) mw.NavigateTo("resources");
                }));
            }
            if (category == "logs")
            {
                toolbar.Children.Add(MakeToolbarPill("上传 latest.log 至 mclo.gs", SymbolRegular.CloudArrowUp24, pillStyle, async () =>
                {
                    string latest = Path.Combine(path, "latest.log");
                    if (!File.Exists(latest)) { iOS26Dialog.Show("还没有 latest.log。", "提示", DialogIcon.Info); return; }
                    var (ok, res) = await MainViewModel.UploadLogToMcloGsAsync(latest);
                    if (ok) { try { Clipboard.SetText(res); } catch { } iOS26Dialog.Show($"已复制链接：\n{res}", "上传成功", DialogIcon.Success); }
                    else iOS26Dialog.Show($"上传失败：{res}", "错误", DialogIcon.Error);
                }));
            }
            toolbar.Children.Add(MakeToolbarPill("刷新", SymbolRegular.ArrowClockwise24, pillStyle, () => ShowContentTab(_contentCategory)));
            toolbar.Children.Add(MakeToolbarPill("打开文件夹", SymbolRegular.FolderOpen24, pillStyle, () => OpenFolder(path)));
            DynamicContentHost.Children.Add(toolbar);

            if (!Directory.Exists(path))
            {
                DynamicContentHost.Children.Add(BuildEmptyNotice("此目录尚未创建，点击「打开文件夹」即可自动创建。"));
                return;
            }

            if (category == "worlds")
            {
                var dirs = Directory.GetDirectories(path).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToArray();
                if (dirs.Length == 0) { DynamicContentHost.Children.Add(BuildEmptyNotice("还没有本地存档。")); return; }
                foreach (var d in dirs) DynamicContentHost.Children.Add(BuildSimpleRow(Path.GetFileName(d), d, isFolder: true, toggleable: false));
                return;
            }

            var files = Directory.GetFiles(path).Where(f => IsContentFile(f) && MatchesCategory(f, category)).ToList();
            if (category == "mods") files.Sort(StringComparer.OrdinalIgnoreCase);
            else files = files.OrderByDescending(File.GetLastWriteTime).ToList();

            if (files.Count == 0)
            {
                DynamicContentHost.Children.Add(BuildEmptyNotice(category == "logs" ? "还没有日志文件。" : "这里还是空的，点击「获取资源」去资源站挑选，或直接把文件拖进启动器窗口即可安装。"));
                return;
            }

            foreach (var f in files)
            {
                bool toggleable = category is "mods" or "resourcepacks" or "shaderpacks";
                string title = Path.GetFileName(f);
                if (category == "mods")
                {
                    bool disabled = f.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                    string realJar = disabled ? f[..^9] : f;
                    try { title = ModJarInspector.Inspect(realJar, disabled).DisplayNameOrFile; } catch { }
                }
                DynamicContentHost.Children.Add(BuildSimpleRow(title, f, isFolder: false, toggleable: toggleable));
            }
        }

        private static Button MakeToolbarPill(string text, SymbolRegular icon, Style pillStyle, Action onClick)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new SymbolIcon { Symbol = icon, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var btn = new Button { Content = sp, Style = pillStyle, Margin = new Thickness(0, 0, 8, 8) };
            btn.Click += (_, __) => onClick();
            return btn;
        }

        private Border BuildEmptyNotice(string text) => new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(20, 28, 20, 28),
            Background = Themed("Surface3Brush"),
            BorderBrush = Themed("GlassBorderBrush"),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                Foreground = Themed("TextTertiaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            }
        };

        private Border BuildSimpleRow(string title, string fullPath, bool isFolder, bool toggleable)
        {
            bool disabled = !isFolder && fullPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            var row = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 6),
                Background = Themed("Surface3Brush"),
                BorderBrush = Themed("GlassBorderBrush"),
                BorderThickness = new Thickness(1)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            textStack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Themed("TextPrimaryBrush"),
                Opacity = disabled ? 0.5 : 1.0,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            string meta = isFolder ? "存档目录" : FormatFileMeta(fullPath, disabled);
            textStack.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 11,
                Foreground = Themed("TextTertiaryBrush"),
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            grid.Children.Add(textStack);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (toggleable)
            {
                var sw = new ToggleSwitch { IsChecked = !disabled, Margin = new Thickness(0, 0, 8, 0) };
                sw.Checked += (_, __) => ToggleContentFile(fullPath, enable: true);
                sw.Unchecked += (_, __) => ToggleContentFile(fullPath, enable: false);
                actions.Children.Add(sw);
            }

            var delBtn = new Button
            {
                Width = 30,
                Height = 30,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                ToolTip = "删除",
                Content = new SymbolIcon { Symbol = SymbolRegular.Delete24, FontSize = 14, Foreground = Themed("DangerBrush") }
            };
            delBtn.Click += (_, __) => DeleteContentItem(fullPath, isFolder);
            actions.Children.Add(delBtn);

            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);
            row.Child = grid;
            return row;
        }

        private void ToggleContentFile(string path, bool enable)
        {
            try
            {
                string target = enable
                    ? (path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? path[..^9] : path)
                    : (path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? path : path + ".disabled");
                if (target != path && File.Exists(path)) File.Move(path, target);
            }
            catch (Exception ex) { iOS26Dialog.Show($"操作失败：{ex.Message}", "错误", DialogIcon.Error); }
            ShowContentTab(_contentCategory);
        }

        private void DeleteContentItem(string path, bool isFolder)
        {
            string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            if (iOS26Dialog.Show($"确定要删除「{name}」吗？此操作不可恢复！", "删除确认", DialogIcon.Warning, DialogButtons.YesNo) != true) return;
            try
            {
                if (isFolder) Directory.Delete(path, true);
                else File.Delete(path);
            }
            catch (Exception ex) { iOS26Dialog.Show($"删除失败：{ex.Message}", "错误", DialogIcon.Error); }
            ShowContentTab(_contentCategory);
        }

        private async Task CheckAndUpdateModsAsync(string modsDir)
        {
            if (!Directory.Exists(modsDir))
            {
                iOS26Dialog.Show("当前实例还没有 mods 文件夹。", "检查 Mod 更新", DialogIcon.Info);
                return;
            }
            var jars = Directory.GetFiles(modsDir, "*.jar");
            if (jars.Length == 0)
            {
                iOS26Dialog.Show("mods 文件夹中没有已启用的 .jar 模组。", "检查 Mod 更新", DialogIcon.Info);
                return;
            }

            var mainVm = Application.Current?.MainWindow?.DataContext as MainViewModel;
            mainVm?.NotificationService.ShowInfo("检查 Mod 更新", $"正在计算 {jars.Length} 个模组的 SHA-1 并批量查询 Modrinth…");

            try
            {
                var sha1Map = await Task.Run(() =>
                {
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var jar in jars)
                    {
                        try
                        {
                            using var sha1 = System.Security.Cryptography.SHA1.Create();
                            using var fs = File.OpenRead(jar);
                            map[Convert.ToHexString(sha1.ComputeHash(fs)).ToLowerInvariant()] = jar;
                        }
                        catch { }
                    }
                    return map;
                });

                var modrinth = new Services.Ecosystem.ModrinthService();
                var updates = await modrinth.CheckModUpdatesBatchAsync(sha1Map, InferLoaderSlug(_version), InferMinecraftVersion(_version.Id));

                if (updates.Count == 0)
                {
                    iOS26Dialog.Show($"已检查 {sha1Map.Count} 个 Mod，全部已是最新版本。", "检查 Mod 更新", DialogIcon.Success);
                    return;
                }

                var preview = updates.Take(10).Select(u => $"• {u.CurrentFileName} → {u.NewVersionNumber}").ToList();
                if (updates.Count > 10) preview.Add($"…以及其余 {updates.Count - 10} 个 Mod");

                if (iOS26Dialog.Show($"发现 {updates.Count} 个可更新 Mod：\n\n{string.Join("\n", preview)}\n\n旧版会自动备份至 mods\\.backup\\，是否全部更新？",
                    "发现 Mod 更新", DialogIcon.Info, DialogButtons.YesNo) != true) return;

                string backupDir = Path.Combine(modsDir, ".backup");
                Directory.CreateDirectory(backupDir);
                var downloader = new Services.Network.DownloadService(maxConcurrency: 4);
                int okCount = 0;
                foreach (var u in updates)
                {
                    try
                    {
                        string dest = Path.Combine(modsDir, u.NewFileName);
                        string tmp = dest + ".new";
                        await downloader.DownloadFileAsync(u.DownloadUrl, tmp, string.IsNullOrEmpty(u.NewSha1) ? null : u.NewSha1);
                        if (File.Exists(u.FilePath)) File.Move(u.FilePath, Path.Combine(backupDir, Path.GetFileName(u.FilePath)), overwrite: true);
                        File.Move(tmp, dest, overwrite: true);
                        okCount++;
                    }
                    catch { }
                }

                ShowContentTab("mods");
                iOS26Dialog.Show($"已成功更新 {okCount} / {updates.Count} 个 Mod。", "更新完成", DialogIcon.Success);
            }
            catch (Exception ex)
            {
                iOS26Dialog.Show($"检查更新失败：{ex.Message}", "错误", DialogIcon.Error);
            }
        }

        // ═════════════════════════ 通用小工具 ═════════════════════════

        private static string FormatFileMeta(string file, bool disabled)
        {
            try
            {
                var fi = new FileInfo(file);
                string size = fi.Length < 1024 ? $"{fi.Length} B"
                    : fi.Length < 1048576 ? $"{fi.Length / 1024.0:F1} KB"
                    : $"{fi.Length / 1048576.0:F1} MB";
                return (disabled ? "已禁用 · " : "") + $"{size} · {fi.LastWriteTime:yyyy-MM-dd HH:mm}";
            }
            catch { return ""; }
        }

        private static string DetectLoaderDisplayName(GameInstance v)
        {
            string? slug = InferLoaderSlug(v);
            return slug switch
            {
                "fabric" => "Fabric",
                "neoforge" => "NeoForge",
                "forge" => "Forge",
                "quilt" => "Quilt",
                _ => "Vanilla"
            };
        }

        private static string? InferLoaderSlug(GameInstance v)
        {
            string id = v.Id.ToLowerInvariant();
            if (id.Contains("neoforge")) return "neoforge";
            if (id.Contains("fabric")) return "fabric";
            if (id.Contains("quilt")) return "quilt";
            if (id.Contains("forge")) return "forge";
            if (v.Libraries.Any(l => l.Name.Contains("fabricmc", StringComparison.OrdinalIgnoreCase))) return "fabric";
            if (v.Libraries.Any(l => l.Name.Contains("neoforged", StringComparison.OrdinalIgnoreCase))) return "neoforge";
            if (v.Libraries.Any(l => l.Name.Contains("minecraftforge", StringComparison.OrdinalIgnoreCase))) return "forge";
            return null;
        }

        private static string? InferMinecraftVersion(string versionId)
        {
            var m = System.Text.RegularExpressions.Regex.Match(versionId ?? string.Empty, @"\b(1\.\d+(?:\.\d+)?|\d{2}\.\d+(?:\.\d+)?)\b");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static Brush Themed(string key)
            => Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(Color.FromRgb(136, 140, 148));

        private static void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
            }
            catch { }
        }
    }
}
