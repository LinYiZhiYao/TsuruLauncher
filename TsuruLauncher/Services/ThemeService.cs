using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace TsuruLauncher.Services
{
    /// <summary>Base appearance of the launcher surfaces.</summary>
    public enum ThemeMode
    {
        Light,
        Dark,
        Oled
    }

    /// <summary>An accent swatch offered in the settings page.</summary>
    public class AccentSwatch
    {
        public string Key { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string Hex { get; init; } = "#4ADE80";
        public Brush Preview => ThemeService.PreviewBrush(Hex);
    }

    /// <summary>
    /// Runtime theming built around one idea: the user picks a *mode* and an
    /// *accent hue*; every other colour (surfaces, borders, text, accent
    /// variants) is derived algorithmically. That keeps any combination —
    /// including a custom hex or the Windows accent colour — looking coherent,
    /// and avoids shipping hand-tuned palettes.
    /// </summary>
    public static class ThemeService
    {
        private static ResourceDictionary? _override;

        /// <summary>Full surface + text ramp for one appearance mode.</summary>
        private sealed record ModePalette(
            string S1, string S2, string S3, string S4, string S5,
            string Bg, string Card, string Popover,
            string T1, string T2, string T3, string T4,
            byte BorderAlpha, byte BorderHoverAlpha);

        // ---- own ramps: cool neutral greys, light mode included ----
        private static readonly ModePalette LightMode = new(
            S1: "#F4F6F9", S2: "#FFFFFF", S3: "#FFFFFF", S4: "#EAEEF3", S5: "#DFE5EC",
            Bg: "#F4F6F9", Card: "#FFFFFF", Popover: "#FFFFFF",
            T1: "#141922", T2: "#3C4653", T3: "#586373", T4: "#6E7885",
            BorderAlpha: 0x3A, BorderHoverAlpha: 0x66);

        private static readonly ModePalette DarkMode = new(
            S1: "#0F1216", S2: "#161A20", S3: "#1B2028", S4: "#232A33", S5: "#2C343E",
            Bg: "#0F1216", Card: "#1B2028", Popover: "#242B34",
            T1: "#E8EDF2", T2: "#C3CCD6", T3: "#94A0AC", T4: "#6B7681",
            BorderAlpha: 0x26, BorderHoverAlpha: 0x48);

        private static readonly ModePalette OledMode = new(
            S1: "#000000", S2: "#0A0C0F", S3: "#101317", S4: "#171B20", S5: "#1F242A",
            Bg: "#000000", Card: "#101317", Popover: "#191E24",
            T1: "#EDF2F6", T2: "#C6CFD8", T3: "#8E9AA6", T4: "#66707A",
            BorderAlpha: 0x2C, BorderHoverAlpha: 0x52);

        private static ModePalette PaletteFor(ThemeMode mode) => mode switch
        {
            ThemeMode.Light => LightMode,
            ThemeMode.Oled => OledMode,
            _ => DarkMode
        };

        /// <summary>Accent presets — 现代珠宝色阶 + 苹果/Vercel 级极简曜石黑。</summary>
        public static IReadOnlyList<AccentSwatch> AccentPresets { get; } = new List<AccentSwatch>
        {
            new AccentSwatch { Key = "green",    DisplayName = "翡玉绿", Hex = "#10B981" },
            new AccentSwatch { Key = "obsidian", DisplayName = "曜石黑", Hex = "#18181B" },
            new AccentSwatch { Key = "blue",     DisplayName = "钴海蓝", Hex = "#3B82F6" },
            new AccentSwatch { Key = "violet",   DisplayName = "鸢尾紫", Hex = "#8B5CF6" },
            new AccentSwatch { Key = "cyan",     DisplayName = "青黛碧", Hex = "#14B8A6" },
            new AccentSwatch { Key = "orange",   DisplayName = "琥珀橙", Hex = "#F97316" },
            new AccentSwatch { Key = "rose",     DisplayName = "绯樱粉", Hex = "#EC4899" },
            new AccentSwatch { Key = "amber",    DisplayName = "流光金", Hex = "#F59E0B" }
        };

        public const string SystemAccentKey = "system";

        public static event Action? ThemeChanged;

        /// <summary>当前生效的外观模式（供镜面高光等实时光学层读取）。</summary>
        public static ThemeMode CurrentMode { get; private set; } = ThemeMode.Dark;

        /// <summary>当前是否为浅色外观。</summary>
        public static bool IsLightTheme => CurrentMode == ThemeMode.Light;

        /// <summary>当前生效的液态玻璃通透度（0.0 = 磨砂凝实，0.5 = 默认，1.0 = 极致晶透）。</summary>
        public static double CurrentGlassTransparency { get; private set; } = 0.5;

        #region Public API

        /// <summary>Applies mode + accent + optional glass transparency.</summary>
        public static void Apply(string? mode, string? accent, double? glassTransparency = null)
        {
            var app = Application.Current;
            if (app == null) return;

            try
            {
                var themeMode = ParseMode(mode);
                var accentHex = ResolveAccent(accent);
                double transparency = Math.Clamp(
                    glassTransparency ?? ConfigService.Instance.Settings.GlassTransparency,
                    0.0, 1.0);

                CurrentMode = themeMode;
                CurrentGlassTransparency = transparency;

                var dict = new ResourceDictionary();
                Paint(dict, themeMode, accentHex, transparency);

                var dicts = app.Resources.MergedDictionaries;
                if (_override != null) { try { dicts.Remove(_override); } catch { } }
                dicts.Add(dict);
                _override = dict;

                var check = (app.TryFindResource("AccentBrush") as SolidColorBrush)?.Color.ToString();
                Utilities.Logger.LogInfo($"[Theme] mode={themeMode} accent={accentHex} glass={transparency:0.00} -> {check}");

                ThemeChanged?.Invoke();
            }
            catch (Exception ex)
            {
                Utilities.Logger.LogError(ex, "ThemeService.Apply");
            }
        }

        public static ThemeMode ParseMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
        {
            "light" => ThemeMode.Light,
            "oled" => ThemeMode.Oled,
            _ => ThemeMode.Dark
        };

        /// <summary>Resolves an accent setting to a concrete colour.</summary>
        public static string ResolveAccent(string? accent)
        {
            if (string.IsNullOrWhiteSpace(accent)) return AccentPresets[0].Hex;

            if (string.Equals(accent, SystemAccentKey, StringComparison.OrdinalIgnoreCase))
                return SystemAccentHex() ?? AccentPresets[2].Hex;

            if (accent.StartsWith("#") && accent.Length >= 7)
                return NormalizeHex(accent);

            var preset = AccentPresets.FirstOrDefault(a => string.Equals(a.Key, accent, StringComparison.OrdinalIgnoreCase));
            return preset?.Hex ?? AccentPresets[0].Hex;
        }

        public static Brush PreviewBrush(string hex)
        {
            var b = new SolidColorBrush(ToColor(hex));
            b.Freeze();
            return b;
        }

        /// <summary>Reads the Windows accent colour (registry) and adapts it to our palette.</summary>
        public static string? SystemAccentHex()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
                if (key?.GetValue("AccentColor") is int raw)
                {
                    // stored as ABGR
                    int r = raw & 0xFF, g = (raw >> 8) & 0xFF, b = (raw >> 16) & 0xFF;
                    return AdaptHue(Color.FromRgb((byte)r, (byte)g, (byte)b));
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Keeps only the hue of an arbitrary colour and re-applies our own
        /// saturation/lightness, so a muddy system colour still produces a
        /// usable accent.
        /// </summary>
        public static string AdaptHue(Color source)
        {
            var (h, s, _) = ToHsl(source);
            double sat = Math.Clamp(Math.Max(s, 52), 45, 92);
            return ToHex(FromHsl(h, sat, 62));
        }

        #endregion

        #region Painting

        private static byte ScaleAlpha(byte baseAlpha, double factor, byte minAlpha = 0x58, byte maxAlpha = 0xFA)
        {
            int scaled = (int)Math.Round(baseAlpha * factor);
            return (byte)Math.Clamp(scaled, minAlpha, maxAlpha);
        }

        private static void Paint(ResourceDictionary d, ThemeMode mode, string accentHex, double glassTransparency)
        {
            var b = PaletteFor(mode);
            // 0.0 (磨砂凝实) -> 1.14x 不透明度; 0.5 (默认) -> 1.00x; 1.0 (极致晶透) -> 0.68x
            double alphaFactor = glassTransparency <= 0.5
                ? 1.14 - (glassTransparency / 0.5) * 0.14
                : 1.00 - ((glassTransparency - 0.5) / 0.5) * 0.32;

            var bg = ToColor(b.Bg);
            var card = ToColor(b.Card);
            var popover = ToColor(b.Popover);
            var textPrimary = ToColor(b.T1);

            // accent ramp derived from the single base colour
            var accent = ToColor(accentHex);
            var (ah, asat, al) = ToHsl(accent);
            bool isMonochrome = asat < 12;

            Color accentMain;
            Color accentHover;
            Color accentDim;
            Color accentLight;
            Color btnBase;
            Color btnHover;
            Color btnPress;
            Color accentFg;

            if (isMonochrome)
            {
                // 曜石黑 / 极简银（Apple / Vercel / Linear 风格无彩高定）
                if (mode == ThemeMode.Light)
                {
                    accentMain = Color.FromRgb(0x18, 0x18, 0x1B);
                    accentHover = Color.FromRgb(0x27, 0x27, 0x2A);
                    accentDim = Color.FromRgb(0x09, 0x09, 0x0B);
                    accentLight = Color.FromRgb(0x52, 0x52, 0x5B);
                    btnBase = Color.FromRgb(0x18, 0x18, 0x1B);
                    btnHover = Color.FromRgb(0x27, 0x27, 0x2B);
                    btnPress = Color.FromRgb(0x0C, 0x0C, 0x0F);
                    accentFg = Colors.White;
                }
                else
                {
                    accentMain = Color.FromRgb(0xF4, 0xF4, 0xF5);
                    accentHover = Color.FromRgb(0xFF, 0xFF, 0xFF);
                    accentDim = Color.FromRgb(0xD4, 0xD4, 0xD8);
                    accentLight = Color.FromRgb(0xFF, 0xFF, 0xFF);
                    btnBase = Color.FromRgb(0xF2, 0xF4, 0xF7);
                    btnHover = Color.FromRgb(0xFF, 0xFF, 0xFF);
                    btnPress = Color.FromRgb(0xDC, 0xE1, 0xE8);
                    accentFg = Color.FromRgb(0x0B, 0x0D, 0x12);
                }
            }
            else
            {
                // 图标/文字用强调色（浅色沉稳不刺眼，深色明快通透）
                double textL = mode == ThemeMode.Light
                    ? Math.Clamp(al, 34, 44)
                    : Math.Clamp(Math.Max(al, 54), 52, 68);
                double textSat = Math.Clamp(asat, 52, 90);
                accentMain = FromHsl(ah, textSat, textL);
                accentHover = FromHsl(ah, Math.Min(textSat * 1.04, 96), Math.Min(textL + 6, 76));
                accentDim = FromHsl(ah, textSat, Math.Max(textL - 10, 24));
                accentLight = FromHsl(ah, Math.Max(textSat - 10, 36), Math.Min(textL + 16, 84));

                // 主按钮/激活胶囊专用色：与文字强调色解耦，杜绝浅色泥泞暗绿与深色刺眼荧光绿
                // 蓝/紫等冷色视觉亮度低，明度抬高到 48–56%；绿/青/橙等保持 36–43% 高级冷缎面质感
                bool isCoolDeepHue = ah >= 205 && ah <= 295;
                double btnL = isCoolDeepHue
                    ? (mode == ThemeMode.Light ? Math.Clamp(al, 46, 56) : Math.Clamp(al, 50, 58))
                    : (mode == ThemeMode.Light ? Math.Clamp(al, 35, 41) : Math.Clamp(al, 37, 43));
                double btnSat = Math.Clamp(asat, 62, 86);
                btnBase = FromHsl(ah, btnSat, btnL);
                btnHover = FromHsl(ah, Math.Min(btnSat + 3, 92), Math.Min(btnL + 4.5, 68));
                btnPress = FromHsl(ah, btnSat, Math.Max(btnL - 5, 24));

                // 按感知亮度自动决定纯白或深墨文字（绝大部分珠宝色用纯白字，高明度金黄用深墨字）
                accentFg = PerceivedLuminance(btnBase) > 0.46
                    ? Color.FromRgb(0x0B, 0x0F, 0x14)
                    : Colors.White;
            }

            // WPF-UI 自己的控件（ui:TextBox 占位符、ui:Button 等）需要显式切主题，
            // 否则浅色模式下它们的文字/占位符仍是深色主题的白色
            try
            {
                bool isLight = mode == ThemeMode.Light;
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(
                    isLight ? Wpf.Ui.Appearance.ApplicationTheme.Light : Wpf.Ui.Appearance.ApplicationTheme.Dark,
                    Wpf.Ui.Controls.WindowBackdropType.None,
                    false);

                // 让 WPF-UI 自带控件的强调色跟随我们的主题强调色（否则默认还是系统的蓝色）
                Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(
                    accentMain,
                    isLight ? Wpf.Ui.Appearance.ApplicationTheme.Light : Wpf.Ui.Appearance.ApplicationTheme.Dark,
                    false);
            }
            catch { }

            Brush(d, "AccentBrush", accentMain);
            Brush(d, "AccentHoverBrush", accentHover);
            Brush(d, "AccentDimBrush", accentDim);
            Brush(d, "AccentLightBrush", accentLight);
            Brush(d, "AccentForegroundBrush", accentFg);
            Brush(d, "SystemAccentColorBrush", accentMain);
            Brush(d, "SystemAccentColorPrimaryBrush", accentMain);
            Brush(d, "SystemAccentColorSecondaryBrush", accentDim);
            Brush(d, "SystemAccentColorTertiaryBrush", accentLight);
            Brush(d, "AccentGlassLightBrush", accentMain, 0x16);
            Brush(d, "AccentGlassMediumBrush", accentMain, 0x22);
            Brush(d, "AccentGlassStrongBrush", accentMain, 0x33);
            Brush(d, "AccentBorderBrush", accentMain, 0x50);

            d["AccentColor"] = accentMain;
            d["AccentHoverColor"] = accentHover;
            d["AccentDimColor"] = accentDim;
            d["AccentLightColor"] = accentLight;

            // surfaces
            Brush(d, "BackgroundBrush", bg);
            Brush(d, "CardBrush", card);
            Brush(d, "PopoverBrush", popover);
            Brush(d, "TileBrush", card, 0x99);

            // 5-step surface ramp（全部采用中性冷白 / 深海灰玻璃阶梯，无色偏，跟随通透度微调）
            if (mode == ThemeMode.Light)
            {
                Brush(d, "Surface1Brush", Color.FromArgb(0xFF, 0xF1, 0xF4, 0xF8));
                Brush(d, "Surface2Brush", Color.FromArgb(ScaleAlpha(0xEB, alphaFactor, 0xA4), 0xFF, 0xFF, 0xFF));
                Brush(d, "Surface3Brush", Color.FromArgb(ScaleAlpha(0xE0, alphaFactor, 0x9A), 0xFA, 0xFC, 0xFF));
                Brush(d, "Surface4Brush", Color.FromArgb(ScaleAlpha(0xCC, alphaFactor, 0x8C), 0xE6, 0xEC, 0xF3));
                Brush(d, "Surface5Brush", Color.FromArgb(ScaleAlpha(0xDC, alphaFactor, 0x98), 0xDC, 0xE3, 0xEC));
            }
            else if (mode == ThemeMode.Oled)
            {
                Brush(d, "Surface1Brush", ToColor(b.S1));
                Brush(d, "Surface2Brush", Color.FromArgb(ScaleAlpha(0xCC, alphaFactor, 0x7A), 0x0E, 0x11, 0x16));
                Brush(d, "Surface3Brush", Color.FromArgb(ScaleAlpha(0xD2, alphaFactor, 0x82), 0x15, 0x19, 0x21));
                Brush(d, "Surface4Brush", Color.FromArgb(ScaleAlpha(0xD6, alphaFactor, 0x86), 0x1D, 0x23, 0x2E));
                Brush(d, "Surface5Brush", Color.FromArgb(ScaleAlpha(0xDE, alphaFactor, 0x8E), 0x26, 0x2E, 0x3B));
            }
            else
            {
                Brush(d, "Surface1Brush", ToColor(b.S1));
                Brush(d, "Surface2Brush", Color.FromArgb(ScaleAlpha(0xCC, alphaFactor, 0x7A), 0x17, 0x1C, 0x24));
                Brush(d, "Surface3Brush", Color.FromArgb(ScaleAlpha(0xD2, alphaFactor, 0x82), 0x1E, 0x24, 0x2F));
                Brush(d, "Surface4Brush", Color.FromArgb(ScaleAlpha(0xD6, alphaFactor, 0x86), 0x26, 0x2E, 0x3C));
                Brush(d, "Surface5Brush", Color.FromArgb(ScaleAlpha(0xDE, alphaFactor, 0x8E), 0x30, 0x3A, 0x4A));
            }

            // text
            Brush(d, "TextPrimaryBrush", textPrimary);
            Brush(d, "TextSecondaryBrush", ToColor(b.T2));
            Brush(d, "TextTertiaryBrush", ToColor(b.T3));
            Brush(d, "TextDimBrush", ToColor(b.T4));

            // ── iOS 26 Liquid Glass × Axolotl 无缝一体化外框材质体系（全部冻结）──
            if (mode == ThemeMode.Light)
            {
                // 统一无缝外框（顶栏 + 左导航 + 右信息栏共用，纯洁冰白通透玻璃）
                LinearGradient(d, "GlassShellBrush",
                    (Color.FromArgb(ScaleAlpha(0xE8, alphaFactor, 0x9C), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xDC, alphaFactor, 0x90), 0xF8, 0xFA, 0xFD), 1.0));
                LinearGradient(d, "TopBarBrush",
                    (Color.FromArgb(ScaleAlpha(0xE8, alphaFactor, 0x9C), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xDC, alphaFactor, 0x90), 0xF8, 0xFA, 0xFD), 1.0));
                // 内嵌中央画布（比外框微沉一档，像美西螈的雾灰白内槽，让内部白玻璃卡片自然浮起）
                LinearGradient(d, "SurfaceContentBrush",
                    (Color.FromArgb(ScaleAlpha(0xCA, alphaFactor, 0x7A), 0xEE, 0xF2, 0xF7), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xC0, alphaFactor, 0x70), 0xE8, 0xED, 0xF4), 1.0));
                LinearGradient(d, "GlassLightBrush",
                    (Color.FromArgb(ScaleAlpha(0xDE, alphaFactor, 0x92), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xCE, alphaFactor, 0x84), 0xF8, 0xFA, 0xFD), 1.0));
                LinearGradient(d, "GlassMediumBrush",
                    (Color.FromArgb(ScaleAlpha(0xE6, alphaFactor, 0x9A), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xD6, alphaFactor, 0x8C), 0xF5, 0xF8, 0xFC), 1.0));
                LinearGradient(d, "GlassStrongBrush",
                    (Color.FromArgb(ScaleAlpha(0xF0, alphaFactor, 0xA8), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xE2, alphaFactor, 0x9A), 0xF4, 0xF7, 0xFB), 1.0));
                LinearGradient(d, "GlassHeavyBrush",
                    (Color.FromArgb(ScaleAlpha(0xF8, alphaFactor, 0xBA), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xEE, alphaFactor, 0xAC), 0xF0, 0xF4, 0xFA), 1.0));
                LinearGradient(d, "SurfaceFloatingBrush",
                    (Color.FromArgb(ScaleAlpha(0xEC, alphaFactor, 0xA6), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xDE, alphaFactor, 0x98), 0xF7, 0xFA, 0xFE), 1.0));
                LinearGradient(d, "SurfaceDropdownBrush",
                    (Color.FromArgb(0xF8, 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(0xF0, 0xF4, 0xF7, 0xFC), 1.0));

                // 45° 镜面折射高光边（中性冷白玻璃高光，清晰柔和不突兀）
                LinearGradient45(d, "GlassBorderBrush",
                    (Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(0x40, 0x94, 0xA3, 0xB8), 0.44),
                    (Color.FromArgb(0x2C, 0x84, 0x94, 0xA8), 0.76),
                    (Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF), 1.0));
                LinearGradient45(d, "GlassBorderHoverBrush",
                    (Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), 0.0),
                    (ApplyAlpha(accentMain, 0x5E), 0.45),
                    (Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF), 1.0));

                // 顶部柔和折射光带（克制清透，不再像旧版塑料发白）
                LinearGradient(d, "LiquidTopSheenBrush",
                    (Color.FromArgb(0x52, 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 0.5),
                    (Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0));

                // 液态悬浮岛底色
                LinearGradient(d, "LiquidPillBrush",
                    (Color.FromArgb(ScaleAlpha(0xEA, alphaFactor, 0xA2), 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(ScaleAlpha(0xD6, alphaFactor, 0x90), 0xF2, 0xF5, 0xFA), 1.0));

                // 窗口柔和大气层光晕（极淡强调色折射）
                LinearGradient45(d, "LiquidAmbientBrush",
                    (ApplyAlpha(accentLight, 0x18), 0.0),
                    (Color.FromArgb(0x08, 0x94, 0xB8, 0xE8), 0.55),
                    (ApplyAlpha(accentMain, 0x12), 1.0));

                // 美西螈风格预加载启动页画刷（浅色版：柔润珠光白 + 强调色微晕）
                LinearGradient45(d, "SplashBackgroundBrush",
                    (Mix(Color.FromRgb(0xF6, 0xF8, 0xFB), accentLight, 0.14), 0.0),
                    (Color.FromRgb(0xEE, 0xF2, 0xF7), 0.52),
                    (Mix(Color.FromRgb(0xE8, 0xEE, 0xF5), accentMain, 0.10), 1.0));
                Brush(d, "SplashWatermarkBrush", Mix(Color.FromRgb(0x7C, 0x8A, 0x9E), accentMain, 0.25), 0x16);
                Brush(d, "SplashTrackBrush", Color.FromArgb(0x24, 0x1E, 0x29, 0x3B));
                RadialGlow(d, "SplashGlowBrush", ApplyAlpha(accentMain, 0x30), ApplyAlpha(accentMain, 0x00));

                Brush(d, "SurfaceInputBrush", Color.FromArgb(ScaleAlpha(0xD8, alphaFactor, 0x9A), 0xEA, 0xEF, 0xF5));
                Brush(d, "SliderThumbBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
                Brush(d, "SliderThumbBorderBrush", Color.FromArgb(0x45, 0x64, 0x74, 0x8B));
            }
            else
            {
                bool oled = mode == ThemeMode.Oled;
                byte aTop = ScaleAlpha(oled ? (byte)0xD2 : (byte)0xCC, alphaFactor, 0x7E);
                byte aBot = ScaleAlpha(oled ? (byte)0xC2 : (byte)0xBA, alphaFactor, 0x70);

                // 统一无缝外框（比中央画布略微提亮一档，形成优雅的深色内嵌景深）
                LinearGradient(d, "GlassShellBrush",
                    (ApplyAlpha(Mix(card, Colors.White, oled ? 0.03 : 0.045), ScaleAlpha(oled ? (byte)0xDC : (byte)0xD6, alphaFactor, 0x86)), 0.0),
                    (ApplyAlpha(card, ScaleAlpha(oled ? (byte)0xD0 : (byte)0xC8, alphaFactor, 0x7A)), 1.0));
                LinearGradient(d, "TopBarBrush",
                    (ApplyAlpha(Mix(card, Colors.White, oled ? 0.03 : 0.045), ScaleAlpha(oled ? (byte)0xDC : (byte)0xD6, alphaFactor, 0x86)), 0.0),
                    (ApplyAlpha(card, ScaleAlpha(oled ? (byte)0xD0 : (byte)0xC8, alphaFactor, 0x7A)), 1.0));
                // 中央内嵌画布（略深邃半透明，托起内部卡片层次）
                LinearGradient(d, "SurfaceContentBrush",
                    (ApplyAlpha(bg, ScaleAlpha(oled ? (byte)0xD6 : (byte)0xCA, alphaFactor, 0x74)), 0.0),
                    (ApplyAlpha(bg, ScaleAlpha(oled ? (byte)0xCC : (byte)0xBE, alphaFactor, 0x6A)), 1.0));
                LinearGradient(d, "GlassLightBrush",
                    (ApplyAlpha(Mix(card, Colors.White, 0.05), (byte)Math.Max(0x64, aTop - 10)), 0.0),
                    (ApplyAlpha(card, (byte)Math.Max(0x5A, aBot - 10)), 1.0));
                LinearGradient(d, "GlassMediumBrush",
                    (ApplyAlpha(Mix(card, Colors.White, 0.07), aTop), 0.0),
                    (ApplyAlpha(card, aBot), 1.0));
                LinearGradient(d, "GlassStrongBrush",
                    (ApplyAlpha(Mix(popover, Colors.White, 0.09), ScaleAlpha(0xE0, alphaFactor, 0x8E)), 0.0),
                    (ApplyAlpha(popover, ScaleAlpha(0xD2, alphaFactor, 0x82)), 1.0));
                LinearGradient(d, "GlassHeavyBrush",
                    (ApplyAlpha(Mix(popover, Colors.White, 0.13), ScaleAlpha(0xEC, alphaFactor, 0x9C)), 0.0),
                    (ApplyAlpha(popover, ScaleAlpha(0xE0, alphaFactor, 0x90)), 1.0));
                LinearGradient(d, "SurfaceFloatingBrush",
                    (ApplyAlpha(Mix(card, Colors.White, 0.09), ScaleAlpha(0xDE, alphaFactor, 0x92)), 0.0),
                    (ApplyAlpha(card, ScaleAlpha(0xCE, alphaFactor, 0x84)), 1.0));
                LinearGradient(d, "SurfaceDropdownBrush",
                    (ApplyAlpha(Mix(popover, Colors.White, 0.07), 0xF4), 0.0),
                    (ApplyAlpha(popover, 0xEE), 1.0));

                // 深色 / OLED 冰晶白 45° 镜面折射高光边
                LinearGradient45(d, "GlassBorderBrush",
                    (Color.FromArgb(oled ? (byte)0x42 : (byte)0x52, 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(oled ? (byte)0x14 : (byte)0x1C, 0xFF, 0xFF, 0xFF), 0.42),
                    (Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF), 0.78),
                    (Color.FromArgb(oled ? (byte)0x24 : (byte)0x2E, 0xFF, 0xFF, 0xFF), 1.0));
                LinearGradient45(d, "GlassBorderHoverBrush",
                    (Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF), 0.0),
                    (ApplyAlpha(accentLight, 0x6A), 0.46),
                    (Color.FromArgb(0x46, 0xFF, 0xFF, 0xFF), 1.0));

                LinearGradient(d, "LiquidTopSheenBrush",
                    (Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF), 0.0),
                    (Color.FromArgb(0x09, 0xFF, 0xFF, 0xFF), 0.5),
                    (Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0));

                LinearGradient(d, "LiquidPillBrush",
                    (ApplyAlpha(Mix(popover, Colors.White, 0.09), ScaleAlpha(0xDC, alphaFactor, 0x90)), 0.0),
                    (ApplyAlpha(card, ScaleAlpha(0xCC, alphaFactor, 0x82)), 1.0));

                LinearGradient45(d, "LiquidAmbientBrush",
                    (ApplyAlpha(accentMain, 0x14), 0.0),
                    (Color.FromArgb(0x0A, 0x38, 0xBD, 0xF8), 0.55),
                    (ApplyAlpha(accentDim, 0x10), 1.0));

                // 美西螈风格预加载启动页画刷（深色 / OLED：沉浸暗色调融合强调色氛围光）
                var splashBase = oled ? Color.FromRgb(0x07, 0x09, 0x0C) : Color.FromRgb(0x10, 0x15, 0x1C);
                LinearGradient45(d, "SplashBackgroundBrush",
                    (Mix(splashBase, accentDim, oled ? 0.14 : 0.22), 0.0),
                    (Mix(splashBase, accentMain, oled ? 0.06 : 0.10), 0.52),
                    (Mix(splashBase, Colors.Black, 0.24), 1.0));
                Brush(d, "SplashWatermarkBrush", Mix(Colors.White, accentLight, 0.35), 0x14);
                Brush(d, "SplashTrackBrush", Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
                RadialGlow(d, "SplashGlowBrush", ApplyAlpha(accentMain, 0x3C), ApplyAlpha(accentMain, 0x00));

                Brush(d, "SurfaceInputBrush", Color.FromArgb(0x24, 0xE8, 0xED, 0xF2));
                Brush(d, "SliderThumbBrush", Color.FromRgb(0xF4, 0xF7, 0xFA));
                Brush(d, "SliderThumbBorderBrush", Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
            }

            // ── 2026 Apple iOS 26 × Linear 高定缎面主按钮体系 ──
            // 摒弃 2007 Vista 塑料强渐变与 16px 白光条，改用 HSL 纯净微梯度（零掺黑发脏）+ 1px 发丝高光环 + 柔和氛围阴影
            if (isMonochrome)
            {
                LinearGradient(d, "LiquidAccentBrush",
                    (Mix(btnBase, Colors.White, mode == ThemeMode.Light ? 0.08 : 0.04), 0.0),
                    (btnBase, 0.52),
                    (Mix(btnBase, Colors.Black, mode == ThemeMode.Light ? 0.08 : 0.05), 1.0));
                LinearGradient(d, "LiquidAccentHoverBrush",
                    (Mix(btnHover, Colors.White, 0.06), 0.0),
                    (btnHover, 0.52),
                    (Mix(btnHover, Colors.Black, 0.04), 1.0));
            }
            else
            {
                var (bh, bs, bl) = ToHsl(btnBase);
                var (hh, hs, hl) = ToHsl(btnHover);
                LinearGradient(d, "LiquidAccentBrush",
                    (FromHsl(bh, Math.Max(bs - 3, 45), Math.Min(bl + 4.0, 74)), 0.0),
                    (btnBase, 0.50),
                    (FromHsl(bh, Math.Min(bs + 3, 94), Math.Max(bl - 4.2, 22)), 1.0));
                LinearGradient(d, "LiquidAccentHoverBrush",
                    (FromHsl(hh, Math.Max(hs - 2, 48), Math.Min(hl + 3.5, 78)), 0.0),
                    (btnHover, 0.50),
                    (FromHsl(hh, Math.Min(hs + 3, 96), Math.Max(hl - 3.5, 24)), 1.0));
            }
            Brush(d, "LiquidAccentPressedBrush", btnPress);
            d["LiquidAccentShadowColor"] = isMonochrome
                ? Color.FromRgb(0x09, 0x09, 0x0B)
                : btnBase;

            // 1px 内层顶部发丝高光环（inset 0 1px 0 rgba(255,255,255,0.34) + 极细底部暗线立体收边）
            LinearGradient(d, "LiquidButtonRimBrush",
                (Color.FromArgb(isMonochrome && mode != ThemeMode.Light ? (byte)0xCC : (mode == ThemeMode.Light ? (byte)0x66 : (byte)0x58), 0xFF, 0xFF, 0xFF), 0.0),
                (Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF), 0.36),
                (Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.76),
                (Color.FromArgb(mode == ThemeMode.Light ? (byte)0x24 : (byte)0x28, 0x00, 0x00, 0x00), 1.0));

            // 1px 精致外框（浅色模式用深同色细线勾勒锐度，深色模式用微亮同色光学边缘）
            LinearGradient(d, "LiquidAccentOuterBorderBrush",
                (mode == ThemeMode.Light ? Mix(btnBase, Colors.Black, 0.14) : ApplyAlpha(Mix(btnBase, Colors.White, 0.36), 0xB2), 0.0),
                (mode == ThemeMode.Light ? Mix(btnBase, Colors.Black, 0.24) : ApplyAlpha(Mix(btnBase, Colors.Black, 0.18), 0x8C), 1.0));

            LinearGradient(d, "LiquidNavPillBrush",
                (ApplyAlpha(Mix(accentMain, Colors.White, 0.16), mode == ThemeMode.Light ? (byte)0x28 : (byte)0x32), 0.0),
                (ApplyAlpha(accentMain, mode == ThemeMode.Light ? (byte)0x18 : (byte)0x20), 1.0));
            LinearGradient45(d, "LiquidPillBorderBrush",
                (ApplyAlpha(Colors.White, mode == ThemeMode.Light ? (byte)0xD8 : (byte)0x4E), 0.0),
                (ApplyAlpha(accentMain, 0x3C), 0.5),
                (ApplyAlpha(Colors.White, mode == ThemeMode.Light ? (byte)0x88 : (byte)0x22), 1.0));
            Brush(d, "GlassBorderSolidBrush", mode == ThemeMode.Light ? Color.FromArgb(0x32, 0x64, 0x74, 0x8B) : Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));

            // semantic（浅色模式下加深，否则亮色语义色当文字用对比度不足）
            bool lightMode = mode == ThemeMode.Light;
            Brush(d, "WarningBrush", lightMode ? "#B26A00" : "#FACC15");
            Brush(d, "DangerBrush", lightMode ? "#D64545" : "#F87171");
            Brush(d, "SuccessBrush", lightMode ? "#17874B" : "#4ADE80");
            Brush(d, "InfoBrush", lightMode ? "#1F6FB2" : "#38BDF8");
            // 半透明底色：徽标 / 标签 / 状态胶囊，深浅色下都保持可读
            Brush(d, "WarningGlassBrush", lightMode ? "#B26A00" : "#FACC15", 0x28);
            Brush(d, "DangerGlassBrush", lightMode ? "#D64545" : "#F87171", 0x28);
            Brush(d, "SuccessGlassBrush", lightMode ? "#17874B" : "#4ADE80", 0x28);
            Brush(d, "InfoGlassBrush", lightMode ? "#1F6FB2" : "#38BDF8", 0x28);
            Brush(d, "ScrimBrush", "#000000", mode == ThemeMode.Light ? (byte)0x38 : (byte)0x80);
            Brush(d, "ScrollBarBrush", textPrimary, 0x45);
            Brush(d, "ScrollBarHoverBrush", textPrimary, 0x70);

            // 滑块轨道（未填充的那一段）。
            // ⚠ 之前用的是 GlassLightBrush，而浅色模式下它就是 Surface2 —— 一种很浅的
            //   表面色，铺在白色卡片上完全看不见，滑块看起来只有一个孤立的白点。
            //   用 textPrimary + 低透明度：浅色下是浅灰、深色下是深灰，
            //   一个值就能在两种主题下都有足够对比，不用分支。
            Brush(d, "SliderTrackBrush", textPrimary, 0x2E);

            // legacy aliases still referenced by older styles
            Brush(d, "iOS26.Accent", accentMain);
            Brush(d, "iOS26.AccentHover", accentHover);
            Brush(d, "iOS26.AccentDim", accentDim);
            Brush(d, "iOS26.SidebarLayer", bg, 0x4D);
            Brush(d, "iOS26.ContentLayer", card, 0xF0);
            Brush(d, "iOS26.FloatingLayer", popover, 0xF0);
            Brush(d, "iOS26.CardLayer", textPrimary, 0x30);
            // scrim colour follows the mode (dark veil vs light veil)
            if (mode == ThemeMode.Light)
                Brush(d, "iOS26.Background", "#FFFFFF", 0x55);
            else
                Brush(d, "iOS26.Background", "#000000", 0x40);
        }

        #endregion

        #region Colour helpers

        private static void Brush(ResourceDictionary d, string key, string hex, byte? alpha = null)
        {
            var b = new SolidColorBrush(ApplyAlpha(ToColor(hex), alpha));
            b.Freeze();
            d[key] = b;
        }

        private static void RadialGlow(ResourceDictionary d, string key, Color inner, Color outer)
        {
            var b = new RadialGradientBrush(inner, outer)
            {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            b.Freeze();
            d[key] = b;
        }

        private static void Brush(ResourceDictionary d, string key, Color color, byte? alpha = null)
        {
            var b = new SolidColorBrush(ApplyAlpha(color, alpha));
            b.Freeze();
            d[key] = b;
        }

        private static void LinearGradient(ResourceDictionary d, string key, params (Color color, double offset)[] stops)
        {
            var lg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            foreach (var (c, o) in stops) lg.GradientStops.Add(new GradientStop(c, o));
            lg.Freeze();
            d[key] = lg;
        }

        private static void LinearGradient45(ResourceDictionary d, string key, params (Color color, double offset)[] stops)
        {
            var lg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            foreach (var (c, o) in stops) lg.GradientStops.Add(new GradientStop(c, o));
            lg.Freeze();
            d[key] = lg;
        }

        private static double PerceivedLuminance(Color c)
        {
            static double Lin(byte v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        }

        private static Color ApplyAlpha(Color c, byte? alpha)
            => alpha.HasValue ? Color.FromArgb(alpha.Value, c.R, c.G, c.B) : c;

        private static Color Mix(Color a, Color b, double t)
        {
            byte L(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
            return Color.FromArgb(255, L(a.R, b.R), L(a.G, b.G), L(a.B, b.B));
        }

        private static Color ToColor(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(NormalizeHex(hex)); }
            catch { return Colors.Gray; }
        }

        private static string NormalizeHex(string hex)
        {
            hex = hex.Trim();
            if (!hex.StartsWith("#")) hex = "#" + hex;
            // 同时支持 #RRGGBB (7) 与 #AARRGGBB (9)，绝不截断 8 位 ARGB 导致色偏
            if (hex.Length == 9) return hex;
            return hex.Length >= 7 ? hex.Substring(0, 7) : hex;
        }

        private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        /// <summary>RGB → HSL (h in 0..360, s/l in 0..100).</summary>
        private static (double h, double s, double l) ToHsl(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double l = (max + min) / 2.0;
            double d = max - min;
            double s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
            double h = 0;
            if (d != 0)
            {
                if (max == r) h = ((g - b) / d) % 6;
                else if (max == g) h = (b - r) / d + 2;
                else h = (r - g) / d + 4;
                h *= 60;
                if (h < 0) h += 360;
            }
            return (h, s * 100, l * 100);
        }

        /// <summary>HSL → RGB.</summary>
        private static Color FromHsl(double h, double s, double l)
        {
            s = Math.Clamp(s, 0, 100) / 100.0;
            l = Math.Clamp(l, 0, 100) / 100.0;
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double hp = (((h % 360) + 360) % 360) / 60.0;
            double x = c * (1 - Math.Abs((hp % 2) - 1));
            double r = 0, g = 0, b = 0;
            if (hp < 1) { r = c; g = x; }
            else if (hp < 2) { r = x; g = c; }
            else if (hp < 3) { g = c; b = x; }
            else if (hp < 4) { g = x; b = c; }
            else if (hp < 5) { r = x; b = c; }
            else { r = c; b = x; }
            double m = l - c / 2;
            byte B(double v) => (byte)Math.Round(Math.Clamp(v + m, 0, 1) * 255);
            return Color.FromRgb(B(r), B(g), B(b));
        }

        #endregion
    }
}
