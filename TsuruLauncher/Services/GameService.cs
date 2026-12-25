using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TsuruLauncher.Models;

namespace TsuruLauncher.Services
{
    public class GameService
    {
        /// <summary>
        /// 每个游戏版本的 JVM / 内存配置文件名。
        /// v2.0 起由 <c>lyzl_profile.json</c> 改名为 <c>tsuru_profile.json</c>
        /// （项目从 LYZL 改名为 Tsuru Launcher）。
        /// </summary>
        public const string ProfileFileName = "tsuru_profile.json";

        /// <summary>v1.x 时代的旧文件名，仅用于兼容读取。</summary>
        public const string LegacyProfileFileName = "lyzl_profile.json";

        /// <summary>
        /// 解析某个游戏版本的配置文件路径：优先用新名字；只有当新文件不存在、
        /// 而旧文件还在时，才返回旧路径 —— 保证老用户（目录里还留着
        /// lyzl_profile.json）的 JVM / 内存设置不会因为改名而丢失。
        /// 下次保存时会写到新文件名并删掉旧文件（见 <see cref="SaveVersionConfig"/>）。
        /// </summary>
        public static string ResolveProfilePath(string gameDir)
        {
            string newPath = Path.Combine(gameDir, ProfileFileName);
            if (File.Exists(newPath)) return newPath;
            string legacyPath = Path.Combine(gameDir, LegacyProfileFileName);
            if (File.Exists(legacyPath)) return legacyPath;
            return newPath;   // 两个都没有 → 用新名字（保存时创建）
        }

        private readonly ConfigService _configService;

        public GameService(ConfigService configService)
        {
            _configService = configService;
        }

        public List<GameInstance> ScanVersions(string dotMinecraftPath, bool isIsolationEnabled)
        {
            var versionsDir = Path.Combine(dotMinecraftPath, "versions");

            if (!Directory.Exists(versionsDir))
                return new List<GameInstance>();

            var directories = Directory.GetDirectories(versionsDir);
            var results = new List<GameInstance>();

            foreach (var dir in directories)
            {
                var dirName = new DirectoryInfo(dir).Name;
                if (File.Exists(Path.Combine(dir, "" + TsuruLauncher.Services.Network.DownloadManagerService.InstallMarkerName))) continue;   // 半安装目录

                var jsonPath = Path.Combine(dir, $"{dirName}.json");

                if (File.Exists(jsonPath))
                {
                    try
                    {
                        var instance = ParseVersionJson(jsonPath, dotMinecraftPath, isIsolationEnabled);
                        if (instance != null)
                        {
                            results.Add(instance);
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            return results;
        }

        public GameInstance? ParseVersionJson(string jsonPath, string dotMinecraftPath, bool isIsolationEnabled)
            => ParseVersionJsonInternal(jsonPath, dotMinecraftPath, isIsolationEnabled, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        private GameInstance? ParseVersionJsonInternal(string jsonPath, string dotMinecraftPath, bool isIsolationEnabled, HashSet<string> visited)
        {
            try
            {
                string fullJsonPath = Path.GetFullPath(jsonPath);
                if (!visited.Add(fullJsonPath))
                {
                    // 检测到环形 inheritsFrom（防止无限递归 StackOverflowException）
                    return null;
                }

                string jsonContent = File.ReadAllText(jsonPath);
                JObject json = JObject.Parse(jsonContent);

                string id = json["id"]?.ToString() ?? "";
                string? versionDir = Path.GetDirectoryName(jsonPath);
                if (string.IsNullOrEmpty(versionDir)) return null;

                // Parse Downloads (Client)
                string clientJarUrl = "";
                string clientJarSha1 = "";
                long clientJarSize = 0;

                var downloads = json["downloads"];
                if (downloads != null)
                {
                    var client = downloads["client"];
                    if (client != null)
                    {
                        clientJarUrl = client["url"]?.ToString() ?? "";
                        clientJarSha1 = client["sha1"]?.ToString() ?? "";
                        clientJarSize = (long)(client["size"] ?? 0);
                    }
                }

                // Handle Inheritance (Recursion with cycle guard)
                GameInstance instance;
                if (json.ContainsKey("inheritsFrom"))
                {
                    string parentId = json["inheritsFrom"]?.ToString() ?? "";
                    string parentDir = Path.Combine(dotMinecraftPath, "versions", parentId);
                    string parentJson = Path.Combine(parentDir, $"{parentId}.json");
                    
                    if (!string.IsNullOrEmpty(parentId) && File.Exists(parentJson))
                    {
                        instance = ParseVersionJsonInternal(parentJson, dotMinecraftPath, isIsolationEnabled, visited) ?? new GameInstance();
                        instance.Id = id;
                        bool isIsolated = isIsolationEnabled || 
                                          Directory.Exists(Path.Combine(versionDir, "mods")) || 
                                          File.Exists(Path.Combine(versionDir, "options.txt"));
                        instance.GameDir = isIsolated ? versionDir : dotMinecraftPath;
                    }
                    else
                    {
                        instance = new GameInstance { Id = id, RootPath = dotMinecraftPath };
                    }
                }
                else
                {
                    // Base version
                    bool isIsolated = isIsolationEnabled || 
                                      Directory.Exists(Path.Combine(versionDir, "mods")) || 
                                      File.Exists(Path.Combine(versionDir, "options.txt"));

                    instance = new GameInstance
                    {
                        Id = id,
                        RootPath = dotMinecraftPath,
                        GameDir = isIsolated ? versionDir : dotMinecraftPath,
                        Type = json["type"]?.ToString() ?? "release"
                    };
                }

                // Assign parsed downloads
                if (!string.IsNullOrEmpty(clientJarUrl))
                {
                    instance.ClientJarUrl = clientJarUrl;
                    instance.ClientJarSha1 = clientJarSha1;
                    instance.FileSize = clientJarSize;
                }

                // Merge/Overwrite properties from current JSON
                // MainClass: Child overrides parent
                if (json["mainClass"] != null) instance.MainClass = json["mainClass"]?.ToString() ?? "";
                if (json["minecraftArguments"] != null) instance.MinecraftArguments = json["minecraftArguments"]?.ToString() ?? "";
                
                // Assets: Child overrides parent (usually)
                if (json["assetIndex"] != null) instance.AssetIndexId = json["assetIndex"]?["id"]?.ToString() ?? "legacy";
                
                int defaultJava = EstimateJavaVersion(id);

                // 优先取当前 JSON 显式声明的 javaVersion；若子版本（如 Fabric）省略了该字段，
                // 保留从父版本继承来的 RequiredJavaVersion，切勿用猜测值覆盖父版本的正确值！
                if (json["javaVersion"]?["majorVersion"] != null)
                {
                    instance.RequiredJavaVersion = json["javaVersion"]!["majorVersion"]!.ToObject<int>();
                }
                else if (instance.RequiredJavaVersion <= 0)
                {
                    instance.RequiredJavaVersion = defaultJava;
                }

                // Libraries: Append child libraries to parent libraries
                var libs = json["libraries"] as JArray;
                if (libs != null)
                {
                    foreach (var lib in libs)
                    {
                        var parsedLibs = ParseLibraries(lib);
                        foreach (var library in parsedLibs)
                        {
                            AddOrReplaceLibrary(instance, library);
                        }
                    }
                }

                // Arguments: Append/Merge
                var args = json["arguments"];
                if (args != null)
                {
                    ParseArguments(args, instance);
                }

                // Logging Config
                var logging = json["logging"];
                if (logging != null) 
                {
                   instance.LogConfig = ParseLogging(logging);
                }

                // Custom Config（先尝试版本目录，再尝试当前 GameDir，确保关闭版本隔离后仍能读回配置）
                LoadVersionConfig(instance, versionDir, dotMinecraftPath);

                return instance;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 按 Minecraft 版本号估算最低 Java 主版本。
        /// 兼容经典 1.x.y 方案以及 Mojang 2026+ 年份版本号方案（如 26.1 / 26.3-fabric-0.19.5）。
        /// </summary>
        private static int EstimateJavaVersion(string id)
        {
            try
            {
                string mcCore = Regex.Match(id ?? string.Empty, @"\d+\.\d+(\.\d+)?").Value;
                if (string.IsNullOrEmpty(mcCore)) return 8;
                var parts = mcCore.Split('.');
                if (parts.Length < 2 || !int.TryParse(parts[0], out int major) || !int.TryParse(parts[1], out int minor))
                    return 8;

                // Mojang 新年份版本号方案（26.x+ 需要 Java 21/25；若父 JSON 未显式声明，默认 Java 21+）
                if (major >= 26) return 21;
                if (major >= 2) return 21;

                // 经典 1.x.y
                if (minor >= 21) return 21;
                if (minor == 20)
                {
                    if (parts.Length >= 3 && int.TryParse(parts[2], out int patch) && patch >= 5)
                        return 21;
                    return 17;
                }
                if (minor >= 17) return 17;
            }
            catch { }
            return 8;
        }

        private LogConfig? ParseLogging(JToken loggingToken)
        {
            try
            {
                // Prioritize client logging
                var client = loggingToken["client"];
                if (client == null) return null;

                var file = client["file"];
                if (file == null) return null;

                return new LogConfig
                {
                    Argument = client["argument"]?.ToString() ?? "",
                    Type = client["type"]?.ToString() ?? "",
                    File = new LogFile
                    {
                        Id = file["id"]?.ToString() ?? "",
                        Sha1 = file["sha1"]?.ToString() ?? "",
                        Size = (long)(file["size"] ?? 0),
                        Url = file["url"]?.ToString() ?? ""
                    }
                };
            }
            catch
            {
                return null;
            }
        }

        private IEnumerable<Library> ParseLibraries(JToken libToken)
        {
            // 按 Mojang 规范先校验 library rules，跳过 macOS/Linux 等非 Windows 平台的依赖库
            if (libToken["rules"] is JArray libRules && !CheckRules(libRules))
                yield break;

            var name = libToken["name"]?.ToString();
            if (string.IsNullOrEmpty(name)) yield break;

            var parts = name.Split(':');
            if (parts.Length < 3) yield break;
            var group = parts[0].Replace('.', '/');
            var artifact = parts[1];
            var version = parts[2];
            
            // 1. Process Main Artifact (Code Jar or specific classifier in name)
            // If name has classifier, it's specific. If not, it's the main jar.
            var mainClassifier = parts.Length > 3 ? parts[3] : "";
            
            var mainPath = $"{group}/{artifact}/{version}/{artifact}-{version}";
            if (!string.IsNullOrEmpty(mainClassifier)) mainPath += $"-{mainClassifier}";
            mainPath += ".jar";

            var downloads = libToken["downloads"];
            var artifactToken = downloads?["artifact"];
            
            // Determine if we should yield the main artifact
            // If explicit artifact exists OR no downloads section (legacy), we yield it.
            // BUT: If the JSON entry is PURELY for a native (unlikely with this structure, usually name has classifier), we yield it.
            // The issue was: we were overwriting this with the native classifier path.
            
            string mainUrl = artifactToken?["url"]?.ToString() ?? "";
            string mainSha1 = artifactToken?["sha1"]?.ToString() ?? "";
            if (artifactToken?["path"] != null) mainPath = artifactToken["path"]?.ToString() ?? mainPath;

            // Legacy fallback
             if (string.IsNullOrEmpty(mainUrl))
            {
                mainUrl = "https://bmclapi2.bangbang93.com/maven/" + mainPath;
            }
            
            // Apply Download Mirror
            if (_configService.Settings.DownloadSource == "BMCLAPI")
            {
                if (mainUrl.StartsWith("https://libraries.minecraft.net/"))
                {
                    mainUrl = mainUrl.Replace("https://libraries.minecraft.net/", "https://bmclapi2.bangbang93.com/maven/");
                }
            }
            

            // Yield Main Artifact
            yield return new Library
            {
                Name = name, // Keep original name
                Path = mainPath,
                Url = mainUrl,
                Checksum = mainSha1
            };

            // 2. Process Native Artifact (if applicable)
            var natives = libToken["natives"];
            if (natives != null)
            {
                string osName = "windows"; // TODO: dynamic
                var classifierNode = natives[osName];
                if (classifierNode != null)
                {
                    string cls = classifierNode.ToString().Replace("${arch}", IntPtr.Size == 8 ? "64" : "32");
                    
                    if (downloads?["classifiers"] is JObject classifiers && classifiers[cls] is JToken classToken)
                    {
                         var nativePath = $"{group}/{artifact}/{version}/{artifact}-{version}-{cls}.jar";
                         nativePath = classToken["path"]?.ToString() ?? nativePath;
                         
                         var nativeUrl = classToken["url"]?.ToString() ?? "";
                         var nativeSha1 = classToken["sha1"]?.ToString() ?? "";

                         if (!string.IsNullOrEmpty(nativeUrl))
                         {
                             if (_configService.Settings.DownloadSource == "BMCLAPI" && nativeUrl.StartsWith("https://libraries.minecraft.net/"))
                             {
                                 nativeUrl = nativeUrl.Replace("https://libraries.minecraft.net/", "https://bmclapi2.bangbang93.com/maven/");
                             }
                         }

                         // Construct a name that includes the classifier for identification
                         // Standard format: Group:Artifact:Version:Classifier
                         var nativeName = $"{parts[0]}:{parts[1]}:{parts[2]}:{cls}";

                         yield return new Library
                         {
                             Name = nativeName,
                             Path = nativePath,
                             Url = nativeUrl,
                             Checksum = nativeSha1,
                             IsNative = true // Optional flag, but valid
                         };
                    }
                }
            }
        }

        private void ParseArguments(JToken argsToken, GameInstance instance)
        {
            // 如果子版本提供了 game/jvm 字段，则根据内容决定是否覆盖父版本的参数，避免重复

            // 先处理 game 参数
            if (argsToken["game"] is JArray gameArgs)
            {
                if (ShouldOverrideGameArguments(gameArgs))
                {
                    // 子版本包含完整启动参数，占位符齐全：覆盖父版本
                    instance.GameArguments.Clear();
                }

                foreach (var item in gameArgs)
                {
                    if (item is JValue val)
                    {
                        instance.GameArguments.Add(new Argument { Value = val.ToString() });
                    }
                    else if (item is JObject obj)
                    {
                        // Handle rule-based arguments
                        if (CheckRules(obj["rules"] as JArray))
                        {
                            var value = obj["value"];
                            if (value is JArray valArray)
                            {
                                foreach (var v in valArray)
                                    instance.GameArguments.Add(new Argument { Value = v.ToString() });
                            }
                            else if (value != null)
                            {
                                instance.GameArguments.Add(new Argument { Value = value.ToString() });
                            }
                        }
                    }
                }
            }

            // 再处理 jvm 参数：子版本一旦提供 jvm 字段，则直接覆盖父版本，避免重复 -cp/-D 等
            if (argsToken["jvm"] is JArray jvmArgs)
            {
                instance.JvmArguments.Clear();

                foreach (var item in jvmArgs)
                {
                    if (item is JValue val)
                    {
                        var valueStr = val.ToString();
                        if (!IsProblematicJvmArg(valueStr))
                        {
                            instance.JvmArguments.Add(new Argument { Value = valueStr });
                        }
                    }
                    else if (item is JObject obj)
                    {
                        // Handle rule-based arguments (e.g., -XX:HeapDumpPath for windows)
                        if (CheckRules(obj["rules"] as JArray))
                        {
                            var value = obj["value"];
                            if (value is JArray valArray)
                            {
                                foreach (var v in valArray)
                                {
                                    var valueStr = v.ToString();
                                    if (!IsProblematicJvmArg(valueStr))
                                    {
                                        instance.JvmArguments.Add(new Argument { Value = valueStr });
                                    }
                                }
                            }
                            else if (value != null)
                            {
                                var valueStr = value.ToString();
                                if (!IsProblematicJvmArg(valueStr))
                                {
                                    instance.JvmArguments.Add(new Argument { Value = valueStr });
                                }
                            }
                        }
                    }
                }
            }
        }

        // 判断子版本的 game 参数是否应当覆盖父版本
        // 简单策略：如果包含核心占位符（如 ${auth_player_name} / ${version_name} 等），认为是完整参数，直接覆盖
        private bool ShouldOverrideGameArguments(JArray gameArgs)
        {
            foreach (var item in gameArgs)
            {
                string? text = null;
                if (item is JValue v)
                {
                    text = v.ToString();
                }
                else if (item is JObject obj)
                {
                    var value = obj["value"];
                    if (value is JValue sv)
                        text = sv.ToString();
                    else if (value is JArray arr && arr.Count > 0)
                        text = arr[0]?.ToString();
                }

                if (string.IsNullOrEmpty(text)) continue;

                if (text.Contains("${auth_player_name}") ||
                    text.Contains("${version_name}") ||
                    text.Contains("${game_directory}") ||
                    text.Contains("${assets_root}"))
                {
                    return true;
                }
            }

            return false;
        }

        // 过滤可能导致命令行解析异常的 JVM 参数
        private bool IsProblematicJvmArg(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;

            // 典型问题：-Dos.name=Windows 10 会把 “10” 当成主类
            if (value.StartsWith("-Dos.name=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        private bool CheckRules(JArray? rules)
        {
            // 规则为空 => 默认允许
            if (rules == null || rules.Count == 0) return true;
            
            bool allowed = false;

            foreach (var rule in rules)
            {
                string action = rule["action"]?.ToString() ?? "allow";
                var os = rule["os"];
                var features = rule["features"];
                
                bool match = true;

                // OS 匹配：目前仅区分 windows，其它 OS 的规则不会应用到当前环境
                if (os != null)
                {
                    string osName = os["name"]?.ToString() ?? "";
                    if (!string.IsNullOrEmpty(osName) && !osName.Equals("windows", StringComparison.OrdinalIgnoreCase))
                    {
                        match = false;
                    }

                    // 简单 arch 匹配（如需要可以扩展）
                    string arch = os["arch"]?.ToString() ?? "";
                    if (!string.IsNullOrEmpty(arch))
                    {
                        bool is64 = IntPtr.Size == 8;
                        if (arch == "x86" && is64) match = false;
                        if ((arch == "x86_64" || arch == "amd64") && !is64) match = false;
                    }
                }

                // features: Check feature flags like is_demo_user
                if (features != null)
                {
                    bool isDemoUser = false;
                    var cfg = ConfigService.Instance.Settings;
                    bool hasCustomResolution = cfg.WindowWidth > 0 && cfg.WindowHeight > 0 &&
                                               (cfg.WindowWidth != 854 || cfg.WindowHeight != 480);

                    foreach (var property in features.Cast<JProperty>())
                    {
                        bool requiredState = (bool)property.Value;
                        bool actualState = false;

                        if (property.Name == "is_demo_user") actualState = isDemoUser;
                        else if (property.Name == "has_custom_resolution") actualState = hasCustomResolution;
                        
                        // If required state matches actual state, rule applies (match = true).
                        // If not, rule does not apply (match = false).
                        if (actualState != requiredState)
                        {
                            match = false;
                            break;
                        }
                    }
                }

                if (!match) continue;

                // With match confirmed, apply the action
                if (action == "allow") allowed = true;
                else if (action == "disallow") allowed = false;
            }

            return allowed;
        }

        public void LoadVersionConfig(GameInstance instance, string? versionDir = null, string? dotMinecraftPath = null)
        {
            try
            {
                string configPath = !string.IsNullOrEmpty(versionDir) && File.Exists(ResolveProfilePath(versionDir))
                    ? ResolveProfilePath(versionDir)
                    : ResolveProfilePath(instance.GameDir);
                if (File.Exists(configPath))
                {
                    var json = JObject.Parse(File.ReadAllText(configPath));
                    if (json.ContainsKey("VersionIsolation") && !string.IsNullOrEmpty(versionDir) && !string.IsNullOrEmpty(dotMinecraftPath))
                    {
                        bool iso = (bool?)json["VersionIsolation"] ?? true;
                        instance.GameDir = iso ? versionDir : dotMinecraftPath;
                    }
                    if (json.ContainsKey("UseGlobalSettings")) instance.UseGlobalSettings = (bool?)json["UseGlobalSettings"] ?? false;
                    if (json.ContainsKey("CustomMemoryMb")) instance.CustomMemoryMb = (int?)json["CustomMemoryMb"] ?? 0;
                    if (json.ContainsKey("CustomMinMemoryMb")) instance.CustomMinMemoryMb = (int?)json["CustomMinMemoryMb"] ?? 512;
                    if (json.ContainsKey("CustomJavaPath")) instance.CustomJavaPath = json["CustomJavaPath"]?.ToString() ?? "";
                    if (json.ContainsKey("CustomJvmArgs")) instance.CustomJvmArgs = json["CustomJvmArgs"]?.ToString() ?? "";
                    // 版本设置页里那几项「以前只有界面没有行为」的配置
                    if (json.ContainsKey("WindowTitle")) instance.WindowTitle = json["WindowTitle"]?.ToString() ?? "";
                    if (json.ContainsKey("CustomInfo")) instance.CustomInfo = json["CustomInfo"]?.ToString() ?? "";
                    if (json.ContainsKey("GameArgs")) instance.GameArgs = json["GameArgs"]?.ToString() ?? "";
                    if (json.ContainsKey("MemoryOptimize")) instance.MemoryOptimize = (int?)json["MemoryOptimize"] ?? 0;
                    if (json.ContainsKey("DisableModUpdate")) instance.DisableModUpdate = (bool?)json["DisableModUpdate"] ?? false;
                    if (json.ContainsKey("IgnoreJavaCompatibility")) instance.IgnoreJavaCompatibility = (bool?)json["IgnoreJavaCompatibility"] ?? false;
                    if (json.ContainsKey("DisableFileVerify")) instance.DisableFileVerify = (bool?)json["DisableFileVerify"] ?? false;
                    if (json.ContainsKey("DisableLaunchWrapper")) instance.DisableLaunchWrapper = (bool?)json["DisableLaunchWrapper"] ?? false;
                    if (json.ContainsKey("PreLaunchCommand")) instance.PreLaunchCommand = json["PreLaunchCommand"]?.ToString() ?? "";
                    if (json.ContainsKey("CustomIconPath")) instance.CustomIconPath = json["CustomIconPath"]?.ToString() ?? "";
                    if (json.ContainsKey("UpdateChannel")) instance.UpdateChannel = json["UpdateChannel"]?.ToString() ?? "release";
                    if (json.ContainsKey("CustomWindowSettings")) instance.CustomWindowSettings = (bool?)json["CustomWindowSettings"] ?? false;
                    if (json.ContainsKey("CustomWindowWidth")) instance.CustomWindowWidth = (int?)json["CustomWindowWidth"] ?? 854;
                    if (json.ContainsKey("CustomWindowHeight")) instance.CustomWindowHeight = (int?)json["CustomWindowHeight"] ?? 480;
                    if (json.ContainsKey("CustomFullscreen")) instance.CustomFullscreen = (bool?)json["CustomFullscreen"] ?? false;
                    if (json.ContainsKey("CustomMaximizeWindow")) instance.CustomMaximizeWindow = (bool?)json["CustomMaximizeWindow"] ?? false;
                    if (json.ContainsKey("UseCustomJava")) instance.UseCustomJava = (bool?)json["UseCustomJava"] ?? !string.IsNullOrWhiteSpace(instance.CustomJavaPath);
                    if (json.ContainsKey("UseCustomJvmArgs")) instance.UseCustomJvmArgs = (bool?)json["UseCustomJvmArgs"] ?? !string.IsNullOrWhiteSpace(instance.CustomJvmArgs);
                    if (json.ContainsKey("CustomEnvVars")) instance.CustomEnvVars = json["CustomEnvVars"]?.ToString() ?? "";
                    if (json.ContainsKey("UseCustomHooks")) instance.UseCustomHooks = (bool?)json["UseCustomHooks"] ?? !string.IsNullOrWhiteSpace(instance.PreLaunchCommand);
                    if (json.ContainsKey("LaunchTimeoutSeconds")) instance.LaunchTimeoutSeconds = (int?)json["LaunchTimeoutSeconds"] ?? 60;
                    if (json.ContainsKey("WrapperCommand")) instance.WrapperCommand = json["WrapperCommand"]?.ToString() ?? "";
                }
            }
            catch {}
        }

        public void SaveVersionConfig(GameInstance instance)
        {
            try
            {
                var json = new JObject();
                json["UseGlobalSettings"] = instance.UseGlobalSettings;
                json["CustomMemoryMb"] = instance.CustomMemoryMb;
                json["CustomJavaPath"] = instance.CustomJavaPath;
                json["CustomJvmArgs"] = instance.CustomJvmArgs;
                json["WindowTitle"] = instance.WindowTitle;
                json["CustomInfo"] = instance.CustomInfo;
                json["GameArgs"] = instance.GameArgs;
                json["PreLaunchCommand"] = instance.PreLaunchCommand;
                json["MemoryOptimize"] = instance.MemoryOptimize;
                json["DisableModUpdate"] = instance.DisableModUpdate;
                json["IgnoreJavaCompatibility"] = instance.IgnoreJavaCompatibility;
                json["DisableFileVerify"] = instance.DisableFileVerify;
                json["DisableLaunchWrapper"] = instance.DisableLaunchWrapper;
                json["CustomMinMemoryMb"] = instance.CustomMinMemoryMb;
                json["CustomIconPath"] = instance.CustomIconPath;
                json["UpdateChannel"] = instance.UpdateChannel;
                json["CustomWindowSettings"] = instance.CustomWindowSettings;
                json["CustomWindowWidth"] = instance.CustomWindowWidth;
                json["CustomWindowHeight"] = instance.CustomWindowHeight;
                json["CustomFullscreen"] = instance.CustomFullscreen;
                json["CustomMaximizeWindow"] = instance.CustomMaximizeWindow;
                json["UseCustomJava"] = instance.UseCustomJava;
                json["UseCustomJvmArgs"] = instance.UseCustomJvmArgs;
                json["CustomEnvVars"] = instance.CustomEnvVars;
                json["UseCustomHooks"] = instance.UseCustomHooks;
                json["LaunchTimeoutSeconds"] = instance.LaunchTimeoutSeconds;
                json["WrapperCommand"] = instance.WrapperCommand;

                string configPath = Path.Combine(instance.GameDir, ProfileFileName);
                File.WriteAllText(configPath, json.ToString());

                // 迁移：旧名字的文件已经不需要了，删掉，避免下次又读到旧数据
                try
                {
                    string legacyPath = Path.Combine(instance.GameDir, LegacyProfileFileName);
                    if (File.Exists(legacyPath)) File.Delete(legacyPath);
                }
                catch { }
            }
            catch {}
        }
        private void AddOrReplaceLibrary(GameInstance instance, Library newLib)
        {
            // Calculate Identity: Group:Artifact[:Classifier]
            // Name format: Group:Artifact:Version[:Classifier]
            var parts = newLib.Name.Split(':');
            if (parts.Length < 3) 
            {
                // Fallback: just add if format is weird
                instance.Libraries.Add(newLib);
                return;
            }

            string identity = $"{parts[0]}:{parts[1]}";
            if (parts.Length > 3) identity += $":{parts[3]}";

            // Find existing library with same identity
            var existing = instance.Libraries.FirstOrDefault(l => 
            {
                var p = l.Name.Split(':');
                if (p.Length < 3) return false;
                string id = $"{p[0]}:{p[1]}";
                if (p.Length > 3) id += $":{p[3]}";
                return id == identity;
            });

            if (existing != null)
            {
                // Remove existing (older/parent) version
                instance.Libraries.Remove(existing);
            }

            // Add new (newer/child) version
            instance.Libraries.Add(newLib);
        }

    }
}