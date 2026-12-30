namespace InkGlide.Core.Paths;

/// <summary>
/// InkGlide 运行数据模式（安装版 / 便携版 / 自定义目录）。
/// </summary>
public enum InkGlideStorageMode
{
    Installed = 0,
    Portable = 1,
    CustomOverride = 2
}

/// <summary>
/// 全工程唯一路径解析器，负责安装版与便携版双轨目录隔离，
/// 并确保核心配置与名单根目录与 ClassIsland.Suite.Protocol 的 SuiteSettingsFileStore 保持一致。
/// </summary>
public sealed class InkGlidePathResolver
{
    public const string PortableMarkerFileName = ".portable";
    public const string SettingsFileName = "settings.json";
    public const string ToolbarLayoutFileName = "toolbar-layout.json";
    public const string SettingsSchemaFileName = "suite-settings-schema.json";
    public const string AppIconRelativePath = "Assets\\AppLogo.ico";

    public InkGlideStorageMode StorageMode { get; }
    public string AppBaseDirectory { get; }
    public string ExecutablePath { get; }
    public string DataDirectory { get; }
    public string SettingsFilePath { get; }
    public string ToolbarLayoutFilePath { get; }
    public string RostersDirectory { get; }
    public string DefaultRosterFilePath { get; }
    public string LotteriesDirectory { get; }
    public string FRandomDirectory { get; }
    public string DefaultBoardsDirectory { get; }
    public string RecoveryDirectory { get; }
    public string LogsDirectory { get; }
    public string CacheDirectory { get; }
    public string SettingsSchemaPath { get; }
    public string AppIconPath { get; }

    public InkGlidePathResolver(
        string? customDataDir = null,
        bool forcePortable = false,
        string? appBaseDirectory = null,
        string? executablePath = null)
    {
        AppBaseDirectory = Path.GetFullPath(appBaseDirectory ?? AppContext.BaseDirectory);
        ExecutablePath = !string.IsNullOrWhiteSpace(executablePath)
            ? Path.GetFullPath(executablePath)
            : (Environment.ProcessPath ?? Path.Combine(AppBaseDirectory, "InkGlide.exe"));

        var hasPortableMarker = File.Exists(Path.Combine(AppBaseDirectory, PortableMarkerFileName));
        if (!string.IsNullOrWhiteSpace(customDataDir))
        {
            StorageMode = InkGlideStorageMode.CustomOverride;
            DataDirectory = Path.GetFullPath(customDataDir);
            RecoveryDirectory = Path.Combine(DataDirectory, "Recovery");
            LogsDirectory = Path.Combine(DataDirectory, "Logs");
            CacheDirectory = Path.Combine(DataDirectory, "Cache");
        }
        else if (forcePortable || hasPortableMarker)
        {
            StorageMode = InkGlideStorageMode.Portable;
            DataDirectory = Path.Combine(AppBaseDirectory, "Data");
            RecoveryDirectory = Path.Combine(DataDirectory, "Recovery");
            LogsDirectory = Path.Combine(DataDirectory, "Logs");
            CacheDirectory = Path.Combine(DataDirectory, "Cache");
        }
        else
        {
            StorageMode = InkGlideStorageMode.Installed;
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            DataDirectory = Path.Combine(roaming, "InkGlide");
            RecoveryDirectory = Path.Combine(local, "InkGlide", "Recovery");
            LogsDirectory = Path.Combine(local, "InkGlide", "Logs");
            CacheDirectory = Path.Combine(local, "InkGlide", "Cache");
        }

        SettingsFilePath = Path.Combine(DataDirectory, SettingsFileName);
        ToolbarLayoutFilePath = Path.Combine(DataDirectory, ToolbarLayoutFileName);
        RostersDirectory = Path.Combine(DataDirectory, "rosters");
        DefaultRosterFilePath = Path.Combine(RostersDirectory, "default.txt");
        LotteriesDirectory = Path.Combine(DataDirectory, "lotteries");
        FRandomDirectory = Path.Combine(DataDirectory, "frandom");
        DefaultBoardsDirectory = Path.Combine(DataDirectory, "boards");
        SettingsSchemaPath = Path.Combine(AppBaseDirectory, SettingsSchemaFileName);
        AppIconPath = Path.Combine(AppBaseDirectory, AppIconRelativePath);
    }

    /// <summary>
    /// 确保运行所需的数据与诊断目录均已创建。
    /// </summary>
    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(RostersDirectory);
        Directory.CreateDirectory(LotteriesDirectory);
        Directory.CreateDirectory(FRandomDirectory);
        Directory.CreateDirectory(DefaultBoardsDirectory);
        Directory.CreateDirectory(RecoveryDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(CacheDirectory);
    }

    /// <summary>
    /// 获取供用户界面展示的当前运行模式中文说明。
    /// </summary>
    public string GetStorageModeDisplayName() => StorageMode switch
    {
        InkGlideStorageMode.Portable => "便携版",
        InkGlideStorageMode.CustomOverride => "自定义数据目录",
        _ => "安装版"
    };
}
