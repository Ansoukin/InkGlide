namespace InkGlide.Core.Cli;

/// <summary>
/// InkGlide 启动入口模式。
/// </summary>
public enum InkGlideLaunchTarget
{
    DefaultToolbar = 0,
    Whiteboard = 1,
    Booth = 2,
    RollCallOnly = 3,
    QuickPick = 4,
    OpenSettings = 5,
    OpenFile = 6,
    SuiteBootstrap = 7,
    RestoreSession = 8,
    CrashReport = 9
}

/// <summary>
/// 统一命令行参数解析结果，同时作为单实例二次启动转发载荷。
/// </summary>
public sealed record InkGlideLaunchOptions
{
    public InkGlideLaunchTarget Target { get; init; } = InkGlideLaunchTarget.DefaultToolbar;
    public int QuickPickCount { get; init; } = 1;
    public string? SettingsPageId { get; init; }
    public string? OpenFilePath { get; init; }
    public string? RestoreSessionPath { get; init; }
    public bool Portable { get; init; }
    public string? DataDirectoryOverride { get; init; }
    public bool ForceOobe { get; init; }
    public bool EnableConsole { get; init; }
    public string? CrashReportPath { get; init; }
    public int? HungProcessId { get; init; }

    public static InkGlideLaunchOptions Parse(string[] args)
    {
        var target = InkGlideLaunchTarget.DefaultToolbar;
        var quickPickCount = 1;
        string? settingsPageId = null;
        string? openFilePath = null;
        string? restoreSessionPath = null;
        var portable = false;
        string? dataDir = null;
        var forceOobe = false;
        var enableConsole = false;
        string? crashReportPath = null;
        int? hungProcessId = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            switch (arg.ToLowerInvariant())
            {
                case "--whiteboard":
                    target = InkGlideLaunchTarget.Whiteboard;
                    break;
                case "--booth":
                    target = InkGlideLaunchTarget.Booth;
                    break;
                case "--rollcall-only":
                    target = InkGlideLaunchTarget.RollCallOnly;
                    break;
                case "--quick-pick":
                    target = InkGlideLaunchTarget.QuickPick;
                    break;
                case "--count":
                    if (i + 1 < args.Length && int.TryParse(args[i + 1], out var parsedCount))
                    {
                        quickPickCount = Math.Clamp(parsedCount, 1, 50);
                        i++;
                    }
                    break;
                case "--open-settings":
                    target = InkGlideLaunchTarget.OpenSettings;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        settingsPageId = args[i + 1];
                        i++;
                    }
                    break;
                case "--open-file":
                    target = InkGlideLaunchTarget.OpenFile;
                    if (TryReadValueArg(args, ref i, out var parsedOpenFile))
                    {
                        openFilePath = parsedOpenFile;
                    }
                    break;
                case "--suite-bootstrap":
                    target = InkGlideLaunchTarget.SuiteBootstrap;
                    break;
                case "--restore-session":
                    target = InkGlideLaunchTarget.RestoreSession;
                    if (TryReadValueArg(args, ref i, out var parsedRestore))
                    {
                        restoreSessionPath = parsedRestore;
                    }
                    break;
                case "--portable":
                    portable = true;
                    break;
                case "--data-dir":
                    if (TryReadValueArg(args, ref i, out var parsedDataDir))
                    {
                        dataDir = parsedDataDir;
                    }
                    break;
                case "--oobe":
                    forceOobe = true;
                    break;
                case "--console":
                case "--diagnostic":
                case "-d":
                    enableConsole = true;
                    break;
                case "--crash-report":
                    target = InkGlideLaunchTarget.CrashReport;
                    if (TryReadValueArg(args, ref i, out var parsedCrashReport))
                    {
                        crashReportPath = parsedCrashReport;
                    }
                    break;
                case "--hung-pid":
                    if (i + 1 < args.Length && int.TryParse(args[i + 1], out var parsedPid) && parsedPid > 0)
                    {
                        hungProcessId = parsedPid;
                        i++;
                    }
                    break;
                default:
                    if (!arg.StartsWith("--", StringComparison.Ordinal) &&
                        arg.EndsWith(".uink", StringComparison.OrdinalIgnoreCase))
                    {
                        target = InkGlideLaunchTarget.OpenFile;
                        openFilePath = arg;
                    }
                    break;
            }
        }

        return new InkGlideLaunchOptions
        {
            Target = target,
            QuickPickCount = quickPickCount,
            SettingsPageId = settingsPageId,
            OpenFilePath = openFilePath,
            RestoreSessionPath = restoreSessionPath,
            Portable = portable,
            DataDirectoryOverride = dataDir,
            ForceOobe = forceOobe,
            EnableConsole = enableConsole,
            CrashReportPath = crashReportPath,
            HungProcessId = hungProcessId
        };
    }

    /// <summary>
    /// 清洗并钳制通过本地命名管道转发的二次启动参数，拦截越界数值、非法路径与启动期专用参数。
    /// </summary>
    public InkGlideLaunchOptions SanitizeForIpc()
    {
        var safeTarget = Enum.IsDefined(Target) && Target != InkGlideLaunchTarget.CrashReport
            ? Target
            : InkGlideLaunchTarget.DefaultToolbar;

        return new InkGlideLaunchOptions
        {
            Target = safeTarget,
            QuickPickCount = Math.Clamp(QuickPickCount, 1, 50),
            SettingsPageId = SanitizePageId(SettingsPageId),
            OpenFilePath = SanitizeUInkPath(OpenFilePath),
            RestoreSessionPath = SanitizeUInkPath(RestoreSessionPath),
            Portable = false,
            DataDirectoryOverride = null,
            ForceOobe = false,
            EnableConsole = false,
            CrashReportPath = null,
            HungProcessId = null
        };
    }

    private static bool TryReadValueArg(string[] args, ref int index, out string value)
    {
        if (index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            value = args[++index];
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static string? SanitizePageId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 64)
        {
            return null;
        }

        foreach (var ch in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_'))
            {
                return null;
            }
        }

        return trimmed;
    }

    private static string? SanitizeUInkPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 1024 ||
            trimmed.Contains('\0') ||
            !trimmed.EndsWith(".uink", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }
}
