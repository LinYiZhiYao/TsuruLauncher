using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TsuruLauncher.Models;
using TsuruLauncher.Services.Animation;

namespace TsuruLauncher.Controls
{
    /// <summary>
    /// iOS 26 液态玻璃风格的 Mod 安装版本选择器：选择目标实例或仅下载。
    /// </summary>
    public static class ModInstallPicker
    {
        public class Result
        {
            public GameInstance? Target { get; set; }
            public bool DownloadOnly { get; set; }
            public bool Cancelled { get; set; }
            /// <summary>是否同时下载依赖项。</summary>
            public bool DownloadDependencies { get; set; }
        }

        public static Result Show(Window? owner, IList<GameInstance> versions, GameInstance? defaultVersion, string modName)
        {
            var surfaceBg = Utilities.ThemeBrush.Floating;
            var rimBrush = Utilities.ThemeBrush.Get("LiquidPillBorderBrush", Utilities.ThemeBrush.Border);
            var sheenBrush = Utilities.ThemeBrush.Get("LiquidTopSheenBrush", Brushes.Transparent);
            var accentBg = Utilities.ThemeBrush.LiquidAccent;
            var accentFg = Utilities.ThemeBrush.AccentForeground;
            var dimText = Utilities.ThemeBrush.TextSecondary;
            var primaryText = Utilities.ThemeBrush.TextPrimary;
            var selectedBg = Utilities.ThemeBrush.AccentAlpha(42);

            var dlg = new Window
            {
                Title = "安装 Mod",
                Width = 470,
                SizeToContent = SizeToContent.Height,
                MaxHeight = 560,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true
            };
            TextElement.SetForeground(dlg, primaryText);

            var root = new Grid();
            var cardShell = new Border
            {
                Background = surfaceBg,
                BorderBrush = rimBrush,
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(22),
                ClipToBounds = true,
                Margin = new Thickness(12)
            };

            var cardGrid = new Grid();
            cardGrid.Children.Add(new Border
            {
                Height = 32,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                Background = sheenBrush
            });

            var panel = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };

            panel.Children.Add(new TextBlock
            {
                Text = "安装资源到实例",
                FontSize = 17.5,
                FontWeight = FontWeights.Bold,
                Foreground = primaryText
            });
            panel.Children.Add(new TextBlock
            {
                Text = $"选择要将 \"{modName}\" 安装到的游戏版本",
                FontSize = 12,
                Foreground = dimText,
                Margin = new Thickness(0, 4, 0, 14),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var listBox = new ListBox
            {
                Background = Utilities.ThemeBrush.Surface2,
                BorderBrush = Utilities.ThemeBrush.Border,
                BorderThickness = new Thickness(1),
                MaxHeight = 250,
                Padding = new Thickness(6)
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(listBox, ScrollBarVisibility.Disabled);

            foreach (var v in versions)
            {
                bool isIsolated = !string.Equals(v.GameDir, v.RootPath, StringComparison.OrdinalIgnoreCase);
                string modsPath = Path.Combine(v.GameDir, "mods");
                var item = new ListBoxItem
                {
                    Tag = v,
                    Margin = new Thickness(0, 2, 0, 2),
                    Padding = new Thickness(10, 7, 10, 7),
                    Cursor = Cursors.Hand,
                    Background = Brushes.Transparent,
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = v.Id, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = primaryText },
                            new TextBlock
                            {
                                Text = isIsolated ? $"独立目录 · {modsPath}" : "全局共享 · " + modsPath,
                                FontSize = 11,
                                Foreground = dimText,
                                Margin = new Thickness(0, 2, 0, 0),
                                TextTrimming = TextTrimming.CharacterEllipsis
                            }
                        }
                    }
                };
                if (defaultVersion != null && v.Id == defaultVersion.Id)
                {
                    item.IsSelected = true;
                    item.Background = selectedBg;
                }
                listBox.Items.Add(item);
            }

            listBox.SelectionChanged += (_, __) =>
            {
                foreach (var obj in listBox.Items)
                {
                    if (obj is ListBoxItem li)
                        li.Background = li.IsSelected ? selectedBg : Brushes.Transparent;
                }
            };
            panel.Children.Add(listBox);

            panel.Children.Add(new TextBlock
            {
                Text = "版本隔离开启时，模组仅影响当前实例；关闭时由所有版本共享。",
                FontSize = 11,
                Foreground = dimText,
                Margin = new Thickness(0, 10, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

            var depsCheck = new CheckBox
            {
                Content = "同时下载依赖项",
                IsChecked = true,
                FontSize = 12.5,
                Foreground = Utilities.ThemeBrush.TextSecondary,
                Margin = new Thickness(0, 12, 0, 0),
                Cursor = Cursors.Hand
            };
            panel.Children.Add(depsCheck);

            var btnPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            panel.Children.Add(btnPanel);

            Button MakeButton(string text, Brush bg, Brush fg, bool primary, Action onClick)
            {
                var b = new Button
                {
                    Content = text,
                    Height = 36,
                    Padding = new Thickness(18, 0, 18, 0),
                    Margin = new Thickness(8, 0, 0, 0),
                    Foreground = fg,
                    Background = bg,
                    BorderBrush = primary ? Brushes.Transparent : Utilities.ThemeBrush.Border,
                    BorderThickness = primary ? new Thickness(0) : new Thickness(1),
                    Cursor = Cursors.Hand,
                    FontSize = 13,
                    FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal
                };
                var template = new ControlTemplate(typeof(Button));
                var bd = new FrameworkElementFactory(typeof(Border));
                bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(18));
                bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                var cp = new FrameworkElementFactory(typeof(ContentPresenter));
                cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
                bd.AppendChild(cp);
                template.VisualTree = bd;
                b.Template = template;
                b.Click += (_, __) => onClick();
                return b;
            }

            Result? result = null;

            btnPanel.Children.Add(MakeButton("取消", Utilities.ThemeBrush.Surface3, primaryText, false, () =>
            {
                result = new Result { Cancelled = true };
                dlg.DialogResult = false;
            }));
            btnPanel.Children.Add(MakeButton("仅下载", Utilities.ThemeBrush.Surface3, primaryText, false, () =>
            {
                result = new Result { DownloadOnly = true, DownloadDependencies = depsCheck.IsChecked == true };
                dlg.DialogResult = true;
            }));
            btnPanel.Children.Add(MakeButton("安装到所选版本", accentBg, accentFg, true, () =>
            {
                var selected = listBox.SelectedItem is ListBoxItem li ? li.Tag as GameInstance : null;
                if (selected == null)
                {
                    iOS26Dialog.Show("请先选择一个游戏版本", "提示", DialogIcon.Warning, DialogButtons.OK);
                    return;
                }
                result = new Result { Target = selected, DownloadDependencies = depsCheck.IsChecked == true };
                dlg.DialogResult = true;
            }));

            dlg.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    result = new Result { Cancelled = true };
                    dlg.DialogResult = false;
                }
            };
            dlg.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Left && (e.Source is Window || e.Source is Grid || e.Source is Border))
                {
                    try { dlg.DragMove(); } catch { }
                }
            };

            cardGrid.Children.Add(panel);
            cardShell.Child = cardGrid;
            root.Children.Add(cardShell);
            dlg.Content = root;

            var scale = new ScaleTransform(0.93, 0.93);
            var translate = new TranslateTransform(0, 12);
            var tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(translate);
            cardShell.RenderTransform = tg;
            cardShell.RenderTransformOrigin = new Point(0.5, 0.5);
            cardShell.Opacity = 0;

            dlg.Loaded += (_, __) =>
            {
                var dur = TimeSpan.FromMilliseconds(280);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.93, 1.0, dur) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.93, 1.0, dur) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, dur) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
                cardShell.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = AxolotlMotion.EaseOut });
            };

            dlg.ShowDialog();
            return result ?? new Result { Cancelled = true };
        }
    }
}
