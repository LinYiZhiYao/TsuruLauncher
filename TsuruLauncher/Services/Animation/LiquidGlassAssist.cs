using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TsuruLauncher.Services.Animation
{
    /// <summary>
    /// iOS 26 Liquid Glass 核心交互引擎：
    /// 1) <see cref="EnableSpecularProperty"/>：跟随光标的液态玻璃镜面折射光晕 + 边缘高光反射（绝不遮字、自动跟随主题、零每帧分配）。
    /// 2) <see cref="SmoothScrollProperty"/>：类 iOS / macOS 惯性丝滑滚轮（仅滚动期间挂载帧回调，静止后零 CPU 占用）。
    /// </summary>
    public static class LiquidGlassAssist
    {
        #region 1. Cursor-Tracking Specular Highlight（光标镜面高光 + 折射边缘）

        private static readonly List<WeakReference<FrameworkElement>> _activeSpecularHosts = new();

        /// <summary>全局镜面追光开关（由设置页一键控制，关闭时零开销）。</summary>
        public static bool GlobalSpecularEnabled { get; private set; } = true;

        /// <summary>实时切换全局光标镜面追光；关闭时立刻摘除所有已挂载的折射高光层。</summary>
        public static void SetGlobalSpecularEnabled(bool enabled)
        {
            if (GlobalSpecularEnabled == enabled) return;
            GlobalSpecularEnabled = enabled;
            if (!enabled)
            {
                for (int i = _activeSpecularHosts.Count - 1; i >= 0; i--)
                {
                    if (_activeSpecularHosts[i].TryGetTarget(out var host))
                        DetachSpecular(host);
                    _activeSpecularHosts.RemoveAt(i);
                }
            }
        }

        public static readonly DependencyProperty EnableSpecularProperty =
            DependencyProperty.RegisterAttached("EnableSpecular", typeof(bool), typeof(LiquidGlassAssist),
                new PropertyMetadata(false, OnEnableSpecularChanged));

        public static bool GetEnableSpecular(DependencyObject o) => (bool)o.GetValue(EnableSpecularProperty);
        public static void SetEnableSpecular(DependencyObject o, bool v) => o.SetValue(EnableSpecularProperty, v);

        /// <summary>高光强度（0.0 ~ 1.0，默认 1.0；按钮/小卡片可略降）。</summary>
        public static readonly DependencyProperty SpecularIntensityProperty =
            DependencyProperty.RegisterAttached("SpecularIntensity", typeof(double), typeof(LiquidGlassAssist),
                new PropertyMetadata(1.0));

        public static double GetSpecularIntensity(DependencyObject o) => (double)o.GetValue(SpecularIntensityProperty);
        public static void SetSpecularIntensity(DependencyObject o, double v) => o.SetValue(SpecularIntensityProperty, v);

        /// <summary>圆角覆盖；NaN 时自动从 Border.CornerRadius.TopLeft 读取。</summary>
        public static readonly DependencyProperty SpecularRadiusProperty =
            DependencyProperty.RegisterAttached("SpecularRadius", typeof(double), typeof(LiquidGlassAssist),
                new PropertyMetadata(double.NaN));

        public static double GetSpecularRadius(DependencyObject o) => (double)o.GetValue(SpecularRadiusProperty);
        public static void SetSpecularRadius(DependencyObject o, double v) => o.SetValue(SpecularRadiusProperty, v);

        private static readonly DependencyProperty SpecularAdornerProperty =
            DependencyProperty.RegisterAttached("SpecularAdorner", typeof(LiquidSpecularAdorner), typeof(LiquidGlassAssist),
                new PropertyMetadata(null));

        private static void OnEnableSpecularChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not FrameworkElement fe) return;

            fe.MouseEnter -= OnSpecularMouseEnter;
            fe.MouseMove -= OnSpecularMouseMove;
            fe.MouseLeave -= OnSpecularMouseLeave;
            fe.Unloaded -= OnSpecularUnloaded;

            if (!(bool)e.NewValue)
            {
                DetachSpecular(fe);
                return;
            }

            fe.MouseEnter += OnSpecularMouseEnter;
            fe.MouseMove += OnSpecularMouseMove;
            fe.MouseLeave += OnSpecularMouseLeave;
            fe.Unloaded += OnSpecularUnloaded;
        }

        private static void OnSpecularMouseEnter(object sender, MouseEventArgs e)
        {
            if (!GlobalSpecularEnabled) return;
            if (sender is not FrameworkElement fe) return;
            var adorner = EnsureSpecularAdorner(fe);
            if (adorner == null) return;

            adorner.UpdatePointer(e.GetPosition(fe));
            AnimateSpecularOpacity(adorner, GetSpecularIntensity(fe), 180.0);
        }

        private static void OnSpecularMouseMove(object sender, MouseEventArgs e)
        {
            if (!GlobalSpecularEnabled) return;
            if (sender is not FrameworkElement fe) return;
            var adorner = (LiquidSpecularAdorner?)fe.GetValue(SpecularAdornerProperty);
            if (adorner == null) return;

            adorner.UpdatePointer(e.GetPosition(fe));
        }

        private static void OnSpecularMouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is not FrameworkElement fe) return;
            var adorner = (LiquidSpecularAdorner?)fe.GetValue(SpecularAdornerProperty);
            if (adorner == null) return;

            AnimateSpecularOpacity(adorner, 0.0, 240.0);
        }

        private static void OnSpecularUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe) DetachSpecular(fe);
        }

        private static void DetachSpecular(FrameworkElement fe)
        {
            if (fe.GetValue(SpecularAdornerProperty) is not LiquidSpecularAdorner adorner) return;
            fe.ClearValue(SpecularAdornerProperty);
            try { adorner.BeginAnimation(UIElement.OpacityProperty, null); } catch { }
            try { adorner.OwnerLayer?.Remove(adorner); } catch { }
            adorner.OwnerLayer = null;
        }

        private static LiquidSpecularAdorner? EnsureSpecularAdorner(FrameworkElement fe)
        {
            var existing = (LiquidSpecularAdorner?)fe.GetValue(SpecularAdornerProperty);
            if (existing != null) return existing;

            var layer = AdornerLayer.GetAdornerLayer(fe);
            if (layer == null) return null;

            double radius = GetSpecularRadius(fe);
            if (double.IsNaN(radius))
                radius = fe is Border b ? b.CornerRadius.TopLeft : 16.0;

            var adorner = new LiquidSpecularAdorner(fe, radius);
            fe.SetValue(SpecularAdornerProperty, adorner);
            try { layer.Add(adorner); }
            catch
            {
                fe.ClearValue(SpecularAdornerProperty);
                return null;
            }
            adorner.OwnerLayer = layer;
            TrackSpecularHost(fe);
            return adorner;
        }

        private static void TrackSpecularHost(FrameworkElement fe)
        {
            for (int i = _activeSpecularHosts.Count - 1; i >= 0; i--)
            {
                if (!_activeSpecularHosts[i].TryGetTarget(out var target))
                    _activeSpecularHosts.RemoveAt(i);
                else if (ReferenceEquals(target, fe))
                    return;
            }
            _activeSpecularHosts.Add(new WeakReference<FrameworkElement>(fe));
        }

        private static void AnimateSpecularOpacity(LiquidSpecularAdorner adorner, double to, double ms)
        {
            if (!AxolotlMotion.FullMotionEnabled)
            {
                adorner.BeginAnimation(UIElement.OpacityProperty, null);
                adorner.Opacity = to;
                return;
            }

            var anim = new DoubleAnimation(to, AxolotlMotion.Ms(ms))
            {
                EasingFunction = to > 0 ? AxolotlMotion.EaseOut : AxolotlMotion.EaseInOut,
            };
            adorner.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        /// <summary>
        /// 轻量镜面光晕 Adorner：
        /// - 透明度动画直接走 UIElement.Opacity（纯合成通道，不触发 InvalidateVisual）；
        /// - 光标移动超过 2.5px 才重绘光斑与镜面折射边；
        /// - 颜色动态感知当前主题（浅色/深色），切换主题后无需重建 Adorner。
        /// </summary>
        private sealed class LiquidSpecularAdorner : Adorner
        {
            private readonly double _radius;
            private Point _pointer = new(-999, -999);
            private long _lastRenderTicks;
            private static readonly long MinMoveTicks = Stopwatch.Frequency / 90; // 最高 90Hz 重绘光斑，不挤占帧预算

            public AdornerLayer? OwnerLayer;

            public LiquidSpecularAdorner(UIElement adorned, double radius) : base(adorned)
            {
                _radius = radius;
                IsHitTestVisible = false;
                Opacity = 0.0;
            }

            public void UpdatePointer(Point p)
            {
                double dx = p.X - _pointer.X;
                double dy = p.Y - _pointer.Y;
                if (dx * dx + dy * dy < 6.25) return; // < 2.5px 不重绘

                long now = Stopwatch.GetTimestamp();
                if (now - _lastRenderTicks < MinMoveTicks) return;

                _lastRenderTicks = now;
                _pointer = p;
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext dc)
            {
                var size = AdornedElement.RenderSize;
                if (size.Width <= 2 || size.Height <= 2) return;

                double r = Math.Max(0, Math.Min(_radius, Math.Min(size.Width, size.Height) / 2.0));
                bool isLight = Services.ThemeService.IsLightTheme;

                // 1) 光标处的柔和液态镜面光斑（极低透明度，绝不遮盖文字）
                double nx = Math.Clamp(_pointer.X / size.Width, 0.0, 1.0);
                double ny = Math.Clamp(_pointer.Y / size.Height, 0.0, 1.0);
                double spotRadius = Math.Clamp(Math.Max(size.Width, size.Height) * 0.42, 72.0, 220.0);

                var spotCenter = isLight
                    ? Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF)
                    : Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF);
                var spotMid = isLight
                    ? Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)
                    : Color.FromArgb(0x09, 0xFF, 0xFF, 0xFF);

                var spotBrush = new RadialGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute,
                    Center = _pointer,
                    GradientOrigin = _pointer,
                    RadiusX = spotRadius,
                    RadiusY = spotRadius,
                };
                spotBrush.GradientStops.Add(new GradientStop(spotCenter, 0.0));
                spotBrush.GradientStops.Add(new GradientStop(spotMid, 0.55));
                spotBrush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
                spotBrush.Freeze();

                // 2) 跟随光标角度的动态液态折射高光描边
                var accent = (Application.Current?.TryFindResource("AccentColor") is Color ac)
                    ? ac
                    : Color.FromRgb(0x4A, 0xDE, 0x80);

                var rimStart = isLight
                    ? Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)
                    : Color.FromArgb(0x78, 0xFF, 0xFF, 0xFF);
                var rimAccent = Color.FromArgb(isLight ? (byte)0x52 : (byte)0x58, accent.R, accent.G, accent.B);
                var rimEnd = isLight
                    ? Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)
                    : Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF);

                var rimBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(nx, ny),
                    EndPoint = new Point(1.0 - nx, 1.0 - ny),
                };
                rimBrush.GradientStops.Add(new GradientStop(rimStart, 0.0));
                rimBrush.GradientStops.Add(new GradientStop(rimAccent, 0.42));
                rimBrush.GradientStops.Add(new GradientStop(rimEnd, 1.0));
                rimBrush.Freeze();

                var pen = new Pen(rimBrush, 1.15);
                pen.Freeze();

                var rect = new Rect(0.6, 0.6, Math.Max(0, size.Width - 1.2), Math.Max(0, size.Height - 1.2));
                double innerR = Math.Max(0, r - 0.6);
                dc.DrawRoundedRectangle(spotBrush, pen, rect, innerR, innerR);
            }
        }

        #endregion

        #region 2. Smooth Inertia Scroll（类 iOS / macOS 丝滑惯性滚轮）

        public static readonly DependencyProperty SmoothScrollProperty =
            DependencyProperty.RegisterAttached("SmoothScroll", typeof(bool), typeof(LiquidGlassAssist),
                new PropertyMetadata(false, OnSmoothScrollChanged));

        public static bool GetSmoothScroll(DependencyObject o) => (bool)o.GetValue(SmoothScrollProperty);
        public static void SetSmoothScroll(DependencyObject o, bool v) => o.SetValue(SmoothScrollProperty, v);

        private static readonly DependencyProperty ScrollStateProperty =
            DependencyProperty.RegisterAttached("ScrollState", typeof(SmoothScrollState), typeof(LiquidGlassAssist),
                new PropertyMetadata(null));

        private static void OnSmoothScrollChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not ScrollViewer sv) return;

            sv.PreviewMouseWheel -= OnScrollPreviewMouseWheel;
            sv.Unloaded -= OnScrollUnloaded;

            if (!(bool)e.NewValue)
            {
                StopSmoothScroll(sv);
                return;
            }

            sv.PreviewMouseWheel += OnScrollPreviewMouseWheel;
            sv.Unloaded += OnScrollUnloaded;
        }

        private static void OnScrollUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is ScrollViewer sv) StopSmoothScroll(sv);
        }

        private static void OnScrollPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled || sender is not ScrollViewer sv) return;
            if (!AxolotlMotion.FullMotionEnabled) return;
            if (sv.ScrollableHeight <= 0.5) return;

            // 虚拟化按项滚动（CanContentScroll=True，例如 ComboBox 下拉）走原生路径，不破坏项级虚拟化
            if (sv.CanContentScroll) return;

            // 如果事件来自可滚动的子级（如嵌套 ScrollViewer / 多行 TextBox），优先让子级处理
            if (HasScrollableInnerOwner(e.OriginalSource as DependencyObject, sv, e.Delta))
                return;

            var state = (SmoothScrollState?)sv.GetValue(ScrollStateProperty);
            if (state == null)
            {
                state = new SmoothScrollState(sv);
                sv.SetValue(ScrollStateProperty, state);
            }

            // 如果用户刚刚拖过滚动条，先把目标同步回真实偏移
            if (!state.Running)
                state.TargetOffset = sv.VerticalOffset;

            // 标准鼠标滚轮一格 = 120 -> 约 92px，触控板高分辨率滚轮等比例平滑累加
            double step = -e.Delta * 0.78;
            double next = Math.Clamp(state.TargetOffset + step, 0.0, sv.ScrollableHeight);

            // 已经顶到尽头且继续往边界滚：放行给外层 ScrollViewer
            if (Math.Abs(next - sv.VerticalOffset) < 0.25 && !state.Running)
                return;

            state.TargetOffset = next;
            state.EnsureRunning();
            e.Handled = true;
        }

        private static bool HasScrollableInnerOwner(DependencyObject? source, ScrollViewer outer, int delta)
        {
            var cur = source;
            int guard = 0;
            while (cur != null && !ReferenceEquals(cur, outer) && guard++ < 48)
            {
                if (cur is ScrollViewer inner && inner.ScrollableHeight > 0.5)
                {
                    bool canScroll = delta < 0
                        ? inner.VerticalOffset < inner.ScrollableHeight - 0.5
                        : inner.VerticalOffset > 0.5;
                    if (canScroll) return true;
                }
                else if (cur is ComboBox cb && cb.IsDropDownOpen)
                {
                    return true;
                }
                try { cur = VisualTreeHelper.GetParent(cur); } catch { break; }
            }
            return false;
        }

        private static void StopSmoothScroll(ScrollViewer sv)
        {
            if (sv.GetValue(ScrollStateProperty) is SmoothScrollState st)
            {
                st.Stop();
                sv.ClearValue(ScrollStateProperty);
            }
        }

        private sealed class SmoothScrollState
        {
            private readonly ScrollViewer _sv;
            private long _lastTicks;
            public double TargetOffset;
            public bool Running;

            public SmoothScrollState(ScrollViewer sv)
            {
                _sv = sv;
                TargetOffset = sv.VerticalOffset;
            }

            public void EnsureRunning()
            {
                if (Running) return;
                Running = true;
                _lastTicks = Stopwatch.GetTimestamp();
                CompositionTarget.Rendering += OnFrame;
            }

            public void Stop()
            {
                if (!Running) return;
                Running = false;
                CompositionTarget.Rendering -= OnFrame;
            }

            private void OnFrame(object? sender, EventArgs e)
            {
                if (!Running || !_sv.IsLoaded || !_sv.IsVisible)
                {
                    Stop();
                    return;
                }

                long now = Stopwatch.GetTimestamp();
                double dt = (now - _lastTicks) / (double)Stopwatch.Frequency;
                _lastTicks = now;
                dt = Math.Clamp(dt, 0.001, 0.05);

                double current = _sv.VerticalOffset;
                double clampedTarget = Math.Clamp(TargetOffset, 0.0, _sv.ScrollableHeight);
                double diff = clampedTarget - current;

                if (Math.Abs(diff) < 0.45)
                {
                    _sv.ScrollToVerticalOffset(clampedTarget);
                    Stop();
                    return;
                }

                // 帧率无关的指数阻尼插值（60Hz / 120Hz / 180Hz 手感完全一致）
                double factor = 1.0 - Math.Exp(-16.5 * dt);
                _sv.ScrollToVerticalOffset(current + diff * factor);
            }
        }

        #endregion
    }
}
