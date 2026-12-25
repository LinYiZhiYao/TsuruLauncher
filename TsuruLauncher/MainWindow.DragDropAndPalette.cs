using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using TsuruLauncher.Controls;
using TsuruLauncher.Services;
using TsuruLauncher.Services.Animation;
using TsuruLauncher.Services.Ecosystem;
using TsuruLauncher.ViewModels;

namespace TsuruLauncher
{
    public partial class MainWindow
    {
        private bool _dropOverlayVisible;

        /// <summary>等待开屏预加载完全收口后再执行外部 CLI 参数（--page / --launch / --palette / 双击 .mrpack）。</summary>
        public async Task WaitForSplashDismissedAsync()
        {
            int waited = 0;
            while (!_splashDismissed && waited < 12000)
            {
                var tcs = _splashDoneTcs;
                if (tcs != null)
                {
                    await Task.WhenAny(tcs.Task, Task.Delay(10000));
                    break;
                }
                await Task.Delay(50);
                waited += 50;
            }
        }

        // ═════════════════════════ Ctrl+K Spotlight 命令面板 ═════════════════════════

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                ToggleCommandPalette();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && CommandPalette != null && CommandPalette.IsOpen)
            {
                CommandPalette.Close();
                e.Handled = true;
            }
        }

        private void CommandPaletteButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleCommandPalette();
        }

        public void ToggleCommandPalette()
        {
            if (CommandPalette == null) return;
            if (CommandPalette.IsOpen)
            {
                CommandPalette.Close();
                return;
            }
            CommandPalette.Open(BuildPaletteCommands());
        }

        private List<PaletteCommandItem> BuildPaletteCommands()
        {
            var items = new List<PaletteCommandItem>();
            var vm = DataContext as MainViewModel;

            // 1. 本地游戏实例（回车直启）
            if (vm != null)
            {
                foreach (var inst in vm.GameVersions)
                {
                    var captured = inst;
                    items.Add(new PaletteCommandItem
                    {
                        Icon = "🚀",
                        Title = $"启动 {captured.Id}",
                        Subtitle = $"路径：{captured.GameDir}",
                        Category = "实例",
                        Keywords = $"launch play start run 启动 实例 {captured.Id}",
                        Execute = () =>
                        {
                            vm.SelectedVersion = captured;
                            if (vm.LaunchGameCommand.CanExecute(null))
                                vm.LaunchGameCommand.Execute(null);
                        }
                    });
                }
            }

            // 2. 页面导航
            items.Add(new PaletteCommandItem
            {
                Icon = "🏠", Title = "前往首页", Subtitle = "仪表盘、最近实例与快速启动", Category = "导航",
                Keywords = "home 首页 主页", Execute = () => NavigateTo("home")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "🧩", Title = "前往资源站", Subtitle = "搜索并安装 Modrinth / CurseForge 模组、光影、整合包", Category = "导航",
                Keywords = "resources mod shader modpack 资源 模组 光影 整合包", Execute = () => NavigateTo("resources")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "⬇️", Title = "前往实例库 / 下载", Subtitle = "管理本地实例、创建新版本、克隆与快捷方式", Category = "导航",
                Keywords = "download instances 下载 实例", Execute = () => NavigateTo("download")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "👕", Title = "前往皮肤工坊", Subtitle = "3D WebGL 皮肤预览、披风与皮肤库管理", Category = "导航",
                Keywords = "skin 皮肤 3d", Execute = () => NavigateTo("skin")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "🧪", Title = "前往实验室", Subtitle = "崩溃诊断、局域网扫描、性能监测与工具箱", Category = "导航",
                Keywords = "lab 实验室 工具", Execute = () => NavigateTo("lab")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "⚙️", Title = "前往设置", Subtitle = "外观玻璃通透度、Java、ZGC、镜像与账号管理", Category = "导航",
                Keywords = "settings config 设置 配置", Execute = () => NavigateTo("settings")
            });

            // 3. 外观与液态玻璃快捷开关
            items.Add(new PaletteCommandItem
            {
                Icon = "☀️", Title = "切换为浅色液态玻璃主题", Subtitle = "柔和通透浅色模式（Light）", Category = "外观",
                Keywords = "theme light 浅色 白天", Execute = () => SwitchThemeQuick("light")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "🌙", Title = "切换为深色液态玻璃主题", Subtitle = "沉浸深邃暗色模式（Dark）", Category = "外观",
                Keywords = "theme dark 深色 夜间", Execute = () => SwitchThemeQuick("dark")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "🖤", Title = "切换为纯黑 OLED 主题", Subtitle = "极低亮度纯黑省电模式（OLED）", Category = "外观",
                Keywords = "theme oled 纯黑", Execute = () => SwitchThemeQuick("oled")
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "✨", Title = "切换液态镜面追光开关", Subtitle = "即时开启或关闭光标镜面高光追踪", Category = "外观",
                Keywords = "specular glass 镜面 追光 玻璃",
                Execute = () =>
                {
                    var cfg = ConfigService.Instance.Settings;
                    cfg.EnableSpecularHighlight = !cfg.EnableSpecularHighlight;
                    LiquidGlassAssist.SetGlobalSpecularEnabled(cfg.EnableSpecularHighlight);
                    ConfigService.Instance.SaveConfigDebounced();
                    vm?.NotificationService.ShowInfo("液态镜面追光", cfg.EnableSpecularHighlight ? "已开启镜面追光" : "已关闭镜面追光");
                }
            });

            if (vm != null)
            {
                items.Add(new PaletteCommandItem
                {
                    Icon = "🪟", Title = vm.IsMinimalHome ? "切换为信息主页（小组件网格）" : "切换为极简主页",
                    Subtitle = "在极简启动视图与多卡片仪表盘之间切换", Category = "外观",
                    Keywords = "home mode widget grid 首页 小组件 极简",
                    Execute = () => { vm.ToggleHomeModeCommand.Execute(null); NavigateTo("home"); }
                });
            }

            // 4. 实用工具
            items.Add(new PaletteCommandItem
            {
                Icon = "🌐", Title = ConfigService.Instance.Settings.PreferModrinthMirror ? "切换资源源：Modrinth 官方" : "切换资源源：国内 MCIM 镜像加速",
                Subtitle = "清除缓存并立即生效", Category = "工具",
                Keywords = "mirror mcim modrinth 镜像 加速",
                Execute = () =>
                {
                    var cfg = ConfigService.Instance.Settings;
                    cfg.PreferModrinthMirror = !cfg.PreferModrinthMirror;
                    ConfigService.Instance.SaveConfigDebounced();
                    ModrinthService.ClearCache();
                    vm?.NotificationService.ShowSuccess("资源源已切换", cfg.PreferModrinthMirror ? "已优先使用国内 MCIM 镜像" : "已切回 Modrinth 官方源");
                }
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "☁️", Title = "一键上传最新日志至 mclo.gs", Subtitle = "自动脱敏令牌并复制分享链接", Category = "工具",
                Keywords = "log upload mclogs 日志 上传 崩溃",
                Execute = () => { if (vm?.UploadLogCommand.CanExecute(null) == true) vm.UploadLogCommand.Execute(null); }
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "🔄", Title = "检查启动器更新（GitHub Releases）", Subtitle = "查询最新版本与更新日志", Category = "工具",
                Keywords = "update release 更新 版本",
                Execute = () => { if (vm?.CheckUpdateCommand.CanExecute(null) == true) vm.CheckUpdateCommand.Execute(null); }
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "🧹", Title = "清理本地磁盘缓存", Subtitle = $"当前占用约 {DiskCacheService.FormatBytes(DiskCacheService.GetTotalCacheBytes())}", Category = "工具",
                Keywords = "cache clear clean 缓存 清理",
                Execute = () =>
                {
                    DiskCacheService.ClearAll();
                    vm?.NotificationService.ShowSuccess("缓存已清理", "已清空磁盘清单、图标与壁纸柔焦缓存。");
                }
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "📂", Title = "打开 .minecraft 游戏目录", Subtitle = ConfigService.Instance.Settings.GamePath, Category = "工具",
                Keywords = "folder directory minecraft 目录 文件夹",
                Execute = () =>
                {
                    try
                    {
                        string dir = ConfigService.Instance.Settings.GamePath;
                        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                            dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
                        if (Directory.Exists(dir))
                            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
                    }
                    catch { }
                }
            });
            items.Add(new PaletteCommandItem
            {
                Icon = "📜", Title = "打开实时启动日志窗口", Subtitle = "查看游戏输出、参数与退出码", Category = "工具",
                Keywords = "console log window 日志 窗口",
                Execute = () => Views.LaunchLogWindow.ShowWindow(vm?.SelectedVersion?.Id ?? "Tsuru Launcher")
            });

            return items;
        }

        private void SwitchThemeQuick(string mode)
        {
            var cfg = ConfigService.Instance.Settings;
            cfg.ThemeMode = mode;
            ThemeService.Apply(mode, cfg.AccentColor, cfg.GlassTransparency);
            ConfigService.Instance.SaveConfigDebounced();
            (DataContext as MainViewModel)?.NotificationService.ShowInfo("主题已切换", $"当前外观模式：{mode.ToUpperInvariant()}");
        }

        // ═════════════════════════ 全局拖拽即安装（.mrpack / .jar / .png） ═════════════════════════

        private static bool HasSupportedDropFiles(DragEventArgs e, out string[] matched)
        {
            matched = Array.Empty<string>();
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return false;

            matched = files.Where(f =>
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                return File.Exists(f) && (ext == ".mrpack" || ext == ".jar" || ext == ".png");
            }).ToArray();
            return matched.Length > 0;
        }

        private void MainWindow_DragEnter(object sender, DragEventArgs e)
        {
            if (HasSupportedDropFiles(e, out var files))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                UpdateDropOverlayHint(files);
                SetDropOverlayVisible(true);
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void MainWindow_DragOver(object sender, DragEventArgs e)
        {
            if (HasSupportedDropFiles(e, out _))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void MainWindow_DragLeave(object sender, DragEventArgs e)
        {
            // 仅当指针离开窗口边界时关闭覆层
            var pos = e.GetPosition(this);
            if (pos.X <= 4 || pos.Y <= 4 || pos.X >= ActualWidth - 4 || pos.Y >= ActualHeight - 4)
                SetDropOverlayVisible(false);
        }

        private async void MainWindow_Drop(object sender, DragEventArgs e)
        {
            SetDropOverlayVisible(false);
            if (HasSupportedDropFiles(e, out var files))
            {
                e.Handled = true;
                await HandleDroppedFilesAsync(files);
            }
        }

        private void UpdateDropOverlayHint(string[] files)
        {
            if (DropOverlayTitle == null || DropOverlayDetail == null) return;
            int mrpacks = files.Count(f => f.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase));
            int jars = files.Count(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase));
            int pngs = files.Count(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase));

            if (mrpacks > 0)
            {
                DropOverlayTitle.Text = "松手即可导入 Modrinth 整合包";
                DropOverlayDetail.Text = Path.GetFileName(files.First(f => f.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase)));
            }
            else if (jars > 0)
            {
                string targetName = (DataContext as MainViewModel)?.SelectedVersion?.Id ?? "当前实例";
                DropOverlayTitle.Text = $"松手即可安装 {jars} 个模组 (.jar)";
                DropOverlayDetail.Text = $"目标实例：{targetName} → mods\\";
            }
            else if (pngs > 0)
            {
                DropOverlayTitle.Text = "松手即可导入 Minecraft 皮肤 (.png)";
                DropOverlayDetail.Text = Path.GetFileName(files.First(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)));
            }
        }

        private void SetDropOverlayVisible(bool show)
        {
            if (GlobalDropOverlay == null || _dropOverlayVisible == show) return;
            _dropOverlayVisible = show;

            if (show)
            {
                GlobalDropOverlay.Visibility = Visibility.Visible;
                GlobalDropOverlay.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(GlobalDropOverlay.Opacity, 1.0, AxolotlMotion.Ms(150)) { EasingFunction = AxolotlMotion.EaseOut });
                DropCardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.94, 1.0, AxolotlMotion.Ms(220)) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
                DropCardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.94, 1.0, AxolotlMotion.Ms(220)) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
            }
            else
            {
                var fade = new DoubleAnimation(GlobalDropOverlay.Opacity, 0.0, AxolotlMotion.Ms(140))
                {
                    EasingFunction = AxolotlMotion.EaseOut
                };
                fade.Completed += (_, __) =>
                {
                    if (!_dropOverlayVisible)
                    {
                        GlobalDropOverlay.BeginAnimation(OpacityProperty, null);
                        GlobalDropOverlay.Opacity = 0;
                        GlobalDropOverlay.Visibility = Visibility.Collapsed;
                    }
                };
                GlobalDropOverlay.BeginAnimation(OpacityProperty, fade);
            }
        }

        /// <summary>统一处理拖入或双击打开的 .mrpack / .jar / .png 文件。</summary>
        public async Task HandleDroppedFilesAsync(string[] files)
        {
            var vm = DataContext as MainViewModel;
            if (vm == null || files == null || files.Length == 0) return;

            var mrpacks = files.Where(f => f.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase)).ToList();
            var jars = files.Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)).ToList();
            var pngs = files.Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToList();

            // 1) 导入 .mrpack 整合包
            foreach (var packPath in mrpacks)
            {
                string packName = Path.GetFileNameWithoutExtension(packPath);
                string root = ConfigService.Instance.Settings.GamePath;
                if (string.IsNullOrWhiteSpace(root))
                    root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");

                bool? ok = iOS26Dialog.Show(
                    $"检测到整合包「{Path.GetFileName(packPath)}」，是否立即导入为新实例？",
                    "拖拽导入整合包", DialogIcon.Info, DialogButtons.YesNo);
                if (ok != true) continue;

                try
                {
                    vm.NotificationService.ShowInfo("正在导入整合包", $"正在解析并下载 {packName}…");
                    var modpackService = new ModpackService();
                    var pctProgress = new Progress<double>(p =>
                    {
                        Dispatcher.BeginInvoke(() => vm.StatusMessage = $"导入 {packName} ({p * 100:0}%)");
                    });
                    var statusProgress = new Progress<string>(s =>
                    {
                        Dispatcher.BeginInvoke(() => vm.StatusMessage = s);
                    });
                    await modpackService.ImportMrPackAsync(packPath, root, pctProgress, statusProgress);
                    vm.StatusMessage = "Ready";
                    await vm.LoadVersionsAsync();
                    vm.NotificationService.ShowSuccess("整合包导入完成", $"实例「{packName}」已准备就绪！");
                }
                catch (Exception ex)
                {
                    vm.StatusMessage = "Ready";
                    iOS26Dialog.Show($"导入整合包失败：{ex.Message}", "错误", DialogIcon.Error);
                }
            }

            // 2) 安装 .jar 模组到当前选中的实例
            if (jars.Count > 0)
            {
                if (vm.SelectedVersion == null)
                {
                    vm.NotificationService.ShowWarning("无法安装模组", "请先在首页或实例库选择一个游戏实例。");
                }
                else
                {
                    string modsDir = Path.Combine(vm.SelectedVersion.GameDir, "mods");
                    Directory.CreateDirectory(modsDir);
                    int copied = 0;
                    foreach (var jar in jars)
                    {
                        try
                        {
                            string dest = Path.Combine(modsDir, Path.GetFileName(jar));
                            File.Copy(jar, dest, overwrite: true);
                            copied++;
                        }
                        catch { }
                    }
                    vm.RefreshStats();
                    vm.NotificationService.ShowSuccess("模组已安装", $"已将 {copied} 个 .jar 装入「{vm.SelectedVersion.Id}」的 mods 文件夹！");
                }
            }

            // 3) 导入 64×64 / 64×32 / 128×128 皮肤 .png
            if (pngs.Count > 0)
            {
                int importedSkins = 0;
                string skinsDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TsuruLauncher", "skins");
                Directory.CreateDirectory(skinsDir);

                foreach (var png in pngs)
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.UriSource = new Uri(png, UriKind.Absolute);
                        bmp.EndInit();
                        bool validSkin = (bmp.PixelWidth == 64 && (bmp.PixelHeight == 64 || bmp.PixelHeight == 32)) ||
                                         (bmp.PixelWidth == 128 && bmp.PixelHeight == 128);
                        if (!validSkin)
                        {
                            vm.NotificationService.ShowWarning("非皮肤尺寸图片",
                                $"{Path.GetFileName(png)} 尺寸为 {bmp.PixelWidth}×{bmp.PixelHeight}，需为 64×64 / 64×32 / 128×128 皮肤贴图。");
                            continue;
                        }
                        string dest = Path.Combine(skinsDir, Path.GetFileName(png));
                        File.Copy(png, dest, overwrite: true);
                        importedSkins++;
                    }
                    catch { }
                }

                if (importedSkins > 0)
                {
                    vm.NotificationService.ShowSuccess("皮肤已导入", $"已导入 {importedSkins} 张皮肤到本地皮肤库，正在跳转到皮肤页…");
                    NavigateTo("skin");
                }
            }
        }
    }
}
