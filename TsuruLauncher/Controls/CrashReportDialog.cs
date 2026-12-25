using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TsuruLauncher.Services;
using TsuruLauncher.ViewModels;

namespace TsuruLauncher.Controls
{
    /// <summary>
    /// iOS 26 液态玻璃风格崩溃诊断弹窗：展示原因、解决建议、疑似冲突 Mod（支持一键禁用）、
    /// 日志摘录，以及「一键上传至 mclo.gs」与「打开日志目录」操作。
    /// </summary>
    public static class CrashReportDialog
    {
        private static Brush ResBrush(string key, Color fallback)
            => Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

        public static void Show(CrashAnalyzerService.CrashResult report, string gameDir, int exitCode)
        {
            var win = new Window
            {
                Title = "游戏崩溃诊断",
                Width = 600,
                MaxHeight = 640,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Application.Current?.MainWindow,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false
            };

            var rootCard = new Border
            {
                CornerRadius = new CornerRadius(22),
                Background = ResBrush("SurfaceFloatingBrush", Color.FromRgb(28, 30, 36)),
                BorderBrush = ResBrush("LiquidPillBorderBrush", Color.FromArgb(90, 255, 255, 255)),
                BorderThickness = new Thickness(1.1),
                Padding = new Thickness(24),
                Margin = new Thickness(12)
            };

            var mainStack = new StackPanel();

            // ── Header ──
            var header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(38, 244, 63, 94)),
                Margin = new Thickness(0, 0, 14, 0),
                Child = new TextBlock
                {
                    Text = "⚠️",
                    FontSize = 20,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            header.Children.Add(badge);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = $"游戏异常退出（退出码 {exitCode}）",
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = ResBrush("TextPrimaryBrush", Colors.White)
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = report.Cause,
                FontSize = 12.5,
                Margin = new Thickness(0, 3, 0, 0),
                Foreground = ResBrush("DangerBrush", Color.FromRgb(248, 113, 113)),
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(titleStack, 1);
            header.Children.Add(titleStack);

            var closeBtn = new Button
            {
                Content = "✕",
                Width = 30,
                Height = 30,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = ResBrush("TextTertiaryBrush", Colors.Gray),
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Top
            };
            closeBtn.Click += (_, __) => win.Close();
            Grid.SetColumn(closeBtn, 2);
            header.Children.Add(closeBtn);
            mainStack.Children.Add(header);

            // ── 建议方案卡 ──
            var solCard = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = ResBrush("GlassLightBrush", Color.FromArgb(30, 255, 255, 255)),
                BorderBrush = ResBrush("GlassBorderBrush", Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var solStack = new StackPanel();
            solStack.Children.Add(new TextBlock
            {
                Text = "诊断建议",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ResBrush("AccentBrush", Color.FromRgb(52, 211, 153))
            });
            solStack.Children.Add(new TextBlock
            {
                Text = report.Solution,
                FontSize = 12.5,
                Margin = new Thickness(0, 5, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Foreground = ResBrush("TextPrimaryBrush", Colors.White)
            });
            solCard.Child = solStack;
            mainStack.Children.Add(solCard);

            // ── 疑似冲突 Mod 卡片（若命中则支持一键禁用）──
            if (!string.IsNullOrEmpty(report.SuspectedModPath) && File.Exists(report.SuspectedModPath))
            {
                var modCard = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Color.FromArgb(26, 245, 158, 11)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(95, 245, 158, 11)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 10, 14, 10),
                    Margin = new Thickness(0, 0, 0, 12)
                };
                var modGrid = new Grid();
                modGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                modGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var modInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                modInfo.Children.Add(new TextBlock
                {
                    Text = "疑似关联模组",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ResBrush("WarningBrush", Color.FromRgb(251, 191, 36))
                });
                modInfo.Children.Add(new TextBlock
                {
                    Text = report.SuspectedModName ?? Path.GetFileName(report.SuspectedModPath),
                    FontSize = 12.5,
                    FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                    Foreground = ResBrush("TextPrimaryBrush", Colors.White),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                modGrid.Children.Add(modInfo);

                var disableBtn = BuildButton("一键禁用此 Mod", primary: false);
                disableBtn.Click += (_, __) =>
                {
                    try
                    {
                        string src = report.SuspectedModPath!;
                        if (File.Exists(src) && !src.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        {
                            File.Move(src, src + ".disabled");
                            disableBtn.Content = "已禁用 ✓";
                            disableBtn.IsEnabled = false;
                        }
                    }
                    catch (Exception ex)
                    {
                        iOS26Dialog.Show($"禁用失败：{ex.Message}", "错误", DialogIcon.Error);
                    }
                };
                Grid.SetColumn(disableBtn, 1);
                modGrid.Children.Add(disableBtn);
                modCard.Child = modGrid;
                mainStack.Children.Add(modCard);
            }

            // ── 堆栈摘录 ──
            if (!string.IsNullOrWhiteSpace(report.StackTrace))
            {
                var logBox = new TextBox
                {
                    Text = report.StackTrace,
                    IsReadOnly = true,
                    MaxHeight = 170,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    TextWrapping = TextWrapping.NoWrap,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Background = ResBrush("Surface2Brush", Color.FromRgb(18, 20, 25)),
                    Foreground = ResBrush("TextSecondaryBrush", Colors.LightGray),
                    BorderBrush = ResBrush("GlassBorderBrush", Color.FromArgb(40, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 14)
                };
                mainStack.Children.Add(logBox);
            }

            // ── 底部操作按钮 ──
            var statusLabel = new TextBlock
            {
                FontSize = 11.5,
                Foreground = ResBrush("AccentBrush", Color.FromRgb(52, 211, 153)),
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            mainStack.Children.Add(statusLabel);

            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var openDirBtn = BuildButton("📂 打开日志目录", primary: false);
            openDirBtn.Margin = new Thickness(0, 0, 8, 0);
            openDirBtn.Click += (_, __) =>
            {
                try
                {
                    string target = !string.IsNullOrEmpty(report.LogFilePath) && File.Exists(report.LogFilePath)
                        ? Path.GetDirectoryName(report.LogFilePath) ?? gameDir
                        : Path.Combine(gameDir, "logs");
                    if (!Directory.Exists(target)) target = gameDir;
                    Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
                }
                catch { }
            };
            footer.Children.Add(openDirBtn);

            var uploadBtn = BuildButton("☁️ 上传日志至 mclo.gs", primary: true);
            uploadBtn.Margin = new Thickness(0, 0, 8, 0);
            uploadBtn.Click += async (_, __) =>
            {
                string logFile = !string.IsNullOrEmpty(report.LogFilePath) && File.Exists(report.LogFilePath)
                    ? report.LogFilePath!
                    : Path.Combine(gameDir, "logs", "latest.log");
                if (!File.Exists(logFile))
                {
                    statusLabel.Text = "未找到可上传的日志文件";
                    statusLabel.Visibility = Visibility.Visible;
                    return;
                }

                uploadBtn.IsEnabled = false;
                uploadBtn.Content = "上传中…";
                var (ok, urlOrErr) = await MainViewModel.UploadLogToMcloGsAsync(logFile);
                if (ok)
                {
                    try { Clipboard.SetText(urlOrErr); } catch { }
                    statusLabel.Text = $"已上传并复制链接：{urlOrErr}";
                    statusLabel.Visibility = Visibility.Visible;
                    uploadBtn.Content = "打开日志链接";
                    uploadBtn.IsEnabled = true;
                    uploadBtn.Click += (_, ___) =>
                    {
                        try { Process.Start(new ProcessStartInfo(urlOrErr) { UseShellExecute = true }); } catch { }
                    };
                }
                else
                {
                    statusLabel.Text = $"上传失败：{urlOrErr}";
                    statusLabel.Visibility = Visibility.Visible;
                    uploadBtn.Content = "重试上传";
                    uploadBtn.IsEnabled = true;
                }
            };
            footer.Children.Add(uploadBtn);

            var okBtn = BuildButton("关闭", primary: false);
            okBtn.Click += (_, __) => win.Close();
            footer.Children.Add(okBtn);

            mainStack.Children.Add(footer);
            rootCard.Child = mainStack;
            win.Content = rootCard;

            // 允许拖动弹窗
            rootCard.MouseLeftButtonDown += (_, e) =>
            {
                if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                    try { win.DragMove(); } catch { }
            };

            win.ShowDialog();
        }

        private static Button BuildButton(string text, bool primary)
        {
            var btn = new Button
            {
                Content = text,
                Height = 34,
                Padding = new Thickness(14, 0, 14, 0),
                FontSize = 12,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            string styleKey = primary ? "iOS26.CapsuleButtonBrand" : "iOS26.SecondaryButton";
            if (Application.Current?.TryFindResource(styleKey) is Style st)
                btn.Style = st;

            return btn;
        }
    }
}
