using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.IO.Compression;
using TsuruLauncher.Models;
using TsuruLauncher.Services.Network;
using TsuruLauncher.Utilities;
using Newtonsoft.Json.Linq;

namespace TsuruLauncher.Services
{
    public class LaunchService
    {
        private readonly NotificationService _notificationService;
        private readonly ConfigService _configService;
        private static long _cachedTotalMemoryMb;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private const int SW_MAXIMIZE = 3;

        public LaunchService(NotificationService notificationService, ConfigService configService)
        {
            _notificationService = notificationService;
            _configService = configService;
        }

        public static long GetTotalSystemMemoryMB()
        {
            if (_cachedTotalMemoryMb > 0) return _cachedTotalMemoryMb;
            try
            {
                var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref status) && status.ullTotalPhys > 0)
                {
                    long mb = (long)(status.ullTotalPhys / (1024UL * 1024UL));
                    if (mb >= 512)
                    {
                        _cachedTotalMemoryMb = mb;
                        return mb;
                    }
                }
            }
            catch { }

            _cachedTotalMemoryMb = 8192;
            return 8192;
        }

        /// <summary>实时获取系统总内存、可用内存与已使用内存（MB），供版本设置页三段内存可视化条实时展示。</summary>
        public static (long totalMb, long availableMb, long usedMb) GetSystemMemorySnapshotMB()
        {
            try
            {
                var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref status) && status.ullTotalPhys > 0)
                {
                    long total = (long)(status.ullTotalPhys / (1024UL * 1024UL));
                    long avail = (long)(status.ullAvailPhys / (1024UL * 1024UL));
                    long used = Math.Max(0, total - avail);
                    return (Math.Max(512, total), Math.Max(0, avail), used);
                }
            }
            catch { }

            long fallbackTotal = GetTotalSystemMemoryMB();
            return (fallbackTotal, fallbackTotal / 2, fallbackTotal / 2);
        }

        public async Task<Process?> LaunchGameAsync(
            GameInstance game,
            Account account,
            int globalMaxRamMb,
            string globalJavaPath,
            Action<string>? statusCallback = null,
            Action<int>? progressCallback = null,
            string? quickPlayServer = null)
        {
            if (string.IsNullOrEmpty(account.Username) || string.IsNullOrEmpty(account.Uuid) || string.IsNullOrEmpty(account.AccessToken))
            {
                throw new ArgumentException("Invalid Account: Username, UUID, or Access Token is missing.");
            }

            // 提前 10 分钟静默刷新临期微软令牌并落盘，避免进服后会话中途过期
            if (account.Type == AccountType.Microsoft &&
                account.ExpiryTime > 0 &&
                DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 600 >= account.ExpiryTime)
            {
                statusCallback?.Invoke("刷新微软账号令牌...");
                try
                {
                    var authService = new AuthenticationService();
                    await authService.RefreshSessionAsync(account);
                    _configService.SaveConfigDebounced();
                }
                catch (Exception ex)
                {
                    var refreshMsg = $"微软账号登录已过期且刷新失败: {ex.Message}";
                    _notificationService.Show("启动失败", refreshMsg, NotificationType.Error);
                    throw new Exception(refreshMsg);
                }
            }

            // 外置登录（Yggdrasil）：校验 / 刷新令牌，并准备 authlib-injector
            if (account.Type == AccountType.Yggdrasil && !string.IsNullOrEmpty(account.YggdrasilServer))
            {
                statusCallback?.Invoke("校验外置登录令牌...");
                try
                {
                    var yggdrasil = new YggdrasilAuthService();
                    if (!await yggdrasil.ValidateAsync(account))
                    {
                        if (!await yggdrasil.RefreshAsync(account))
                            throw new Exception("令牌已失效，请在设置里重新登录外置账号。");
                        _configService.SaveConfigDebounced();
                        statusCallback?.Invoke("外置登录令牌已刷新");
                    }
                }
                catch (Exception ex)
                {
                    string yggMsg = "外置登录校验失败: " + ex.Message;
                    _notificationService.Show("启动失败", yggMsg, NotificationType.Error);
                    throw new Exception(yggMsg);
                }

                statusCallback?.Invoke("准备外置登录支持...");
                if (!File.Exists(AuthlibInjectorService.JarPath))
                    await AuthlibInjectorService.EnsureAsync(s => statusCallback?.Invoke(s));
            }

            if (game.DisableFileVerify)
            {
                statusCallback?.Invoke("已跳过启动前文件校验...");
            }
            else
            {
                statusCallback?.Invoke("校验资源文件...");
                await ValidateAndRepairAsync(game, statusCallback);
            }

            int minRamMb, maxRamMb;
            ResolveMemorySettings(game, globalMaxRamMb, out minRamMb, out maxRamMb);

            string javaPath = (game.UseCustomJava && !string.IsNullOrWhiteSpace(game.CustomJavaPath))
                ? game.CustomJavaPath
                : (!game.UseGlobalSettings && !string.IsNullOrWhiteSpace(game.CustomJavaPath) ? game.CustomJavaPath : globalJavaPath);
            if (string.IsNullOrEmpty(javaPath)) javaPath = globalJavaPath;
            if (string.IsNullOrEmpty(javaPath)) throw new ArgumentException("Java path is missing!");

            statusCallback?.Invoke("检查 Java 环境...");
            var javaService = new JavaService();

            if (!File.Exists(javaPath))
            {
                var msg = $"Java 路径不存在: {javaPath}";
                _notificationService.Show("启动失败", msg, NotificationType.Error);
                throw new Exception(msg);
            }

            JavaInstallation? javaInfo = null;
            try
            {
                javaInfo = javaService.GetJavaInfo(javaPath);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "GetJavaInfo");
            }
            int majorVer = javaInfo != null ? javaService.GetMajorVersion(javaInfo.Version) : 0;

            if (!game.IgnoreJavaCompatibility && (javaInfo == null || (game.RequiredJavaVersion > 0 && majorVer < game.RequiredJavaVersion)))
            {
                var bestJava = javaService.AutoDetectBestJava(game.RequiredJavaVersion);
                if (!string.IsNullOrEmpty(bestJava))
                {
                    javaPath = bestJava;
                    try
                    {
                        var switchedInfo = javaService.GetJavaInfo(javaPath);
                        if (switchedInfo != null) majorVer = javaService.GetMajorVersion(switchedInfo.Version);
                    }
                    catch { }
                    _notificationService.Show("Java 自动切换", $"已自动切换至适配 Java", NotificationType.Info);
                }
                else
                {
                    var msg = $"游戏需要 Java {game.RequiredJavaVersion}+，但未找到可用版本。";
                    _notificationService.Show("启动失败", msg, NotificationType.Error);
                    throw new Exception(msg);
                }
            }

            string librariesPath = Path.Combine(game.RootPath, "libraries");
            string assetsPath = Path.Combine(game.RootPath, "assets");
            string nativesPath = Path.Combine(game.GameDir, "natives");
            string logFile = Path.Combine(game.GameDir, "gemini_launch_log.txt");

            // 带锁缓冲日志写入：替代每行 File.AppendAllText（防止游戏高频 stdout 阻塞磁盘 I/O）
            var logLock = new object();
            StreamWriter? logWriter = null;
            try
            {
                logWriter = new StreamWriter(logFile, append: false, new UTF8Encoding(false)) { AutoFlush = false };
                logWriter.WriteLine($"--- Launch Log {DateTime.Now} ---");
                logWriter.Flush();
            }
            catch { }

            long lastFlushTick = Environment.TickCount64;
            void Log(string m)
            {
                Logger.LogDebug(m);
                lock (logLock)
                {
                    if (logWriter != null)
                    {
                        try
                        {
                            logWriter.WriteLine(m);
                            long now = Environment.TickCount64;
                            if (now - lastFlushTick >= 350)
                            {
                                logWriter.Flush();
                                lastFlushTick = now;
                            }
                        }
                        catch { }
                    }
                }
                LaunchLogHub.Append(m);
            }

            void CloseLogWriter()
            {
                lock (logLock)
                {
                    if (logWriter != null)
                    {
                        try { logWriter.Flush(); logWriter.Dispose(); } catch { }
                        logWriter = null;
                    }
                }
            }

            Log($"[Config] MinRAM={minRamMb}M MaxRAM={maxRamMb}M Java={javaPath}");

            statusCallback?.Invoke("解压运行库...");
            ExtractNatives(game, librariesPath, nativesPath, Log);

            string classpath = BuildClasspath(game, librariesPath, Log);

            statusCallback?.Invoke("构建启动参数...");
            var sbArgs = new StringBuilder();

            BuildJvmArguments(sbArgs, game, account, assetsPath, nativesPath, logFile,
                minRamMb, maxRamMb, majorVer, classpath, Log);

            BuildGameArguments(sbArgs, game, account, assetsPath, classpath, quickPlayServer, Log);

            statusCallback?.Invoke("启动游戏进程...");
            string? preCmd = (game.UseCustomHooks || !string.IsNullOrWhiteSpace(game.PreLaunchCommand)) ? game.PreLaunchCommand : null;
            int hookTimeoutSec = Math.Clamp(game.LaunchTimeoutSeconds > 0 ? game.LaunchTimeoutSeconds : 60, 10, 600);
            Process? process = StartGameProcess(javaPath, sbArgs.ToString().Trim(), game.GameDir, nativesPath, Log,
                preCmd, hookTimeoutSec, game.CustomEnvVars);
            if (process == null)
            {
                CloseLogWriter();
                return null;
            }

            WireProcessOutput(process, Log, CloseLogWriter);

            // 实例勾选「最大化窗口」且未启用全屏时，等待主窗口句柄出现后自动最大化
            if (game.CustomWindowSettings && game.CustomMaximizeWindow && !game.CustomFullscreen)
            {
                _ = MaximizeGameWindowWhenReadyAsync(process, Log);
            }

            return process;
        }

        private static async Task MaximizeGameWindowWhenReadyAsync(Process process, Action<string> Log)
        {
            try
            {
                for (int i = 0; i < 60; i++)
                {
                    if (process.HasExited) return;
                    process.Refresh();
                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        ShowWindow(process.MainWindowHandle, SW_MAXIMIZE);
                        Log("[Display] 已最大化 Minecraft 窗口");
                        return;
                    }
                    await Task.Delay(400).ConfigureAwait(false);
                }
            }
            catch { }
        }

        private void ResolveMemorySettings(GameInstance game, int globalMaxRam, out int minRam, out int maxRam)
        {
            if (!game.UseGlobalSettings)
            {
                maxRam = game.CustomMemoryMb > 0 ? game.CustomMemoryMb : 2048;
                minRam = game.CustomMinMemoryMb > 0 ? game.CustomMinMemoryMb : Math.Min(512, maxRam / 4);
            }
            else
            {
                maxRam = globalMaxRam > 0 ? globalMaxRam : 4096;
                minRam = _configService.Settings.MinRam > 0 ? _configService.Settings.MinRam : 512;

                // 仅在启用全局设置时才应用全局自动内存，绝不覆盖用户给单个版本单独指定的 CustomMemoryMb
                if (_configService.Settings.AutoDetectMemory)
                {
                    long totalMem = GetTotalSystemMemoryMB();
                    long recommended = totalMem * 50 / 100;
                    recommended = Math.Max(1024, Math.Min(recommended, totalMem - 1024));
                    if (maxRam > recommended || maxRam <= 0)
                        maxRam = (int)Math.Max(2048, recommended);
                    minRam = Math.Min(minRam, maxRam / 3);
                }
            }

            // Clamp max first, then clamp min against the FINAL max so -Xms can never exceed -Xmx
            int systemMemoryMb = Math.Max(512, (int)GetTotalSystemMemoryMB());
            maxRam = Math.Clamp(maxRam, 512, systemMemoryMb);
            minRam = Math.Clamp(minRam, 256, maxRam);
        }

        private void ExtractNatives(GameInstance game, string librariesPath, string nativesPath, Action<string> Log)
        {
            var nativeJars = new System.Collections.Generic.List<(string name, string fullPath)>();
            foreach (var lib in game.Libraries)
            {
                string fullPath = Path.Combine(librariesPath, lib.Path.Replace('/', Path.DirectorySeparatorChar));
                bool isNative = lib.Name.Contains("natives-windows") || lib.Path.Contains("natives-windows");
                if (isNative && File.Exists(fullPath))
                    nativeJars.Add((lib.Name, fullPath));
            }

            // 计算本地库指纹：文件集合、大小与修改时间完全一致且 natives 目录已有解压产物则直接复用，跳过删除重解压
            string fingerprintFile = Path.Combine(nativesPath, ".tsuru-natives.fp");
            string fingerprint = ComputeNativesFingerprint(nativeJars);
            if (Directory.Exists(nativesPath) && File.Exists(fingerprintFile))
            {
                try
                {
                    string existing = File.ReadAllText(fingerprintFile).Trim();
                    bool hasBinaries = nativeJars.Count == 0 ||
                                       Directory.EnumerateFiles(nativesPath, "*.dll", SearchOption.TopDirectoryOnly).Any();
                    if (string.Equals(existing, fingerprint, StringComparison.Ordinal) && hasBinaries)
                    {
                        Log($"[Native] 命中缓存指纹，跳过重复解压 ({nativeJars.Count} libs)");
                        return;
                    }
                }
                catch { }
            }

            if (Directory.Exists(nativesPath))
                try { Directory.Delete(nativesPath, true); } catch { }
            Directory.CreateDirectory(nativesPath);

            string fullNativesRoot = Path.GetFullPath(nativesPath);
            if (!fullNativesRoot.EndsWith(Path.DirectorySeparatorChar))
                fullNativesRoot += Path.DirectorySeparatorChar;

            foreach (var (libName, fullPath) in nativeJars)
            {
                try
                {
                    using (var archive = ZipFile.OpenRead(fullPath))
                    {
                        foreach (var entry in archive.Entries)
                        {
                            if ((entry.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                                 entry.FullName.EndsWith(".so", StringComparison.OrdinalIgnoreCase) ||
                                 entry.FullName.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
                                && !entry.FullName.Contains("META-INF", StringComparison.OrdinalIgnoreCase))
                            {
                                string safeFileName = Path.GetFileName(entry.Name);
                                if (string.IsNullOrEmpty(safeFileName)) continue;
                                string destFile = Path.GetFullPath(Path.Combine(nativesPath, safeFileName));
                                if (!destFile.StartsWith(fullNativesRoot, StringComparison.OrdinalIgnoreCase))
                                    continue; // 防 Zip Slip 路径穿越
                                entry.ExtractToFile(destFile, true);
                            }
                        }
                    }
                    Log($"[Native] OK: {libName}");
                }
                catch (Exception ex) { Log($"[Native] FAIL {libName}: {ex.Message}"); }
            }

            try { File.WriteAllText(fingerprintFile, fingerprint); } catch { }
        }

        private static string ComputeNativesFingerprint(System.Collections.Generic.List<(string name, string fullPath)> nativeJars)
        {
            var sb = new StringBuilder();
            foreach (var (_, path) in nativeJars.OrderBy(x => x.fullPath, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var fi = new FileInfo(path);
                    sb.Append(path.ToLowerInvariant()).Append('|').Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('\n');
                }
                catch { }
            }
            byte[] hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
            return Convert.ToHexString(hash);
        }

        private string BuildClasspath(GameInstance game, string librariesPath, Action<string> Log)
        {
            var sbCp = new StringBuilder();
            int count = 0;
            foreach (var lib in game.Libraries)
            {
                string fullPath = Path.Combine(librariesPath, lib.Path.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullPath))
                {
                    sbCp.Append(fullPath).Append(Path.PathSeparator);
                    count++;
                }
                else
                {
                    Log($"[Lib] Missing: {lib.Name}");
                }
            }
            string clientJar = Path.Combine(game.RootPath, "versions", game.Id, $"{game.Id}.jar");
            if (!File.Exists(clientJar))
                Log($"[Lib] Missing client jar: {clientJar}");
            sbCp.Append(clientJar);
            Log($"[Classpath] {count} libs + client jar");
            return sbCp.ToString();
        }

        private void BuildJvmArguments(StringBuilder sbArgs, GameInstance game, Account account,
            string assetsPath, string nativesPath, string logFile,
            int minRamMb, int maxRamMb, int javaMajorVersion, string classpath, Action<string> Log)
        {
            sbArgs.Append($"-Xms{minRamMb}M ");
            sbArgs.Append($"-Xmx{maxRamMb}M ");

            if (_configService.Settings.UseGenerationalZgc && javaMajorVersion >= 21)
            {
                sbArgs.Append("-XX:+UseZGC ");
                sbArgs.Append("-XX:+ZGenerational ");
                Log($"[GC] Java {javaMajorVersion} 启用分代 ZGC (-XX:+UseZGC -XX:+ZGenerational)");
            }
            else
            {
                sbArgs.Append("-XX:+UseG1GC ");
                sbArgs.Append("-XX:MaxGCPauseMillis=200 ");
                sbArgs.Append("-XX:+UnlockExperimentalVMOptions ");
                sbArgs.Append("-XX:G1NewSizePercent=20 ");
                sbArgs.Append("-XX:G1ReservePercent=20 ");
            }

            sbArgs.Append($"-Djava.library.path=\"{nativesPath}\" ");
            sbArgs.Append($"-Dorg.lwjgl.librarypath=\"{nativesPath}\" ");

            // 外置登录：把 authlib-injector 作为 javaagent 注入，原版客户端即可登录皮肤站账号
            if (account.Type == AccountType.Yggdrasil && !string.IsNullOrEmpty(account.YggdrasilServer))
            {
                string injector = AuthlibInjectorService.JarPath;
                if (File.Exists(injector))
                {
                    sbArgs.Append(YggdrasilAuthService.BuildAuthlibArguments(injector, account.YggdrasilServer));
                    Log("[Yggdrasil] 已注入 authlib-injector -> " + account.YggdrasilServer);
                }
                else
                {
                    Log("[Yggdrasil] 警告：缺少 authlib-injector，游戏内可能无法登录外置账号");
                }
            }

            if (_configService.Settings.WindowWidth > 0 && _configService.Settings.WindowHeight > 0)
            {
                sbArgs.Append($"-Dminecraft.launcher.width={_configService.Settings.WindowWidth} ");
                sbArgs.Append($"-Dminecraft.launcher.height={_configService.Settings.WindowHeight} ");
            }
            if (!string.IsNullOrEmpty(_configService.Settings.CustomWindowTitle))
            {
                string title = _configService.Settings.CustomWindowTitle;
                if (title.Contains(" ")) title = $"\"{title}\"";
                sbArgs.Append($"-Dminecraft.launcher.title={title} ");
            }

            if (!string.IsNullOrEmpty(_configService.Settings.GlobalJvmArguments))
                sbArgs.Append(_configService.Settings.GlobalJvmArguments).Append(" ");

            // Per-version JVM arguments
            if ((game.UseCustomJvmArgs || !game.UseGlobalSettings) && !string.IsNullOrEmpty(game.CustomJvmArgs))
                sbArgs.Append(ReplacePlaceholders(game.CustomJvmArgs, game, account, assetsPath, classpath)).Append(" ");

            if (game.LogConfig != null && !string.IsNullOrEmpty(game.LogConfig.Argument))
            {
                string logConfigPath = Path.Combine(assetsPath, "log_configs", game.LogConfig.File.Id);
                if (File.Exists(logConfigPath))
                {
                    string logArg = game.LogConfig.Argument.Replace("${path}", logConfigPath);
                    sbArgs.Append(logArg).Append(" ");
                    Log($"[Log4j] {logArg}");
                }
            }

            foreach (var arg in game.JvmArguments)
            {
                string val = ReplacePlaceholders(arg.Value, game, account, assetsPath, classpath);
                sbArgs.Append(val).Append(" ");
            }

            string builtArgs = sbArgs.ToString();
            bool hasClasspathFlag = builtArgs.Contains(" -cp ", StringComparison.Ordinal) ||
                                    builtArgs.StartsWith("-cp ", StringComparison.Ordinal) ||
                                    builtArgs.Contains(" -classpath ", StringComparison.Ordinal) ||
                                    builtArgs.StartsWith("-classpath ", StringComparison.Ordinal);
            if (game.JvmArguments.Count == 0 || !hasClasspathFlag)
                sbArgs.Append($"-cp \"{classpath}\" ");

            sbArgs.Append(game.MainClass).Append(" ");
        }

        private void BuildGameArguments(StringBuilder sbArgs, GameInstance game, Account account,
            string assetsPath, string classpath, string? quickPlayServer, Action<string> Log)
        {
            if (!string.IsNullOrEmpty(game.MinecraftArguments))
            {
                string args = ReplacePlaceholders(game.MinecraftArguments, game, account, assetsPath, classpath);
                sbArgs.Append(args).Append(' ');
            }
            else
            {
                foreach (var arg in game.GameArguments)
                {
                    string val = ReplacePlaceholders(arg.Value, game, account, assetsPath, classpath);
                    sbArgs.Append(val).Append(' ');
                }
            }

            // 优先应用实例级自定义窗口设置，否则回退全局窗口设置
            string currentArgs = sbArgs.ToString();
            int winW = game.CustomWindowSettings ? game.CustomWindowWidth : _configService.Settings.WindowWidth;
            int winH = game.CustomWindowSettings ? game.CustomWindowHeight : _configService.Settings.WindowHeight;
            bool fullscreen = game.CustomWindowSettings ? game.CustomFullscreen : _configService.Settings.Fullscreen;
            if (winW > 0 && winH > 0 && (game.CustomWindowSettings || winW != 854 || winH != 480))
            {
                if (!currentArgs.Contains("--width", StringComparison.Ordinal))
                {
                    sbArgs.Append($"--width {winW} --height {winH} ");
                    Log($"[Display] resolution = {winW}x{winH} (instance={game.CustomWindowSettings})");
                }
            }
            if (fullscreen && !currentArgs.Contains("--fullscreen", StringComparison.Ordinal))
            {
                sbArgs.Append("--fullscreen ");
                Log($"[Display] fullscreen = true (instance={game.CustomWindowSettings})");
            }

            // 一键直连服务器（1.20+ 走 --quickPlayMultiplayer，旧版走 --server --port）
            if (!string.IsNullOrWhiteSpace(quickPlayServer))
            {
                string trimmed = quickPlayServer.Trim();
                bool modernQuickPlay = IsModernQuickPlayVersion(game.Id);
                if (modernQuickPlay)
                {
                    sbArgs.Append($"--quickPlayMultiplayer \"{trimmed}\" ");
                }
                else
                {
                    string host = trimmed;
                    string port = "25565";
                    int colon = trimmed.LastIndexOf(':');
                    if (colon > 0 && colon + 1 < trimmed.Length && int.TryParse(trimmed[(colon + 1)..], out _))
                    {
                        host = trimmed[..colon];
                        port = trimmed[(colon + 1)..];
                    }
                    sbArgs.Append($"--server \"{host}\" --port {port} ");
                }
                Log($"[QuickPlay] server = {trimmed} (modern={modernQuickPlay})");
            }

            // ── 版本设置页里配的项（以前只保存不生效，甚至根本不保存）──────
            // 窗口标题 → --title "..."（空 = 跟随游戏默认）
            if (!string.IsNullOrEmpty(game.WindowTitle))
            {
                string t = game.WindowTitle.Contains(' ') ? $"\"{game.WindowTitle}\"" : game.WindowTitle;
                sbArgs.Append("--title ").Append(t).Append(' ');
                Log($"[Version] window title = {game.WindowTitle}");
            }

            // 附加游戏参数
            if (!string.IsNullOrEmpty(game.GameArgs))
            {
                sbArgs.Append(game.GameArgs).Append(' ');
                Log($"[Version] extra game args = {game.GameArgs}");
            }

            if (!string.IsNullOrEmpty(_configService.Settings.GlobalGameArguments))
                sbArgs.Append(_configService.Settings.GlobalGameArguments).Append(" ");
        }

        private static bool IsModernQuickPlayVersion(string versionId)
        {
            if (string.IsNullOrWhiteSpace(versionId)) return true;
            var m = System.Text.RegularExpressions.Regex.Match(versionId, @"\b(\d+)\.(\d+)");
            if (!m.Success) return true;
            if (!int.TryParse(m.Groups[1].Value, out int major) || !int.TryParse(m.Groups[2].Value, out int minor))
                return true;
            // Minecraft 1.20+ 或新年度版本号（如 26.x）均支持 --quickPlayMultiplayer
            return major >= 2 || (major == 1 && minor >= 20);
        }

        private Process? StartGameProcess(string javaPath, string arguments, string workingDir, string nativesPath, Action<string> Log,
            string? preLaunchCommand = null, int hookTimeoutSeconds = 60, string? customEnvVars = null)
        {
            if (!string.IsNullOrWhiteSpace(preLaunchCommand))
            {
                try
                {
                    Log($"[PreLaunch] {preLaunchCommand}");
                    using var pre = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + preLaunchCommand)
                    {
                        WorkingDirectory = workingDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    });
                    if (pre != null)
                    {
                        var outTask = pre.StandardOutput.ReadToEndAsync();
                        var errTask = pre.StandardError.ReadToEndAsync();
                        if (!pre.WaitForExit(hookTimeoutSeconds * 1000))
                        {
                            Log($"[PreLaunch] 超时 {hookTimeoutSeconds}s，已终止并继续启动");
                            try { pre.Kill(true); } catch { }
                        }
                        string stdout = outTask.Wait(1000) ? outTask.Result : string.Empty;
                        string stderr = errTask.Wait(1000) ? errTask.Result : string.Empty;
                        if (!string.IsNullOrWhiteSpace(stdout)) Log("[PreLaunch][OUT] " + stdout.Trim());
                        if (!string.IsNullOrWhiteSpace(stderr)) Log("[PreLaunch][ERR] " + stderr.Trim());
                    }
                }
                catch (Exception ex)
                {
                    Log("[PreLaunch][ERROR] " + ex.Message);
                }
            }

            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            if (!string.IsNullOrWhiteSpace(customEnvVars))
            {
                foreach (var entry in customEnvVars.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = entry.IndexOf('=');
                    if (eq > 0 && eq < entry.Length - 1)
                    {
                        string k = entry[..eq].Trim();
                        string v = entry[(eq + 1)..].Trim();
                        if (!string.IsNullOrEmpty(k))
                        {
                            psi.EnvironmentVariables[k] = v;
                            Log($"[Env] {k}={v}");
                        }
                    }
                }
            }

            try
            {
                var currentPath = psi.EnvironmentVariables["PATH"] ?? Environment.GetEnvironmentVariable("PATH") ?? "";
                if (!currentPath.Split(Path.PathSeparator).Any(p => string.Equals(p, nativesPath, StringComparison.OrdinalIgnoreCase)))
                    psi.EnvironmentVariables["PATH"] = nativesPath + Path.PathSeparator + currentPath;
            }
            catch { }

            // 脱敏敏感访问令牌后再写入日志与调试命令文件，杜绝明文 JWT 落盘泄露
            var safeCmd = RedactSensitiveLaunchArgs($"\"{psi.FileName}\" {psi.Arguments}");
            Log($"[CMD] {safeCmd}");
            try { File.WriteAllText(Path.Combine(workingDir, "debug_launch_cmd.txt"), safeCmd); } catch { }

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

            if (!process.Start())
            {
                Log("[ERROR] process.Start() returned false");
                _notificationService.Show("启动失败", "无法启动 Java 进程", NotificationType.Error);
                return null;
            }

            switch (_configService.Settings.ProcessPriority)
            {
                case 1: process.PriorityClass = ProcessPriorityClass.AboveNormal; break;
                case 2: process.PriorityClass = ProcessPriorityClass.High; break;
            }

            return process;
        }

        private void WireProcessOutput(Process process, Action<string> Log, Action onClosed)
        {
            process.OutputDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data)) Log($"[OUT] {e.Data}");
            };
            process.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data)) Log($"[ERR] {e.Data}");
            };
            process.Exited += (s, e) =>
            {
                try { Log($"[EXIT] Code={process.ExitCode}"); } catch { }
                onClosed();
            };

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        #region Placeholder Replacement

        private static string RedactSensitiveLaunchArgs(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return cmd;
            return System.Text.RegularExpressions.Regex.Replace(
                cmd,
                @"(--accessToken\s+)(?:""[^""]*""|\S+)",
                "$1[REDACTED]",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        // Quote values that may contain spaces so they survive command-line parsing.
        // (Templates in version JSONs never wrap these placeholders in quotes themselves.)
        private static string QuoteIfNeeded(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf(' ') < 0) return value;
            return $"\"{value}\"";
        }

        private string ReplacePlaceholders(string template, GameInstance game, Account account, string assetsPath, string classpath)
        {
            string result = template;

            result = result.Replace("${auth_player_name}", QuoteIfNeeded(account.Username ?? "Player"));
            result = result.Replace("${auth_uuid}", account.Uuid ?? "");
            result = result.Replace("${auth_access_token}", account.AccessToken ?? "");
            string userType = account.Type == AccountType.Microsoft ? "msa" : "mojang";
            result = result.Replace("${user_type}", userType);
            result = result.Replace("${version_name}", QuoteIfNeeded(game.Id));
            result = result.Replace("${version_type}", game.Type);
            result = result.Replace("${game_directory}", QuoteIfNeeded(game.GameDir));
            result = result.Replace("${assets_root}", QuoteIfNeeded(assetsPath));
            result = result.Replace("${assets_index_name}", game.AssetIndexId);
            result = result.Replace("${user_properties}", "{}");
            // Launcher-only placeholders (never part of the game command line):
            // leaving them literal makes the game receive "${clientid}" etc.
            result = result.Replace("${clientid}", "");
            result = result.Replace("${auth_xuid}", "");
            result = result.Replace("${auth_session}", account.AccessToken ?? "");
            result = result.Replace("${quickPlayPath}", "");
            result = result.Replace("${quickPlaySingleplayer}", "");
            result = result.Replace("${quickPlayMultiplayer}", "");
            result = result.Replace("${quickPlayRealms}", "");
            int effectiveW = game.CustomWindowSettings && game.CustomWindowWidth > 0 ? game.CustomWindowWidth : _configService.Settings.WindowWidth;
            int effectiveH = game.CustomWindowSettings && game.CustomWindowHeight > 0 ? game.CustomWindowHeight : _configService.Settings.WindowHeight;
            result = result.Replace("${resolution_width}", effectiveW.ToString());
            result = result.Replace("${resolution_height}", effectiveH.ToString());

            if (!string.IsNullOrEmpty(classpath))
                result = result.Replace("${classpath}", QuoteIfNeeded(classpath));

            result = result.Replace("${natives_directory}", QuoteIfNeeded(Path.Combine(game.GameDir, "natives")));

            return result;
        }

        #endregion

        #region Validate & Repair

        private async Task ValidateAndRepairAsync(GameInstance game, Action<string>? statusCallback)
        {
            string librariesPath = Path.Combine(game.RootPath, "libraries");
            var requests = new List<DownloadRequest>();
            var downloadService = new DownloadService();

            foreach (var lib in game.Libraries)
            {
                if (string.IsNullOrWhiteSpace(lib.Url) || string.IsNullOrWhiteSpace(lib.Checksum)) continue;

                string fullPath = Path.Combine(librariesPath, lib.Path.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullPath))
                {
                    try
                    {
                        string sha1 = await ComputeSha1Async(fullPath);
                        if (sha1.Equals(lib.Checksum, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    catch { }
                }

                if (!string.IsNullOrEmpty(lib.Url))
                {
                    requests.Add(new DownloadRequest(lib.Url, fullPath, lib.Checksum));
                }
            }

            string clientJar = Path.Combine(game.RootPath, "versions", game.Id, $"{game.Id}.jar");
            bool clientJarExists = File.Exists(clientJar);
            if (!clientJarExists && !string.IsNullOrEmpty(game.ClientJarUrl))
            {
                requests.Add(new DownloadRequest(game.ClientJarUrl, clientJar, game.ClientJarSha1));
            }

            if (game.LogConfig != null && !string.IsNullOrEmpty(game.LogConfig.File.Url))
            {
                string logConfigPath = Path.Combine(game.RootPath, "assets", "log_configs", game.LogConfig.File.Id);
                if (!File.Exists(logConfigPath) || new FileInfo(logConfigPath).Length != game.LogConfig.File.Size)
                {
                    requests.Add(new DownloadRequest(game.LogConfig.File.Url, logConfigPath, game.LogConfig.File.Sha1));
                }
            }

            if (requests.Count > 0)
            {
                statusCallback?.Invoke($"下载 {requests.Count} 个缺失资源...");
                _notificationService.Show("资源检查", $"检测到 {requests.Count} 个缺失文件", NotificationType.Info);
                try
                {
                    var progress = new Progress<double>(p => { });
                    await downloadService.DownloadBatchAsync(requests, progress);
                    _notificationService.Show("资源检查", "所有资源已下载完成", NotificationType.Success);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Download failed");
                    _notificationService.Show("下载失败", ex.Message, NotificationType.Error);
                }
            }
        }

        private static async Task<string> ComputeSha1Async(string filePath)
        {
            using (var stream = System.IO.File.OpenRead(filePath))
            using (var sha = System.Security.Cryptography.SHA1.Create())
            {
                byte[] hash = await sha.ComputeHashAsync(stream);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        #endregion
    }
}