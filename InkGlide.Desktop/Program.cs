using Avalonia;
using InkGlide.Core.Cli;
using InkGlide.Core.Ipc;

namespace InkGlide.Desktop;

internal static class Program
{
    public static InkGlideLaunchOptions InitialLaunchOptions { get; private set; } = new();
    public static SingleInstancePipeService? SingleInstanceService { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        InitialLaunchOptions = InkGlideLaunchOptions.Parse(args);
        var singleInstance = new SingleInstancePipeService();
        var isPrimary = singleInstance
            .TryAcquirePrimaryOrForwardAsync(InitialLaunchOptions)
            .GetAwaiter()
            .GetResult();

        if (!isPrimary)
        {
            singleInstance.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return;
        }

        SingleInstanceService = singleInstance;

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            TryWriteFatalCrashLog(ex);
            throw;
        }
        finally
        {
            singleInstance.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void TryWriteFatalCrashLog(Exception ex)
    {
        try
        {
            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkGlide",
                "Logs");
            Directory.CreateDirectory(logDir);
            var file = Path.Combine(logDir, $"fatal-{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(file, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // 忽略写崩溃日志失败。
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
