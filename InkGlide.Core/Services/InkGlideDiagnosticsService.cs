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
    private static readonly Regex UserPathRegex = new(
        @"[A-Za-z]:\\Users\\[^\\/\r\n]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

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
            options.AutoSessionTracking = false;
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

        var result = UserPathRegex.Replace(input, @"<UserHome>");
        var userName = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 2)
        {
            result = result.Replace(userName, "<User>", StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    private static SentryEvent? StripSensitiveData(SentryEvent sentryEvent, SentryHint hint)
    {
        sentryEvent.User = new SentryUser();
        sentryEvent.ServerName = null;

        if (sentryEvent.Message?.Formatted is { } formatted)
        {
            sentryEvent.Message = new SentryMessage { Formatted = SanitizeText(formatted) };
        }

        foreach (var key in sentryEvent.Extra.Keys.ToArray())
        {
            if (key.Contains("roster", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("student", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("board", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("uink", StringComparison.OrdinalIgnoreCase))
            {
                sentryEvent.SetExtra(key, "<redacted>");
            }
        }

        return sentryEvent;
    }

    public void Dispose()
    {
        _sentryHandle?.Dispose();
        _sentryHandle = null;
    }
}

/// <summary>
/// 轻量滚动文件日志提供程序（按日切片并自动脱敏本机用户路径）。
/// </summary>
public sealed class InkGlideFileLoggerProvider : ILoggerProvider
{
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
            sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
              .Append(" [").Append(logLevel).Append("] ")
              .Append(category).Append(": ")
              .AppendLine(message);
            if (exception is not null)
            {
                sb.AppendLine(InkGlideDiagnosticsService.SanitizeText(exception.ToString()));
            }

            var filePath = Path.Combine(logsDir, $"inkglide-{DateTime.Now:yyyyMMdd}.log");
            lock (writeLock)
            {
                try
                {
                    Directory.CreateDirectory(logsDir);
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
