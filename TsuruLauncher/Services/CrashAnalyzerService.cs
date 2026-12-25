using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TsuruLauncher.Services
{
    public class CrashAnalyzerService
    {
        public class CrashResult
        {
            public string Cause { get; set; } = "未知原因导致游戏异常退出";
            public string Solution { get; set; } = "建议先上传日志到 mclo.gs 分享排查，或检查最近新安装的模组与加载器版本。";
            public string StackTrace { get; set; } = string.Empty;
            public string? LogFilePath { get; set; }
            public string? SuspectedModPath { get; set; }
            public string? SuspectedModName { get; set; }
            public bool IsCrashDetected { get; set; } = false;
        }

        public async Task<CrashResult> AnalyzeAsync(string gameDir)
        {
            var result = new CrashResult();

            string reportsDir = Path.Combine(gameDir, "crash-reports");
            FileInfo? latestReport = null;

            if (Directory.Exists(reportsDir))
            {
                var dirInfo = new DirectoryInfo(reportsDir);
                latestReport = dirInfo.GetFiles("crash-*.txt")
                                      .OrderByDescending(f => f.LastWriteTime)
                                      .FirstOrDefault();
            }

            string logPath = Path.Combine(gameDir, "logs", "latest.log");
            string content = "";

            if (latestReport != null && DateTime.Now - latestReport.LastWriteTime < TimeSpan.FromMinutes(10))
            {
                content = await File.ReadAllTextAsync(latestReport.FullName);
                result.LogFilePath = latestReport.FullName;
                result.IsCrashDetected = true;
            }

            if (string.IsNullOrEmpty(content) && File.Exists(logPath))
            {
                content = await File.ReadAllTextAsync(logPath);
                result.LogFilePath = logPath;
                if (content.Contains("Minecraft has crashed!") ||
                    content.Contains("Stopping due to error") ||
                    content.Contains("A critical error occurred") ||
                    content.Contains("Process crashed with exit code") ||
                    content.Contains("Incompatible mods found") ||
                    content.Contains("MixinTransformerError"))
                {
                    result.IsCrashDetected = true;
                }
            }

            if (string.IsNullOrEmpty(content)) return result;

            AnalyzeContent(content, result, gameDir);
            return result;
        }

        private void AnalyzeContent(string log, CrashResult result, string gameDir)
        {
            result.StackTrace = ExtractStackTrace(log);
            DetectSuspectedMod(log, gameDir, result);

            if (log.Contains("java.lang.OutOfMemoryError"))
            {
                result.Cause = "内存不足 (OutOfMemoryError)";
                result.Solution = "请在「设置 → 内存」适当调大最大内存（大型整合包建议 4–8 GB），或在 Java 21+ 下开启分代 ZGC。";
            }
            else if (log.Contains("UnsupportedClassVersionError"))
            {
                result.Cause = "Java 版本不匹配 (UnsupportedClassVersionError)";
                result.Solution = "当前 Java 版本过旧，无法运行此游戏或模组：\n• MC 1.20.5+ 需要 Java 21\n• MC 1.18–1.20.4 需要 Java 17\n• MC 1.16 及更早需要 Java 8";
            }
            else if (log.Contains("Incompatible mods found") || log.Contains("ModResolutionException"))
            {
                result.Cause = "模组依赖缺失或版本冲突";
                result.Solution = "有模组缺少前置库（如 Fabric API / Architectury / Cloth Config）或与当前 Minecraft 版本不兼容。";
            }
            else if (log.Contains("ClassNotFoundException") || log.Contains("NoClassDefFoundError"))
            {
                result.Cause = "缺少前置依赖库或模组冲突";
                result.Solution = "某个模组引用的类不存在，通常是缺少前置库或模组版本与游戏版本不符。";
                var match = Regex.Match(log, @"Caused by: java\.lang\.(?:ClassNotFoundException|NoClassDefFoundError): ([\w\./$]+)");
                if (match.Success)
                    result.Solution += $"\n缺失类：{match.Groups[1].Value}";
            }
            else if (log.Contains("org.spongepowered.asm.mixin.transformer.throwables.MixinTransformerError") ||
                     log.Contains("MixinApplyError"))
            {
                result.Cause = "Mixin 注入冲突（模组不兼容）";
                result.Solution = "两个模组修改了同一处游戏底层代码，建议尝试禁用下方定位到的疑似模组，或升级冲突模组至最新版。";
            }
            else if (log.Contains("Pixel format not accelerated") || log.Contains("GLFW error 65542"))
            {
                result.Cause = "显卡驱动 / OpenGL 环境异常";
                result.Solution = "请更新显卡驱动，或在笔记本双显卡设置中为 Java 指定独立显卡运行。";
            }
        }

        private static void DetectSuspectedMod(string log, string gameDir, CrashResult result)
        {
            try
            {
                string modsDir = Path.Combine(gameDir, "mods");
                if (!Directory.Exists(modsDir)) return;

                var jarFiles = Directory.GetFiles(modsDir, "*.jar");
                if (jarFiles.Length == 0) return;

                // 1) 直接在日志中找疑似 .jar 文件名（如 "from mod foo-1.2.jar" 或 Mixin 报错提到的 jar）
                foreach (var jar in jarFiles)
                {
                    string fileName = Path.GetFileName(jar);
                    if (log.Contains(fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        result.SuspectedModPath = jar;
                        result.SuspectedModName = fileName;
                        return;
                    }
                }

                // 2) 从 Mixin / Fabric 报错中提取 mod id（如 "from mod sodium" 或 "mod 'iris'"）
                var idMatch = Regex.Match(log, @"(?:from mod|mod\s+'|Mod ID:\s*'|mixin\.[\w\.]*from\s+)([a-z0-9_\-]{3,32})", RegexOptions.IgnoreCase);
                if (idMatch.Success)
                {
                    string modId = idMatch.Groups[1].Value;
                    if (!modId.Equals("minecraft", StringComparison.OrdinalIgnoreCase) &&
                        !modId.Equals("fabricloader", StringComparison.OrdinalIgnoreCase) &&
                        !modId.Equals("forge", StringComparison.OrdinalIgnoreCase))
                    {
                        var matchedJar = jarFiles.FirstOrDefault(j =>
                            Path.GetFileNameWithoutExtension(j).Contains(modId, StringComparison.OrdinalIgnoreCase));
                        if (matchedJar != null)
                        {
                            result.SuspectedModPath = matchedJar;
                            result.SuspectedModName = Path.GetFileName(matchedJar);
                        }
                    }
                }
            }
            catch { }
        }

        private string ExtractStackTrace(string log)
        {
            int index = log.IndexOf("Exception in thread", StringComparison.Ordinal);
            if (index == -1) index = log.IndexOf("Incompatible mods found", StringComparison.Ordinal);
            if (index == -1) index = log.IndexOf("FATAL", StringComparison.Ordinal);
            if (index == -1) index = log.IndexOf("Error", StringComparison.Ordinal);

            if (index != -1)
                return log.Substring(index, Math.Min(2400, log.Length - index));

            return log.Length > 2000 ? log.Substring(log.Length - 2000) : log;
        }

        public Task<string?> CheckForConflictsAsync(string gameDir)
        {
            return Task.Run(() =>
            {
                string modsDir = Path.Combine(gameDir, "mods");
                if (!Directory.Exists(modsDir)) return (string?)null;

                var modFiles = Directory.GetFiles(modsDir, "*.jar");
                var lowerNames = modFiles
                    .Select(f => Path.GetFileName(f).ToLowerInvariant())
                    .ToList();

                bool hasOptifine = lowerNames.Any(n => n.Contains("optifine"));
                bool hasSodium = lowerNames.Any(n => n.Contains("sodium"));
                bool hasRubidium = lowerNames.Any(n => n.Contains("rubidium"));

                if (hasOptifine && hasSodium)
                    return "检测到模组冲突：OptiFine 与 Sodium 不能同时安装。";

                if (hasRubidium && hasSodium)
                    return "检测到模组冲突：Rubidium 与 Sodium 功能重复，不能共存。";

                return (string?)null;
            });
        }
    }
}
