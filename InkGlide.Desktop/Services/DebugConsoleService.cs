using System.Text;
using Avalonia.Logging;
using InkGlide.Core.Models;
using InkGlide.Core.Services;
using InkGlide.Platforms.Windows;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Services;

/// <summary>
/// InkGlide 调试控制台与 ANSI 彩色日志服务：
/// 在 Debug 构建或携带 --console / --diagnostic 参数时自动挂载 UTF-8 控制台并实时输出运行日志，
/// 同时维护内存环形日志缓冲区供崩溃报告附带上下文。
/// </summary>
public static class DebugConsoleService
{
    private const string AnsiReset = "\x1b[0m";
    private const string AnsiDim = "\x1b[38;2;128;128;128m";
    private const string AnsiSep = "\x1b[38;2;105;105;105m | \x1b[0m";
    private const string AnsiCategory = "\x1b[38;2;130;224;238m";
    private const string AnsiTagline = "\x1b[38;2;244;239;116m";
    private const string AnsiMuted = "\x1b[38;2;168;176;186m";
    private const string AnsiException = "\x1b[38;2;228;175;175m";

    private static readonly string[] BannerLines =
    [
        "────────────────────────────────────────────────────────────────",
        "    ___       _     ____ _ _     _                              ",
        "   |_ _|_ __ | | __/ ___| (_) __| | ___                         ",
        "    | || '_ \\| |/ / |  _| | |/ _` |/ _ \\                        ",
        "    | || | | |   <| |_| | | | (_| |  __/                        ",
        "   |___|_| |_|_|\\_\\\\____|_|_|\\__,_|\\___|                        ",
        "────────────────────────────────────────────────────────────────"
    ];

    private static readonly string[] BannerGradient =
    [
        "\x1b[38;2;56;189;248m",
        "\x1b[38;2;34;211;238m",
        "\x1b[38;2;56;189;248m",
        "\x1b[38;2;96;165;250m",
        "\x1b[38;2;129;140;248m",
        "\x1b[38;2;96;165;250m",
        "\x1b[38;2;56;189;248m"
    ];

    private static readonly object WriteLock = new();
    private static readonly Queue<string> RecentLogs = new(96);
    private const int MaxRecentLogs = 80;

    public static bool IsAttached { get; private set; }

    public static void Initialize(bool forceEnable, string launchSummary)
    {
        if (IsAttached)
        {
            return;
        }

        var shouldAttach = forceEnable || InkGlideBuildInfo.IsDebugBuild;
        if (!shouldAttach)
        {
            return;
        }

        var title = $"InkGlide Debug Console · {InkGlideBuildInfo.DisplayVersion}";
        if (!Win32DebugConsoleHelper.EnsureConsoleAttached(title))
        {
            return;
        }

        IsAttached = true;
        PrintBanner(launchSummary);
    }

    public static void PrintBanner(string launchSummary)
    {
        lock (WriteLock)
        {
            try
            {
                for (var i = 0; i < BannerLines.Length; i++)
                {
                    Console.Write(BannerGradient[i]);
                    Console.WriteLine(BannerLines[i]);
                }

                Console.Write(AnsiReset);
                var mode = InkGlideBuildInfo.IsDebugBuild ? "Debug" : "Release";
                Console.WriteLine($"InkGlide {InkGlideBuildInfo.DisplayVersion} ({mode} · .NET {Environment.Version.Major}.{Environment.Version.Minor} · PID {Environment.ProcessId})");
                Console.WriteLine($"{AnsiTagline}「墨落成韵，轻盈随行。」{AnsiReset}");
                Console.WriteLine($"{AnsiMuted}启动模式：{launchSummary}  |  关闭本控制台将同时退出应用{AnsiReset}");
                Console.WriteLine();
            }
            catch
            {
                // 控制台流不可写时静默忽略。
            }
        }
    }

    public static void WriteLog(LogLevel level, string category, string message, Exception? exception = null)
    {
        var sanitizedMessage = InkGlideDiagnosticsService.SanitizeText(message);
        var sanitizedEx = exception is null ? null : InkGlideDiagnosticsService.SanitizeText(exception.ToString());
        var nowStr = DateTimeOffset.Now.ToString("yyyy/MM/dd HH:mm:ss");
        var shortCategory = ShortenCategory(category);

        var plainLine = sanitizedEx is null
            ? $"{nowStr} [{GetPlainLevel(level)}] {shortCategory}: {sanitizedMessage}"
            : $"{nowStr} [{GetPlainLevel(level)}] {shortCategory}: {sanitizedMessage} | {exception!.GetType().Name}: {InkGlideDiagnosticsService.SanitizeText(exception.Message)}";

        lock (WriteLock)
        {
            if (RecentLogs.Count >= MaxRecentLogs)
            {
                RecentLogs.Dequeue();
            }
            RecentLogs.Enqueue(plainLine);

            if (!IsAttached)
            {
                return;
            }

            try
            {
                Console.Write(AnsiDim);
                Console.Write(nowStr);
                Console.Write(AnsiSep);
                Console.Write(GetColoredLevel(level));
                Console.Write(AnsiSep);
                Console.Write(AnsiCategory);
                Console.Write(shortCategory);
                Console.Write(AnsiSep);
                Console.Write(sanitizedMessage);
                Console.WriteLine(AnsiReset);

                if (!string.IsNullOrEmpty(sanitizedEx))
                {
                    Console.Write(AnsiException);
                    Console.WriteLine(sanitizedEx);
                    Console.Write(AnsiReset);
                }
            }
            catch
            {
                // 控制台不可写时不干扰主进程。
            }
        }
    }

    public static IReadOnlyList<string> SnapshotRecentLogs(int maxCount = 30)
    {
        lock (WriteLock)
        {
            if (RecentLogs.Count == 0)
            {
                return [];
            }

            var skip = Math.Max(0, RecentLogs.Count - maxCount);
            return RecentLogs.Skip(skip).ToArray();
        }
    }

    private static string ShortenCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return "InkGlide";
        }

        var lastDot = category.LastIndexOf('.');
        return lastDot >= 0 && lastDot < category.Length - 1
            ? category[(lastDot + 1)..]
            : category;
    }

    private static string GetPlainLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => "trce",
        LogLevel.Debug => "dbug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "fail",
        LogLevel.Critical => "crit",
        _ => "info"
    };

    private static string GetColoredLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => "\x1b[38;2;150;150;150mtrce\x1b[0m",
        LogLevel.Debug => "\x1b[38;2;130;130;130mdbug\x1b[0m",
        LogLevel.Information => "\x1b[38;2;74;222;128minfo\x1b[0m",
        LogLevel.Warning => "\x1b[38;2;250;204;21mwarn\x1b[0m",
        LogLevel.Error => "\x1b[38;2;255;255;255;48;2;185;28;28mfail\x1b[0m",
        LogLevel.Critical => "\x1b[38;2;255;255;255;48;2;220;38;38mcrit\x1b[0m",
        _ => "\x1b[38;2;74;222;128minfo\x1b[0m"
    };
}

public sealed class InkGlideConsoleLoggerProvider(Func<DiagnosticLogLevel> levelProvider) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new ConsoleLogger(categoryName, levelProvider);

    public void Dispose()
    {
    }

    private sealed class ConsoleLogger(string category, Func<DiagnosticLogLevel> levelProvider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel)
        {
            if (InkGlideBuildInfo.IsDebugBuild)
            {
                return logLevel >= LogLevel.Debug;
            }

            var min = levelProvider() switch
            {
                DiagnosticLogLevel.Debug => LogLevel.Debug,
                DiagnosticLogLevel.Warning => LogLevel.Warning,
                _ => LogLevel.Information
            };
            return logLevel >= min;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            DebugConsoleService.WriteLog(logLevel, category, formatter(state, exception), exception);
        }
    }
}

/// <summary>
/// 将 Avalonia 框架内部警告与异常同步输出至 InkGlide 调试控制台。
/// </summary>
public sealed class InkGlideAvaloniaLogSink : ILogSink
{
    public bool IsEnabled(LogEventLevel level, string area) =>
        level >= LogEventLevel.Warning;

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
    {
        DebugConsoleService.WriteLog(MapLevel(level), $"Avalonia.{area}", messageTemplate);
    }

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        string formatted;
        try
        {
            var sb = new StringBuilder(messageTemplate);
            if (propertyValues.Length > 0)
            {
                sb.Append(" [").Append(string.Join(", ", propertyValues.Select(v => v?.ToString() ?? "null"))).Append(']');
            }
            formatted = sb.ToString();
        }
        catch
        {
            formatted = messageTemplate;
        }

        DebugConsoleService.WriteLog(MapLevel(level), $"Avalonia.{area}", formatted);
    }

    private static LogLevel MapLevel(LogEventLevel level) => level switch
    {
        LogEventLevel.Verbose => LogLevel.Trace,
        LogEventLevel.Debug => LogLevel.Debug,
        LogEventLevel.Information => LogLevel.Information,
        LogEventLevel.Warning => LogLevel.Warning,
        LogEventLevel.Error => LogLevel.Error,
        LogEventLevel.Fatal => LogLevel.Critical,
        _ => LogLevel.Information
    };
}
