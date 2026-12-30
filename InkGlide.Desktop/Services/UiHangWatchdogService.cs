using System.Diagnostics;
using System.Text;
using Avalonia.Threading;
using InkGlide.Core.Services;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Services;

/// <summary>
/// 独立后台线程 UI 线程卡死看门狗：
/// 周期性向 Avalonia UI Dispatcher 投递心跳探测；当 UI 线程卡顿超过 2.5 秒时输出警告，
/// 若持续无响应超过 8 秒（且未附加调试器），自动生成 ANR 诊断报告并拉起独立进程版 CrashWindow 接管恢复。
/// </summary>
public sealed class UiHangWatchdogService : IDisposable
{
    private const int PollIntervalMs = 1000;
    private const int WarnThresholdMs = 2500;
    private const int HangReportThresholdMs = 8000;

    private readonly CancellationTokenSource _cts = new();
    private Thread? _watchdogThread;
    private int _disposed;

    public bool IsHung { get; private set; }

    public void Start()
    {
        if (_watchdogThread is not null)
        {
            return;
        }

        _watchdogThread = new Thread(RunWatchdogLoop)
        {
            Name = "InkGlide-UiHangWatchdog",
            IsBackground = true
        };
        _watchdogThread.Start();
    }

    private void RunWatchdogLoop()
    {
        var reportedForCurrentFreeze = false;
        var warnedForCurrentFreeze = false;

        while (!_cts.IsCancellationRequested)
        {
            try
            {
                Thread.Sleep(PollIntervalMs);
                if (_cts.IsCancellationRequested)
                {
                    break;
                }

                // 调试器命中端到端断点期间暂停看门狗，避免误报。
                if (Debugger.IsAttached)
                {
                    IsHung = false;
                    warnedForCurrentFreeze = false;
                    reportedForCurrentFreeze = false;
                    continue;
                }

                using var probeAck = new ManualResetEventSlim(false);
                var sw = Stopwatch.StartNew();

                try
                {
                    Dispatcher.UIThread.Post(() => probeAck.Set(), DispatcherPriority.Send);
                }
                catch
                {
                    continue;
                }

                while (!probeAck.Wait(500, _cts.Token))
                {
                    if (Debugger.IsAttached)
                    {
                        break;
                    }

                    var elapsedMs = sw.ElapsedMilliseconds;
                    if (elapsedMs >= WarnThresholdMs)
                    {
                        IsHung = true;
                        if (!warnedForCurrentFreeze)
                        {
                            warnedForCurrentFreeze = true;
                            DebugConsoleService.WriteLog(
                                LogLevel.Warning,
                                "UiHangWatchdog",
                                $"检测到 UI 线程响应迟缓（已持续 {elapsedMs / 1000.0:0.0} 秒）...");
                        }
                    }

                    if (elapsedMs >= HangReportThresholdMs && !reportedForCurrentFreeze)
                    {
                        reportedForCurrentFreeze = true;
                        DebugConsoleService.WriteLog(
                            LogLevel.Critical,
                            "UiHangWatchdog",
                            $"UI 线程已无响应超过 {elapsedMs / 1000.0:0.0} 秒，正在启动独立进程崩溃报告窗口...");
                        LaunchOutOfProcessHangReport(elapsedMs);
                    }
                }

                if (probeAck.IsSet)
                {
                    if (warnedForCurrentFreeze)
                    {
                        DebugConsoleService.WriteLog(
                            LogLevel.Information,
                            "UiHangWatchdog",
                            $"UI 线程已恢复响应（本次卡顿耗时 {sw.ElapsedMilliseconds / 1000.0:0.1} 秒）。");
                    }

                    IsHung = false;
                    warnedForCurrentFreeze = false;
                    reportedForCurrentFreeze = false;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // 看门狗自身异常不中断主进程。
            }
        }
    }

    private static void LaunchOutOfProcessHangReport(long elapsedMs)
    {
        try
        {
            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkGlide",
                "Logs");
            Directory.CreateDirectory(logDir);

            var reportPath = Path.Combine(logDir, $"hang-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            var sb = new StringBuilder();
            sb.AppendLine($"应用版本: InkGlide {InkGlideBuildInfo.DisplayVersion}");
            sb.AppendLine($"发生时间: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}");
            sb.AppendLine($"异常来源: UI 线程无响应看门狗 (ANR · 已卡死 {elapsedMs / 1000.0:0.1} 秒)");
            sb.AppendLine($"卡死进程: PID {Environment.ProcessId}");
            sb.AppendLine($"系统环境: {Environment.OSVersion} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")}) · .NET {Environment.Version}");
            sb.AppendLine($"日志文件: {InkGlideDiagnosticsService.SanitizeText(reportPath)}");
            sb.AppendLine();
            sb.AppendLine("[诊断说明]");
            sb.AppendLine("InkGlide 主界面线程长时间未能响应系统消息（常见原因：布局/事件循环陷入递归、同步阻塞或驱动挂起）。");
            sb.AppendLine("您可以点击下方「重启应用」结束卡死进程并重新启动，或点击「忽略」继续等待原窗口恢复。");

            var recent = DebugConsoleService.SnapshotRecentLogs(36);
            if (recent.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[卡死前最近运行日志]");
                foreach (var line in recent)
                {
                    sb.AppendLine(line);
                }
            }

            var reportText = sb.ToString();
            File.WriteAllText(reportPath, reportText, new UTF8Encoding(false));

            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--crash-report \"{reportPath}\" --hung-pid {Environment.ProcessId}",
                    UseShellExecute = false
                });
            }
        }
        catch
        {
            // 忽略拉起独立报告器失败。
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        _cts.Dispose();
    }
}
