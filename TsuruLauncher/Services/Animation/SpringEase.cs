using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace TsuruLauncher.Services.Animation
{
    /// <summary>
    /// 真实二阶欠阻尼谐振弹簧曲线（Apple iOS 26 / SwiftUI Spring 物理模型）。
    ///
    /// <para>微分方程：x'' + 2ζω₀x' + ω₀²(x - 1) = 0，解析解：</para>
    /// <para>x(t) = 1 - e^(-ζω₀t) · (cos(ω_d t) + (ζ / √(1-ζ²)) · sin(ω_d t))</para>
    ///
    /// <para>特点：支持 Freeze() 后零分配在 WPF 渲染/合成线程全帧率（60/120/180Hz）求值，
    /// 起点加速度自然爆发、尾段呈物理阻尼收拢，比普通 CubicBezier 更有 iOS 26 Liquid Glass 的弹性张力。</para>
    /// </summary>
    public sealed class SpringEase : EasingFunctionBase
    {
        public static readonly DependencyProperty DampingRatioProperty =
            DependencyProperty.Register(nameof(DampingRatio), typeof(double), typeof(SpringEase),
                new PropertyMetadata(0.76, OnParamChanged));

        public static readonly DependencyProperty AngularFrequencyProperty =
            DependencyProperty.Register(nameof(AngularFrequency), typeof(double), typeof(SpringEase),
                new PropertyMetadata(10.5, OnParamChanged));

        /// <summary>阻尼比 ζ ∈ (0.25, 1.0]：越小回弹越明显（0.68 = 果冻弹，0.78 = 清脆微弹，0.92 = 顺滑无过冲）。</summary>
        public double DampingRatio
        {
            get => (double)GetValue(DampingRatioProperty);
            set => SetValue(DampingRatioProperty, value);
        }

        /// <summary>归一化角频率 ω₀（越大收敛越快，默认 10.5 在 t=1 时残差 &lt; 0.0005）。</summary>
        public double AngularFrequency
        {
            get => (double)GetValue(AngularFrequencyProperty);
            set => SetValue(AngularFrequencyProperty, value);
        }

        private double _zeta = 0.76;
        private double _omega = 10.5;
        private double _omegaD;
        private double _sinCoeff;
        private double _endValue = 1.0;
        private bool _paramsDirty = true;

        public SpringEase()
        {
            // 与 CubicBezierEase 相同：EaseIn 让 EasingFunctionBase 原样输出 EaseInCore 结果
            EasingMode = EasingMode.EaseIn;
        }

        public SpringEase(double dampingRatio, double angularFrequency = 10.5) : this()
        {
            DampingRatio = dampingRatio;
            AngularFrequency = angularFrequency;
        }

        private static void OnParamChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SpringEase s) s._paramsDirty = true;
        }

        private void EnsureParams()
        {
            if (!_paramsDirty) return;
            _zeta = Math.Clamp(double.IsNaN(DampingRatio) ? 0.76 : DampingRatio, 0.25, 1.0);
            _omega = Math.Clamp(double.IsNaN(AngularFrequency) ? 10.5 : AngularFrequency, 3.0, 30.0);

            if (_zeta >= 0.999)
            {
                _omegaD = 0.0;
                _sinCoeff = 0.0;
                _endValue = 1.0 - Math.Exp(-_omega) * (1.0 + _omega);
            }
            else
            {
                double root = Math.Sqrt(1.0 - _zeta * _zeta);
                _omegaD = _omega * root;
                _sinCoeff = _zeta / root;
                _endValue = EvaluateRaw(1.0);
            }
            if (Math.Abs(_endValue) < 1e-6) _endValue = 1.0;
            _paramsDirty = false;
        }

        private double EvaluateRaw(double t)
        {
            double decay = Math.Exp(-_zeta * _omega * t);
            if (_zeta >= 0.999)
                return 1.0 - decay * (1.0 + _omega * t);

            double phase = _omegaD * t;
            return 1.0 - decay * (Math.Cos(phase) + _sinCoeff * Math.Sin(phase));
        }

        protected override double EaseInCore(double normalizedTime)
        {
            if (double.IsNaN(normalizedTime) || normalizedTime <= 0.0) return 0.0;
            if (normalizedTime >= 1.0) return 1.0;

            EnsureParams();
            // 归一化使 t=1 精确等于 1.0，避免收尾跳变
            double v = EvaluateRaw(normalizedTime) / _endValue;
            if (double.IsNaN(v) || double.IsInfinity(v)) return normalizedTime;
            return Math.Clamp(v, -0.35, 1.35);
        }

        protected override Freezable CreateInstanceCore() => new SpringEase();
    }
}
