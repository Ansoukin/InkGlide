using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using InkGlide.Core.Models;
using InkGlide.Core.Paths;
using Microsoft.Extensions.Logging;
using Sentry;

namespace InkGlide.Core.Services;

/// <summary>
/// InkGlide 结构化文件日志与 Sentry 匿名崩溃报告初始化器。
/// 隐私约束：绝不上报学生名册、抽选历史与板书路径，并在写入前自动脱敏本机用户名。
/// </summary>
public sealed class InkGlideDiagnosticsService : IDisposable
{
    private static readonly Regex WindowsUserPathRegex = new(
        @"[A-Za-z]:[\\/]+Users[\\/]+[^\\/\r\n""'<>|\s]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex UnixUserPathRegex = new(
        @"(?<![A-Za-z0-9_])/(?:home|Users)/[^/\r\n""'<>|\s]+",
        RegexOptions.Compiled);

    private static readonly Regex UncPathRegex = new(
        @"\\\\[^\\/\r\n\s""'<>|]+\\[^\\/\r\n\s""'<>|]+",
        RegexOptions.Compiled);

    private static readonly string[] SensitiveKeyTokens =
    [
        "roster", "student", "board", "uink", "password", "passwd", "secret",
        "token", "cookie", "auth", "path", "file", "avatar", "signature",
        "payload", "lottery", "frandom", "orchestr", "commandline", "args"
    ];

    private static readonly Regex? BoundedUserNameRegex = BuildUserNameRegex(Environment.UserName);

    private readonly InkGlidePathResolver _paths;
    private IDisposable? _sentryHandle;

    public InkGlideDiagnosticsService(InkGlidePathResolver paths)
    {
        _paths = paths;
    }

    public void InitializeSentry(bool enabled, string? dsn = null)
    {
        _sentryHandle?.Dispose();
        _sentryHandle = null;

#if DEBUG
        // 本地调试构建默认禁用 Sentry 上报，避免污染线上事件池。
        return;
#else
        if (!enabled || string.IsNullOrWhiteSpace(dsn))
        {
            return;
        }

        _sentryHandle = SentrySdk.Init(options =>
        {
            options.Dsn = dsn;
            options.Release = $"inkglide@{Suite.InkGlideCapabilitiesCatalog.AppVersion}";
            options.SendDefaultPii = false;
            options.IsEnvironmentUser = false;
            options.AutoSessionTracking = false;
            options.SetBeforeBreadcrumb(SanitizeBreadcrumb);
            options.SetBeforeSend(StripSensitiveData);
        });
#endif
    }

    /// <summary>
    /// 清理超过保留天数的历史日志文件。
    /// </summary>
    public void PruneExpiredLogs(int retentionDays)
    {
        try
        {
            if (!Directory.Exists(_paths.LogsDirectory))
            {
                return;
            }

            var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(retentionDays, 3, 60));
            foreach (var file in Directory.EnumerateFiles(_paths.LogsDirectory, "inkglide-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
        }
        catch
        {
            // 日志清理失败不中断主程序。
        }
    }

    public static string SanitizeText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var result = WindowsUserPathRegex.Replace(input, "<UserHome>");
        result = UnixUserPathRegex.Replace(result, "<UserHome>");
        result = UncPathRegex.Replace(result, "<UncPath>");
        if (BoundedUserNameRegex is not null)
        {
            result = BoundedUserNameRegex.Replace(result, "<User>");
        }

        return result;
    }

    internal static Breadcrumb? SanitizeBreadcrumb(Breadcrumb breadcrumb)
    {
        if (breadcrumb is null)
        {
            return null;
        }

        Dictionary<string, string>? cleanData = null;
        if (breadcrumb.Data is { Count: > 0 })
        {
            cleanData = new Dictionary<string, string>(breadcrumb.Data.Count, StringComparer.Ordinal);
            foreach (var (key, value) in breadcrumb.Data)
            {
                cleanData[key] = IsSensitiveKey(key) ? "<redacted>" : SanitizeText(value);
            }
        }

        return new Breadcrumb(
            message: SanitizeText(breadcrumb.Message),
            type: breadcrumb.Type ?? "default",
            data: cleanData,
            category: breadcrumb.Category,
            level: breadcrumb.Level);
    }

    internal static SentryEvent? StripSensitiveData(SentryEvent sentryEvent, SentryHint hint)
    {
        sentryEvent.User = new SentryUser();
        sentryEvent.ServerName = null;

        if (sentryEvent.Message is { } message)
        {
            sentryEvent.Message = new SentryMessage
            {
                Message = message.Message is null ? null : SanitizeText(message.Message),
                Formatted = message.Formatted is null ? null : SanitizeText(message.Formatted),
                Params = null
            };
        }

        if (sentryEvent.SentryExceptions is not null)
        {
            foreach (var ex in sentryEvent.SentryExceptions)
            {
                if (ex.Value is not null)
                {
                    ex.Value = SanitizeText(ex.Value);
                }

                if (ex.Stacktrace?.Frames is not null)
                {
                    foreach (var frame in ex.Stacktrace.Frames)
                    {
                        if (frame.FileName is not null)
                        {
                            frame.FileName = SanitizeText(frame.FileName);
                        }

                        if (frame.AbsolutePath is not null)
                        {
                            frame.AbsolutePath = SanitizeText(frame.AbsolutePath);
                        }
                    }
                }
            }
        }

        foreach (var (key, value) in sentryEvent.Tags.ToArray())
        {
            sentryEvent.SetTag(key, IsSensitiveKey(key) ? "<redacted>" : SanitizeText(value));
        }

        foreach (var (key, value) in sentryEvent.Extra.ToArray())
        {
            if (IsSensitiveKey(key))
            {
                sentryEvent.SetExtra(key, "<redacted>");
            }
            else if (value is string str)
            {
                sentryEvent.SetExtra(key, SanitizeText(str));
            }
        }

        return sentryEvent;
    }

    private static bool IsSensitiveKey(string key)
    {
        foreach (var token in SensitiveKeyTokens)
        {
            if (key.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static Regex? BuildUserNameRegex(string? userName)
    {
        if (string.IsNullOrWhiteSpace(userName) || userName.Trim().Length < 3)
        {
            return null;
        }

        var escaped = Regex.Escape(userName.Trim());
        return new Regex($@"(?<![A-Za-z0-9_]){escaped}(?![A-Za-z0-9_])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    }

    public void Dispose()
    {
        _sentryHandle?.Dispose();
        _sentryHandle = null;
    }
}

/// <summary>
/// 轻量滚动文件日志提供程序（按日切片、限制单日体积并自动脱敏本机用户路径）。
/// </summary>
public sealed class InkGlideFileLoggerProvider : ILoggerProvider
{
    private const long MaxDailyLogBytes = 20 * 1024 * 1024;

    private readonly string _logsDirectory;
    private readonly Func<DiagnosticLogLevel> _levelProvider;
    private readonly object _writeLock = new();

    public InkGlideFileLoggerProvider(string logsDirectory, Func<DiagnosticLogLevel> levelProvider)
    {
        _logsDirectory = logsDirectory;
        _levelProvider = levelProvider;
    }

    public ILogger CreateLogger(string categoryName) =>
        new InkGlideFileLogger(categoryName, _logsDirectory, _levelProvider, _writeLock);

    public void Dispose()
    {
    }

    private sealed class InkGlideFileLogger(
        string category,
        string logsDir,
        Func<DiagnosticLogLevel> levelProvider,
        object writeLock) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel)
        {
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

            var message = InkGlideDiagnosticsService.SanitizeText(formatter(state, exception));
            var sb = new StringBuilder();
            sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
              .Append(" [").Append(logLevel).Append("] ")
              .Append(category).Append(": ")
              .AppendLine(message);
            if (exception is not null)
            {
                sb.AppendLine(InkGlideDiagnosticsService.SanitizeText(exception.ToString()));
            }

            var filePath = Path.Combine(logsDir, $"inkglide-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");
            lock (writeLock)
            {
                try
                {
                    Directory.CreateDirectory(logsDir);
                    if (File.Exists(filePath) && new FileInfo(filePath).Length >= MaxDailyLogBytes)
                    {
                        return;
                    }

                    File.AppendAllText(filePath, sb.ToString(), Encoding.UTF8);
                }
                catch
                {
                    // 日志写入失败时静默跳过。
                }
            }
        }
    }
}
