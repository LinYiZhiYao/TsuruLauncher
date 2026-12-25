using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TsuruLauncher.Services.Animation;

namespace TsuruLauncher.Controls
{
    /// <summary>
    /// 全应用统一的 iOS 26 Liquid Glass 悬浮毛玻璃弹框。
    ///
    /// 改进点：
    ///   * 液态玻璃圆角面板（22px）+ 顶部镜面折射光带 + 45° 高光描边（无大半径 DropShadowEffect，不拖帧）；
    ///   * 真实渲染 DialogIcon 语义徽章（Info / Success / Warning / Error）；
    ///   * 修复旧版 CloseDialog 先写 DialogResult 导致关闭动画被瞬间截断 + 定时器对已关闭窗口调 Close() 的 Bug；
    ///   * 支持 Esc 取消、Enter 确认、物理弹簧入场（LiquidSpringBouncy）与优雅收拢退场。
    /// </summary>
    public static class iOS26Dialog
    {
        public static bool? Show(Window? owner, string message, string title = "提示",
                                 DialogIcon icon = DialogIcon.Info,
                                 DialogButtons buttons = DialogButtons.OK,
                                 string? rememberChoiceText = null,
                                 bool rememberDefaultChecked = false)
        {
            var dlg = BuildDialog(owner, message, title, icon, buttons, rememberChoiceText, rememberDefaultChecked, modeless: false);
            if (dlg == null) return null;
            var ok = dlg.ShowDialog() == true;
            return ok;
        }

        public static bool? Show(string message, string title = "提示",
                                 DialogIcon icon = DialogIcon.Info,
                                 DialogButtons buttons = DialogButtons.OK,
                                 string? rememberChoiceText = null,
                                 bool rememberDefaultChecked = false)
            => Show(Application.Current?.MainWindow, message, title, icon, buttons, rememberChoiceText, rememberDefaultChecked);

        /// <summary>自检用：非模态弹出，返回 dialog 供外部截图。生产不要用。</summary>
        public static Window? ShowCore(Window? owner, string message, string title = "提示",
                                       DialogIcon icon = DialogIcon.Info,
                                       DialogButtons buttons = DialogButtons.OK,
                                       string? rememberChoiceText = null,
                                       bool rememberDefaultChecked = false)
            => BuildDialog(owner, message, title, icon, buttons, rememberChoiceText, rememberDefaultChecked, modeless: true);

        private static Window? BuildDialog(Window? owner, string message, string title,
                                          DialogIcon icon, DialogButtons buttons,
                                          string? rememberChoiceText, bool rememberDefaultChecked,
                                          bool modeless)
        {
            var surfaceBg = Utilities.ThemeBrush.Get("SurfaceDropdownBrush", Utilities.ThemeBrush.Surface3);
            var rimBrush = Utilities.ThemeBrush.Get("LiquidPillBorderBrush", Utilities.ThemeBrush.Border);
            var topSheen = Utilities.ThemeBrush.Get("LiquidTopSheenBrush", Brushes.Transparent);
            var dividerBrush = Utilities.ThemeBrush.Get("GlassBorderSolidBrush", Utilities.ThemeBrush.Surface4);
            var accentBg = Utilities.ThemeBrush.LiquidAccent;
            var accentFg = Utilities.ThemeBrush.AccentForeground;
            var textPri = Utilities.ThemeBrush.TextPrimary;
            var textSec = Utilities.ThemeBrush.TextSecondary;
            var textDim = Utilities.ThemeBrush.TextTertiary;

            bool rememberChecked = rememberDefaultChecked;
            bool isClosing = false;

            var dlg = new Window
            {
                Title = title,
                Width = 472,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Owner = owner != null && owner.IsLoaded ? owner : null,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
            };
            TextElement.SetForeground(dlg, textPri);

            var rootGrid = new Grid { Margin = new Thickness(12) };
            dlg.Content = rootGrid;

            var cardTransform = new ScaleTransform(0.92, 0.92);
            var translateTransform = new TranslateTransform(0, 14);
            var transformGroup = new TransformGroup();
            transformGroup.Children.Add(cardTransform);
            transformGroup.Children.Add(translateTransform);

            // 双层轻描边替代昂贵的高斯 DropShadowEffect，保持 180Hz 顺滑与清晰边界
            var outerRim = new Border
            {
                CornerRadius = new CornerRadius(23),
                BorderBrush = Utilities.ThemeBrush.Get("GlassBorderSolidBrush", Brushes.Transparent),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                RenderTransform = transformGroup,
                RenderTransformOrigin = new Point(0.5, 0.5),
                Opacity = 0,
            };

            var mainBorder = new Border
            {
                Background = surfaceBg,
                BorderBrush = rimBrush,
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(22),
                ClipToBounds = true,
            };
            outerRim.Child = mainBorder;
            rootGrid.Children.Add(outerRim);

            var innerHost = new Grid();
            mainBorder.Child = innerHost;

            // 顶部液态玻璃镜面反光带
            innerHost.Children.Add(new Border
            {
                VerticalAlignment = VerticalAlignment.Top,
                Height = 36,
                CornerRadius = new CornerRadius(21, 21, 0, 0),
                Background = topSheen,
                Opacity = 0.72,
                IsHitTestVisible = false,
            });

            void RequestClose(bool? result)
            {
                if (isClosing) return;
                isClosing = true;
                CloseDialog(dlg, result, modeless, outerRim, cardTransform, translateTransform);
            }

            // 图标徽章 + 标题 + ✕
            var (glyph, badgeFg, badgeBg) = ResolveIconVisual(icon);
            var iconBadge = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(10),
                Background = badgeBg,
                Margin = new Thickness(0, 0, 11, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = glyph,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Foreground = badgeFg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }
            };

            var titleText = new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = textPri,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var headerLeft = new Grid { Margin = new Thickness(22, 20, 48, 12) };
            headerLeft.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerLeft.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(iconBadge, 0);
            Grid.SetColumn(titleText, 1);
            headerLeft.Children.Add(iconBadge);
            headerLeft.Children.Add(titleText);

            var closeBtn = new Button
            {
                Content = "✕",
                Width = 30,
                Height = 30,
                FontSize = 12.5,
                Foreground = textDim,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FocusVisualStyle = null,
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 12, 12, 0),
            };
            closeBtn.Template = BuildRoundIconButtonTemplate();
            closeBtn.Click += (_, __) => RequestClose(false);

            var titleRow = new Grid();
            titleRow.Children.Add(headerLeft);
            titleRow.Children.Add(closeBtn);

            var divider = new Border
            {
                Height = 1,
                Margin = new Thickness(22, 0, 22, 0),
                Background = dividerBrush,
                Opacity = 0.7,
            };

            var messageText = new TextBlock
            {
                Text = message,
                FontSize = 13.5,
                Foreground = textSec,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22,
                Margin = new Thickness(22, 14, 22, 16),
            };

            FrameworkElement? rememberRow = null;
            if (!string.IsNullOrEmpty(rememberChoiceText))
            {
                var cb = new CheckBox
                {
                    Content = rememberChoiceText,
                    IsChecked = rememberChecked,
                    Margin = new Thickness(22, 0, 22, 14),
                    FontSize = 12.5,
                    Foreground = textSec,
                    FocusVisualStyle = null,
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                cb.Checked += (_, __) => rememberChecked = true;
                cb.Unchecked += (_, __) => rememberChecked = false;
                rememberRow = cb;
            }

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(22, 4, 22, 20),
            };

            bool hasCancel = buttons is DialogButtons.OKCancel or DialogButtons.YesNo or DialogButtons.YesNoCancel;
            if (hasCancel)
            {
                btnRow.Children.Add(MakePillButton("取消", textPri, Utilities.ThemeBrush.Get("GlassLightBrush", Utilities.ThemeBrush.Surface4),
                    () => RequestClose(false), isPrimary: false));
                btnRow.Children.Add(new Border { Width = 10, Background = Brushes.Transparent });
            }
            btnRow.Children.Add(MakePillButton(GetConfirmText(buttons), accentFg, accentBg,
                () => RequestClose(true), isPrimary: true));

            var contentPanel = new StackPanel();
            contentPanel.Children.Add(titleRow);
            contentPanel.Children.Add(divider);
            contentPanel.Children.Add(messageText);
            if (rememberRow != null) contentPanel.Children.Add(rememberRow);
            contentPanel.Children.Add(btnRow);
            innerHost.Children.Add(contentPanel);

            // 拖动窗口 + 快捷键支持（Esc 取消 / Enter 确认）
            dlg.MouseLeftButtonDown += (_, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource is not Button)
                {
                    try { dlg.DragMove(); } catch { }
                }
            };
            dlg.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    RequestClose(false);
                }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    RequestClose(true);
                }
            };

            dlg.Loaded += (_, __) =>
            {
                if (!AxolotlMotion.FullMotionEnabled)
                {
                    outerRim.Opacity = 1.0;
                    cardTransform.ScaleX = 1.0;
                    cardTransform.ScaleY = 1.0;
                    translateTransform.Y = 0;
                    return;
                }

                var spring = AxolotlMotion.LiquidSpringBouncy;
                var scaleAnim = new DoubleAnimation(0.92, 1.0, AxolotlMotion.Ms(280)) { EasingFunction = spring };
                var moveAnim = new DoubleAnimation(14, 0, AxolotlMotion.Ms(260)) { EasingFunction = spring };
                var fadeAnim = new DoubleAnimation(0, 1.0, AxolotlMotion.Ms(180)) { EasingFunction = AxolotlMotion.EaseOut };

                cardTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                cardTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
                translateTransform.BeginAnimation(TranslateTransform.YProperty, moveAnim);
                outerRim.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
            };

            if (modeless)
            {
                dlg.Show();
                return dlg;
            }
            return dlg;
        }

        private static (string glyph, Brush fg, Brush bg) ResolveIconVisual(DialogIcon icon) => icon switch
        {
            DialogIcon.Success => ("✓", Utilities.ThemeBrush.Success, Utilities.ThemeBrush.Get("SuccessGlassBrush", Utilities.ThemeBrush.Surface4)),
            DialogIcon.Warning => ("!", Utilities.ThemeBrush.Warning, Utilities.ThemeBrush.Get("WarningGlassBrush", Utilities.ThemeBrush.Surface4)),
            DialogIcon.Error => ("✕", Utilities.ThemeBrush.Danger, Utilities.ThemeBrush.Get("DangerGlassBrush", Utilities.ThemeBrush.Surface4)),
            _ => ("i", Utilities.ThemeBrush.Info, Utilities.ThemeBrush.Get("InfoGlassBrush", Utilities.ThemeBrush.Surface4)),
        };

        private static void CloseDialog(Window dlg, bool? result, bool modeless, Border card, ScaleTransform scale, TranslateTransform trans)
        {
            void CommitClose()
            {
                try
                {
                    if (!modeless) dlg.DialogResult = result;
                    else dlg.Close();
                }
                catch
                {
                    try { dlg.Close(); } catch { }
                }
            }

            if (!AxolotlMotion.FullMotionEnabled)
            {
                CommitClose();
                return;
            }

            // 先完整播完 130ms 顺滑收拢动画，结束后再一次性写入 DialogResult / Close，彻底消灭旧版动画被截断与二次 Close Bug
            var sd = new DoubleAnimation(1.0, 0.94, AxolotlMotion.Ms(130)) { EasingFunction = AxolotlMotion.EaseIn };
            var ty = new DoubleAnimation(0, -6, AxolotlMotion.Ms(130)) { EasingFunction = AxolotlMotion.EaseIn };
            var fade = new DoubleAnimation(card.Opacity, 0.0, AxolotlMotion.Ms(125)) { EasingFunction = AxolotlMotion.EaseIn };
            fade.Completed += (_, __) => CommitClose();

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sd);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sd);
            trans.BeginAnimation(TranslateTransform.YProperty, ty);
            card.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private static string GetConfirmText(DialogButtons b) => b switch
        {
            DialogButtons.YesNo or DialogButtons.YesNoCancel => "确认",
            _ => "好",
        };

        private static ControlTemplate BuildRoundIconButtonTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "Bd";
            borderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cp);
            template.VisualTree = borderFactory;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Utilities.ThemeBrush.Surface4, "Bd"));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, Utilities.ThemeBrush.TextPrimary));
            template.Triggers.Add(hover);
            return template;
        }

        private static FrameworkElement MakePillButton(string text, Brush fg, Brush bg, Action onClick, bool isPrimary)
        {
            var btn = new Button
            {
                Content = text,
                Padding = new Thickness(22, 8, 22, 8),
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg,
                Background = bg,
                BorderBrush = isPrimary
                    ? Utilities.ThemeBrush.Get("LiquidAccentOuterBorderBrush", Brushes.Transparent)
                    : Utilities.ThemeBrush.Border,
                BorderThickness = new Thickness(1),
                FocusVisualStyle = null,
                Cursor = Cursors.Hand,
                MinWidth = 92,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };

            MotionAssist.SetPressScale(btn, 0.955);
            MotionAssist.SetPressScaleMs(btn, 100);
            btn.Click += (_, __) => onClick();

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "Bd";
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(18));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
            contentPresenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentPresenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(contentPresenter);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty,
                isPrimary
                    ? Utilities.ThemeBrush.Get("LiquidAccentHoverBrush", bg)
                    : Utilities.ThemeBrush.Get("GlassStrongBrush", Utilities.ThemeBrush.Surface4),
                "Bd"));
            template.Triggers.Add(hoverTrigger);

            btn.Template = template;
            return btn;
        }
    }

    public enum DialogIcon { Info, Success, Warning, Error }
    public enum DialogButtons { OK, OKCancel, YesNo, YesNoCancel }
}
