using System;
using System.IO;
using Newtonsoft.Json;
using TsuruLauncher.Models;

namespace TsuruLauncher.Services
{
    public class AppConfig
    {
        public string JavaPath { get; set; } = string.Empty;
        public string GamePath { get; set; } = string.Empty;
        public int MaxRam { get; set; } = 4096;
        public int MinRam { get; set; } = 512;
        public bool AutoDetectMemory { get; set; } = true;
        public int WindowWidth { get; set; } = 854;
        public int WindowHeight { get; set; } = 480;
        public bool Fullscreen { get; set; } = false;
        public string DownloadSource { get; set; } = "Official";
        /// <summary>
        /// **所有**登录过的账号。
        ///
        /// ⚠ 以前只存一个 <see cref="SelectedAccount"/> —— 用户切换账号时，
        ///   上一个账号就被**直接覆盖**了，重启后只剩最后用的那个，
        ///   看起来就是"我另一个账号不见了"。现在改成存整个列表 + 一个"当前是谁"的标识。
        /// </summary>
        public List<Account> Accounts { get; set; } = new();

        /// <summary>
        /// 当前选中的账号标识（<c>Uuid</c>；离线账号没有 Uuid 就用 <c>用户名|类型</c>）。
        /// 空 = 用列表里第一个。
        /// </summary>
        public string? CurrentAccountKey { get; set; }

        /// <summary>
        /// 【兼容旧配置】以前只存这一个字段。
        /// 加载时如果 <see cref="Accounts"/> 为空而它有值，会自动迁移进列表。
        /// </summary>
        public Account? SelectedAccount { get; set; }
        public bool VersionIsolation { get; set; } = true;
        public string Language { get; set; } = "en-US";
        public string? LastSelectedVersionId { get; set; }

        public string? BackgroundImagePath { get; set; }
        public double BackgroundOpacity { get; set; } = 0.6;
        public double BlurEffectRadius { get; set; } = 0;

        /// <summary>液态玻璃通透度：0.0 = 磨砂凝实，0.5 = 默认平衡，1.0 = 极致晶透。</summary>
        public double GlassTransparency { get; set; } = 0.5;

        /// <summary>卡片与导航栏跟随光标渲染液态镜面追光（低配机或偏好极简可关闭）。</summary>
        public bool EnableSpecularHighlight { get; set; } = true;

        public int LauncherVisibility { get; set; } = 0;
        public int ProcessPriority { get; set; } = 0;

        public int MaxDownloadThreads { get; set; } = 64;

        /// <summary>启动游戏时自动弹出实时日志窗口（PCL2 风格）。</summary>
        public bool ShowLaunchLog { get; set; } = true;

        /// <summary>首页小组件布局："kind:size,kind:size"，空则用默认布局。</summary>
        public bool HomeWidgetFreeLayout { get; set; }
        public string HomeWidgetLayout { get; set; } = string.Empty;

        /// <summary>首页模式：true = 极简主页，false = 信息主页（小组件）。</summary>
        public bool HomeMinimal { get; set; } = true;

        /// <summary>首页紧凑模式（行高缩小）。</summary>
        public bool HomeCompact { get; set; }

        /// <summary>CurseForge 官方 API Key（用户自备，用于第二个内容源）。</summary>
        public string CurseForgeApiKey { get; set; } = string.Empty;

        public string ModrinthApiBaseUrl { get; set; } = "https://api.modrinth.com/v2/";

        public string GlobalJvmArguments { get; set; } = string.Empty;
        public string GlobalGameArguments { get; set; } = string.Empty;
        public string CustomWindowTitle { get; set; } = string.Empty;

        public List<string> HiddenPageKeys { get; set; } = new List<string>();

        /// <summary>Legacy single-palette setting (kept only to migrate old configs).</summary>
        public string Theme { get; set; } = string.Empty;

        /// <summary>Appearance mode: "dark" or "oled" (see ThemeService).</summary>
        public string ThemeMode { get; set; } = "dark";

        /// <summary>Accent setting: preset key, "#rrggbb" or "system".</summary>
        public string AccentColor { get; set; } = "green";

        // ---- Play statistics (home dashboard) ----
        public int LaunchCount { get; set; } = 0;
        public long TotalPlaySeconds { get; set; } = 0;
        public string? LastLaunchUtc { get; set; }
    }

    public class ConfigService
    {
        private const string ConfigFileName = "config.json";
        private readonly string _configPath;
        private static readonly Lazy<ConfigService> _instance = new(() => new ConfigService(), System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
        public static ConfigService Instance => _instance.Value;

        public AppConfig Settings { get; private set; }

        public ConfigService()
        {
            _configPath = ResolveConfigPath();
            Settings = LoadConfig();

            if (MigrateLegacyTheme(Settings))
            {
                try { SaveConfig(); } catch { }
            }
        }

        /// <summary>
        /// Older versions stored one of several hand-tuned palettes in
        /// <see cref="AppConfig.Theme"/>. Map those onto the mode + accent model
        /// once, then clear the legacy value.
        /// </summary>
        private static bool MigrateLegacyTheme(AppConfig cfg)
        {
            if (string.IsNullOrWhiteSpace(cfg.Theme)) return false;

            string legacy = cfg.Theme.Trim().ToLowerInvariant();
            cfg.ThemeMode = legacy == "oled" ? "oled" : "dark";
            cfg.AccentColor = legacy switch
            {
                "abyss" => "#5B9BF8",
                "aurora" => "violet",
                "frost" => "cyan",
                "lava" => "orange",
                "royal" => "amber",
                "sakura" => "rose",
                "axolotl" => "rose",
                "obsidian" => "#94A3B8",
                _ => "green"
            };
            cfg.Theme = string.Empty;
            return true;
        }

        /// <summary>
        /// Config lives in %APPDATA%\TsuruLauncher so rebuilding / updating the
        /// launcher (which wipes the output folder) never loses user settings.
        /// A config next to the executable is migrated automatically.
        /// </summary>
        private static string ResolveConfigPath()
        {
            string legacyPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ConfigFileName);

            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TsuruLauncher");
                Directory.CreateDirectory(dir);
                string newPath = Path.Combine(dir, ConfigFileName);

                if (!File.Exists(newPath) && File.Exists(legacyPath))
                {
                    try { File.Copy(legacyPath, newPath); } catch { }
                }

                return newPath;
            }
            catch (Exception ex)
            {
                // ⚠⚠ 兜底：%APPDATA% 不可用时会退回到**程序目录旁边**。
                //   这意味着配置（含账号令牌）会落在安装目录里 ——
                //   如果用户把安装目录打包分享，就会连账号一起发出去。
                //   这里留一条醒目的日志，方便排查。
                try
                {
                    TsuruLauncher.Utilities.Logger.LogInfo(
                        "[Config] ⚠ %APPDATA% 不可用，配置将写到程序目录：" + legacyPath +
                        " —— 请勿把该目录打包分享（内含账号令牌）。原因：" + ex.Message);
                }
                catch { }
                return legacyPath;
            }
        }

        private AppConfig LoadConfig()
        {
            // 主配置解析失败就退回 .bak（SaveConfig 每次都会留一份），
            // 再失败才用默认值 —— 不要一坏了就静默重置，那等于把用户设置全清了。
            foreach (var path in new[] { _configPath, _configPath + ".bak" })
            {
                if (!File.Exists(path)) continue;

                try
                {
                    string json = File.ReadAllText(path);
                    var cfg = JsonConvert.DeserializeObject<AppConfig>(json);
                    if (cfg == null) continue;

                    if (!string.Equals(path, _configPath, StringComparison.OrdinalIgnoreCase))
                        TsuruLauncher.Utilities.Logger.LogInfo("[Config] 主配置损坏，已从 .bak 恢复");

                    return cfg;
                }
                catch { }
            }

            return new AppConfig();
        }

        private readonly object _fileWriteLock = new object();

        public void SaveConfig()
        {
            lock (_fileWriteLock)
            {
                try
                {
                    string json = JsonConvert.SerializeObject(Settings, Formatting.Indented);

                    // 先写临时文件 → 原子替换 → 留一份 .bak，并由 _fileWriteLock 杜绝多线程竞态写坏 config.json
                    string tmp = _configPath + ".tmp";
                    File.WriteAllText(tmp, json);

                    if (File.Exists(_configPath))
                    {
                        File.Replace(tmp, _configPath, _configPath + ".bak", ignoreMetadataErrors: true);
                    }
                    else
                    {
                        File.Move(tmp, _configPath);
                    }
                }
                catch (Exception ex)
                {
                    TsuruLauncher.Utilities.Logger.LogError(ex, "ConfigService.SaveConfig");
                }
            }
        }

        private System.Threading.Timer? _debounceTimer;
        private readonly object _debounceLock = new object();
        private volatile bool _hasPendingSave;

        /// <summary>
        /// 线程安全、零 UI 线程阻塞的合并写盘（350ms 静默窗口合并为一次后台原子写盘）。
        /// 无论从 UI 线程还是后台线程池调用都安全；退出前由 <see cref="FlushPendingSave"/> 立即同步落盘。
        /// </summary>
        public void SaveConfigDebounced()
        {
            try
            {
                lock (_debounceLock)
                {
                    _hasPendingSave = true;
                    if (_debounceTimer == null)
                    {
                        _debounceTimer = new System.Threading.Timer(_ =>
                        {
                            bool shouldSave = false;
                            lock (_debounceLock)
                            {
                                if (_hasPendingSave)
                                {
                                    _hasPendingSave = false;
                                    shouldSave = true;
                                }
                            }
                            if (shouldSave) SaveConfig();
                        }, null, 350, System.Threading.Timeout.Infinite);
                    }
                    else
                    {
                        _debounceTimer.Change(350, System.Threading.Timeout.Infinite);
                    }
                }
            }
            catch
            {
                try { SaveConfig(); } catch { }
            }
        }

        /// <summary>把还压着的合并写盘立刻落下去（窗口关闭 / 进程退出前调用）。</summary>
        public void FlushPendingSave()
        {
            bool pending = false;
            lock (_debounceLock)
            {
                _debounceTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
                if (_hasPendingSave)
                {
                    _hasPendingSave = false;
                    pending = true;
                }
            }
            if (pending) SaveConfig();
        }
    }
}