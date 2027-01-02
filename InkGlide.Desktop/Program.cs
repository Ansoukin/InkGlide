using Avalonia;
using Avalonia.Logging;
using InkGlide.Core.Cli;
using InkGlide.Core.Ipc;
using InkGlide.Desktop.Services;
using InkGlide.Platforms.Windows;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop;

internal static class Program
{
    public static InkGlideLaunchOptions InitialLaunchOptions { get; private set; } = new();
    public static SingleInstancePipeService? SingleInstanceService { get; private set; }

    public static void ReleaseSingleInstanceForRestart()
    {
        var svc = Interlocked.Exchange(ref _singleInstanceForRestart, null);
        SingleInstanceService = null;
        if (svc is null) return;
        try
        {
            svc.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch
        {
            // 忽略重启释放阶段的瞬态异常。
        }
    }

    private static SingleInstancePipeService? _singleInstanceForRestart;

    [STAThread]
    public static void Main(string[] args)
    {
        InitialLaunchOptions = InkGlideLaunchOptions.Parse(args);
        if (InitialLaunchOptions.Target == InkGlideLaunchTarget.CrashReport)
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return;
        }

        DebugConsoleService.Initialize(
            forceEnable: InitialLaunchOptions.EnableConsole,
            launchSummary: $"{InitialLaunchOptions.Target}{(InitialLaunchOptions.Portable ? " · Portable" : string.Empty)}");

        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var singleInstance = new SingleInstancePipeService();
        var isPrimary = singleInstance
            .TryAcquirePrimaryOrForwardAsync(InitialLaunchOptions)
            .GetAwaiter()
            .GetResult();

        if (!isPrimary)
        {
            DebugConsoleService.WriteLog(LogLevel.Information, "Program", "检测到已有运行实例，已转发启动参数并退出当前进程。");
            singleInstance.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return;
        }

        SingleInstanceService = singleInstance;
        _singleInstanceForRestart = singleInstance;

        try
        {
            Logger.Sink = new InkGlideAvaloniaLogSink();
            DebugConsoleService.WriteLog(LogLevel.Information, "Program", "正在启动 Avalonia 桌面运行时...");
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            var logPath = TryWriteFatalCrashLog(ex, "Program.Main");
            DebugConsoleService.WriteLog(LogLevel.Critical, "Program", "主入口发生致命未处理异常。", ex);
            Win32DebugConsoleHelper.ShowNativeFatalMessageBox(
                $"InkGlide {InkGlideBuildInfo.DisplayVersion} 启动异常",
                $"InkGlide 发生严重错误并无法继续运行。\n\n错误类型：{ex.GetType().Name}\n错误信息：{ex.Message}\n\n完整日志已写入：\n{logPath ?? "(写入失败)"}");
            throw;
        }
        finally
        {
            ReleaseSingleInstanceForRestart();
        }
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "未知域异常");
        var logPath = TryWriteFatalCrashLog(ex, "AppDomain.UnhandledException");
        DebugConsoleService.WriteLog(LogLevel.Critical, "AppDomain", "捕获全局未处理域异常。", ex);

        if (Application.Current is App app)
        {
            app.ProcessUnhandledException(ex, "AppDomain.UnhandledException", isCritical: e.IsTerminating, existingLogPath: logPath);
        }
        else if (e.IsTerminating)
        {
            Win32DebugConsoleHelper.ShowNativeFatalMessageBox(
                $"InkGlide {InkGlideBuildInfo.DisplayVersion} 严重错误",
                $"InkGlide 遇到严重错误：{ex.Message}\n\n日志路径：{logPath ?? "(写入失败)"}");
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        var ex = e.Exception.Flatten();
        var logPath = TryWriteFatalCrashLog(ex, "TaskScheduler.UnobservedTaskException");
        DebugConsoleService.WriteLog(LogLevel.Error, "TaskScheduler", "捕获未观察到的后台任务异常。", ex);

        if (Application.Current is App app)
        {
            app.ProcessUnhandledException(ex, "TaskScheduler.UnobservedTaskException", isCritical: false, existingLogPath: logPath);
        }
    }

    public static string? TryWriteFatalCrashLog(Exception ex, string source = "Unhandled")
    {
        try
        {
            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkGlide",
                "Logs");
            Directory.CreateDirectory(logDir);
            var file = Path.Combine(logDir, $"fatal-{DateTime.Now:yyyyMMdd}.log");
            var content = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{source}] [InkGlide {InkGlideBuildInfo.DisplayVersion}]{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(file, content);
            return file;
        }
        catch
        {
            return null;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
