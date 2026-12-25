namespace TsuruLauncher.Models
{
    public class GameInstance
    {
        public string Id { get; set; } = string.Empty;
        public string Type { get; set; } = "release";
        public string MainClass { get; set; } = string.Empty;
        public string RootPath { get; set; } = string.Empty;
        public string GameDir { get; set; } = string.Empty;
        public int RequiredJavaVersion { get; set; } = 8;
        public string MinecraftArguments { get; set; } = string.Empty;
        public string AssetIndexId { get; set; } = string.Empty;
        public string ClientJarUrl { get; set; } = string.Empty;
        public string ClientJarSha1 { get; set; } = string.Empty;
        public long FileSize { get; set; } = 0;

        public LogConfig? LogConfig { get; set; }

        public List<Library> Libraries { get; set; } = new List<Library>();
        public List<string> InheritsFrom { get; set; } = new List<string>();

        public List<Argument> GameArguments { get; set; } = new List<Argument>();
        public List<Argument> JvmArguments { get; set; } = new List<Argument>();

        public bool UseGlobalSettings { get; set; } = true;
        public int CustomMemoryMb { get; set; } = 4096;
        public int CustomMinMemoryMb { get; set; } = 512;
        public string CustomJavaPath { get; set; } = string.Empty;
        public string CustomJvmArgs { get; set; } = string.Empty;

        public string WindowTitle { get; set; } = string.Empty;
        public string CustomInfo { get; set; } = string.Empty;
        public string GameArgs { get; set; } = string.Empty;
        public int MemoryOptimize { get; set; } = 0;
        public bool DisableModUpdate { get; set; }
        public bool IgnoreJavaCompatibility { get; set; }
        public bool DisableFileVerify { get; set; }
        public bool DisableLaunchWrapper { get; set; }
        public string PreLaunchCommand { get; set; } = string.Empty;

        // ── 美西螈风实例设置补齐字段（全链路持久化并由 LaunchService 生效） ──
        public string CustomIconPath { get; set; } = string.Empty;
        public string UpdateChannel { get; set; } = "release";
        public bool CustomWindowSettings { get; set; }
        public int CustomWindowWidth { get; set; } = 854;
        public int CustomWindowHeight { get; set; } = 480;
        public bool CustomFullscreen { get; set; }
        public bool CustomMaximizeWindow { get; set; }
        public bool UseCustomJava { get; set; }
        public bool UseCustomJvmArgs { get; set; }
        public string CustomEnvVars { get; set; } = string.Empty;
        public bool UseCustomHooks { get; set; }
        public int LaunchTimeoutSeconds { get; set; } = 60;
        public string WrapperCommand { get; set; } = string.Empty;
    }

    public class Library
    {
        public string Name { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Checksum { get; set; } = string.Empty;
        public bool IsNative { get; set; } = false;
    }

    public class Argument
    {
        public string Value { get; set; } = string.Empty;
        public bool IsAllowed { get; set; } = true;
    }

    public class LogConfig
    {
        public string Argument { get; set; } = string.Empty;
        public LogFile File { get; set; } = new LogFile();
        public string Type { get; set; } = string.Empty;
    }

    public class LogFile
    {
        public string Id { get; set; } = string.Empty;
        public string Sha1 { get; set; } = string.Empty;
        public long Size { get; set; }
        public string Url { get; set; } = string.Empty;
    }
}
