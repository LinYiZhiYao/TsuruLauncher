using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TsuruLauncher.Models;
using TsuruLauncher.Services;
using TsuruLauncher.Services.Animation;
using TsuruLauncher.ViewModels;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace TsuruLauncher.Views
{
    public partial class VersionSelectorPage : Page
    {
        private readonly VersionDetectionService _detectionService = new();
        private readonly Action<GameVersion> _onVersionSelected;
        private List<GameVersion> _allVersions = new();
        private string _currentFolderPath = string.Empty;
        private string _activeFilter = "all";
        private bool _folderHookAttached;

        public VersionSelectorPage(Action<GameVersion> onVersionSelected)
        {
            InitializeComponent();
            _onVersionSelected = onVersionSelected;
            LoadDirectories();
        }

        private void LoadDirectories()
        {
            if (!_folderHookAttached)
            {
                Unloaded += OnVersionSelectorUnloaded;
                _folderHookAttached = true;
            }
            Controls.VersionFolderPanel.FolderSelected -= OnFolderSelected;
            Controls.VersionFolderPanel.FolderSelected += OnFolderSelected;
        }

        private void OnVersionSelectorUnloaded(object sender, RoutedEventArgs e)
        {
            try { Controls.VersionFolderPanel.FolderSelected -= OnFolderSelected; } catch { }
        }

        private void OnFolderSelected(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            _currentFolderPath = path;
            LoadVersionsForDirectory(path);
        }

        private void LoadVersionsForDirectory(string gamePath)
        {
            _allVersions = _detectionService.DetectVersions(gamePath);
            int modCount = _allVersions.Count(v => v.Category == VersionCategory.Moddable);
            int vanillaCount = _allVersions.Count(v => v.Category == VersionCategory.Vanilla);
            VersionSummaryText.Text = $"共检测到 {_allVersions.Count} 个版本（{modCount} 个可装 Mod · {vanillaCount} 个常规版本）";
            RenderVersions(animate: true);
        }

        private void FilterPill_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string tag)
            {
                _activeFilter = tag;
                RenderVersions(animate: true);
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            RenderVersions(animate: false);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_currentFolderPath))
                LoadVersionsForDirectory(_currentFolderPath);
        }

        private void CreateNewInstance_Click(object sender, RoutedEventArgs e)
        {
            if (Application.Current.MainWindow is MainWindow mw)
                mw.NavigateTo("download");
        }

        private void RenderVersions(bool animate)
        {
            VersionsPanel.Children.Clear();
            string query = (SearchBox?.Text ?? string.Empty).Trim();

            var filtered = _allVersions.Where(v =>
            {
                if (_activeFilter == "moddable" && v.Category != VersionCategory.Moddable) return false;
                if (_activeFilter == "vanilla" && v.Category != VersionCategory.Vanilla) return false;
                if (!string.IsNullOrEmpty(query))
                {
                    bool hit = v.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                               (v.MinecraftVersion?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                               (v.Loader?.ToString().Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
                    if (!hit) return false;
                }
                return true;
            }).ToList();

            string? activeSelectedId = (Application.Current?.MainWindow?.DataContext as MainViewModel)?.SelectedVersion?.Id;

            if (filtered.Count == 0)
            {
                VersionsPanel.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(18),
                    Padding = new Thickness(24, 42, 24, 42),
                    Background = Res("GlassLightBrush"),
                    BorderBrush = Res("GlassBorderBrush"),
                    BorderThickness = new Thickness(1),
                    Child = new StackPanel
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Children =
                        {
                            new SymbolIcon { Symbol = SymbolRegular.Cube24, FontSize = 36, Foreground = Res("TextTertiaryBrush"), HorizontalAlignment = HorizontalAlignment.Center },
                            new TextBlock
                            {
                                Text = string.IsNullOrEmpty(query) ? "当前目录还没有安装任何 Minecraft 版本" : $"未找到包含「{query}」的版本",
                                FontSize = 14,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = Res("TextPrimaryBrush"),
                                Margin = new Thickness(0, 12, 0, 0),
                                HorizontalAlignment = HorizontalAlignment.Center
                            },
                            new TextBlock
                            {
                                Text = "点击右上角「新建实例」即可一键下载安装",
                                FontSize = 12,
                                Foreground = Res("TextTertiaryBrush"),
                                Margin = new Thickness(0, 5, 0, 0),
                                HorizontalAlignment = HorizontalAlignment.Center
                            }
                        }
                    }
                });
                return;
            }

            var moddable = filtered.Where(v => v.Category == VersionCategory.Moddable).ToList();
            var vanilla = filtered.Where(v => v.Category == VersionCategory.Vanilla).ToList();
            var broken = filtered.Where(v => v.Category == VersionCategory.Broken).ToList();

            int cardIndex = 0;
            if (moddable.Count > 0) AddGroup("可装 Mod", moddable, activeSelectedId, ref cardIndex, animate);
            if (vanilla.Count > 0) AddGroup("常规版本", vanilla, activeSelectedId, ref cardIndex, animate);
            if (broken.Count > 0) AddGroup("配置不完整", broken, activeSelectedId, ref cardIndex, animate);
        }

        private void AddGroup(string title, List<GameVersion> list, string? activeSelectedId, ref int cardIndex, bool animate)
        {
            // 极简美西螈分组标题：纯文字 + 小数字胶囊，告别旧版丑陋灰条
            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(4, cardIndex == 0 ? 2 : 14, 0, 10)
            };
            header.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Res("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });
            header.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 1.5, 7, 1.5),
                Margin = new Thickness(8, 0, 0, 0),
                Background = Res("Surface4Brush"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = list.Count.ToString(),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Res("TextTertiaryBrush")
                }
            });
            VersionsPanel.Children.Add(header);

            foreach (var v in list)
            {
                bool isCurrent = !string.IsNullOrEmpty(activeSelectedId) &&
                                 string.Equals(v.Id, activeSelectedId, StringComparison.OrdinalIgnoreCase);
                var card = CreateVersionCard(v, isCurrent);
                VersionsPanel.Children.Add(card);

                if (animate && cardIndex < 8 && PageTransition.AnimationsEnabled)
                {
                    PageTransition.PlayContentFadeIn(card, staggerChildren: false, offsetY: 10, fromScale: 0.99);
                }
                cardIndex++;
            }
        }

        private Border CreateVersionCard(GameVersion version, bool isCurrent)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(15, 13, 14, 13),
                Margin = new Thickness(0, 0, 0, 9),
                Background = isCurrent ? Res("AccentGlassLightBrush") : Res("GlassLightBrush"),
                BorderBrush = isCurrent ? Res("AccentBorderBrush") : Res("GlassBorderBrush"),
                BorderThickness = new Thickness(isCurrent ? 1.3 : 1.0),
                Cursor = Cursors.Hand,
                Tag = version
            };

            // iOS 26 镜面追光 + 弹性按压 + 平滑悬停染色
            LiquidGlassAssist.SetEnableSpecular(card, true);
            LiquidGlassAssist.SetSpecularIntensity(card, 0.60);
            LiquidGlassAssist.SetSpecularRadius(card, 170);
            MotionAssist.SetPressScale(card, 0.988);
            MotionAssist.SetPressScaleMs(card, 120);
            MotionAssist.SetHoverTintBrush(card, Res("GlassHoverBrush"));
            MotionAssist.SetHoverTintBorderBrush(card, Res("GlassBorderHoverBrush"));

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 1. 干净的 Fluent 图标容器（告别生硬黑白 emoji）
            SymbolRegular sym = version.Category switch
            {
                VersionCategory.Moddable => SymbolRegular.Apps24,
                VersionCategory.Broken => SymbolRegular.Warning24,
                _ => SymbolRegular.Cube24
            };
            var iconTile = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(12),
                Background = version.Category == VersionCategory.Broken
                    ? new SolidColorBrush(Color.FromArgb(30, 245, 158, 11))
                    : Res("AccentGlassMediumBrush"),
                BorderBrush = Res("GlassBorderBrush"),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new SymbolIcon
                {
                    Symbol = sym,
                    FontSize = 20,
                    Foreground = version.Category == VersionCategory.Broken ? Res("WarningBrush") : Res("AccentBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            grid.Children.Add(iconTile);

            // 2. 名称 + 标签胶囊行
            var info = new StackPanel { Margin = new Thickness(14, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock
            {
                Text = version.DisplayName,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Res("TextPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (isCurrent)
            {
                titleRow.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(8, 0, 0, 0),
                    Background = Res("AccentGlassMediumBrush"),
                    BorderBrush = Res("AccentBorderBrush"),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "当前",
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Res("AccentBrush")
                    }
                });
            }
            info.Children.Add(titleRow);

            var tags = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            tags.Children.Add(MakeTagPill(version.Type == VersionType.Release ? "正式版" : "快照版"));
            if (!string.IsNullOrEmpty(version.MinecraftVersion))
                tags.Children.Add(MakeTagPill(version.MinecraftVersion, mono: true));
            if (version.Loader != null)
                tags.Children.Add(MakeTagPill($"{version.Loader} {version.LoaderVersion}".Trim(), accent: true));
            info.Children.Add(tags);

            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            // 3. 右侧操作：选择 / 当前 + 设置齿轮
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var selectBtn = new Button
            {
                Content = isCurrent ? "✓ 使用中" : "选择",
                Height = 32,
                Padding = new Thickness(15, 0, 15, 0),
                FontSize = 12,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                Style = Application.Current?.TryFindResource(isCurrent ? "iOS26.CapsuleButtonBrand" : "iOS26.SecondaryButton") as Style
            };
            selectBtn.Click += (_, e) =>
            {
                e.Handled = true;
                SelectAndClose(version);
            };
            actions.Children.Add(selectBtn);

            var settingsBtn = new Button
            {
                Width = 32,
                Height = 32,
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                ToolTip = "实例设置",
                Style = Application.Current?.TryFindResource("iOS26.SecondaryButton") as Style,
                Content = new SymbolIcon { Symbol = SymbolRegular.Settings24, FontSize = 14 }
            };
            settingsBtn.Click += (_, e) =>
            {
                e.Handled = true;
                OpenVersionSettings(version);
            };
            actions.Children.Add(settingsBtn);

            Grid.SetColumn(actions, 2);
            grid.Children.Add(actions);

            card.Child = grid;
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject dep && IsChildButton(dep)) return;
                SelectAndClose(version);
                e.Handled = true;
            };
            return card;
        }

        private static Border MakeTagPill(string text, bool mono = false, bool accent = false) => new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 6, 0),
            Background = accent ? Res("AccentGlassLightBrush") : Res("Surface4Brush"),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                FontFamily = mono ? new FontFamily("Consolas, Microsoft YaHei UI") : SystemFonts.MessageFontFamily,
                Foreground = accent ? Res("AccentBrush") : Res("TextSecondaryBrush")
            }
        };

        private static bool IsChildButton(DependencyObject d)
        {
            while (d != null)
            {
                if (d is System.Windows.Controls.Primitives.ButtonBase) return true;
                d = VisualTreeHelper.GetParent(d);
            }
            return false;
        }

        private void SelectAndClose(GameVersion version)
        {
            _onVersionSelected?.Invoke(version);
            if (NavigationService?.CanGoBack == true) NavigationService.GoBack();
        }

        private void OpenVersionSettings(GameVersion version)
        {
            // 优先从主库取完整的 GameInstance（保留 Libraries、GameDir、profile 等）
            var mainVm = Application.Current?.MainWindow?.DataContext as MainViewModel;
            var matched = mainVm?.GameVersions.FirstOrDefault(g => string.Equals(g.Id, version.Id, StringComparison.OrdinalIgnoreCase));
            var instance = matched ?? new GameInstance
            {
                Id = version.Id,
                RootPath = version.GamePath,
                GameDir = System.IO.Path.Combine(version.GamePath, "versions", version.Id),
                Type = version.Type.ToString().ToLowerInvariant()
            };
            NavigationService?.Navigate(new VersionSettingsPage(instance));
        }

        private static Brush Res(string key)
            => Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(Color.FromRgb(128, 128, 128));
    }
}
