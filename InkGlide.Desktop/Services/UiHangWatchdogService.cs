using System.Diagnostics;
using System.Globalization;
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
    private volatile bool _isHung;
    private int _disposed;

    public bool IsHung => _isHung;

    public void Start()
    {
        if (Volatile.Read(ref _disposed) != 0 || _watchdogThread is not null)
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
        var token = _cts.Token;

        while (!token.IsCancellationRequested)
        {
            try
            {
                if (token.WaitHandle.WaitOne(PollIntervalMs))
                {
                    break;
                }

                // 调试器命中断点期间暂停看门狗，避免误报。
                if (Debugger.IsAttached)
                {
                    _isHung = false;
                    warnedForCurrentFreeze = false;
                    reportedForCurrentFreeze = false;
                    continue;
                }

                // 使用无需释放句柄的 TaskCompletionSource，避免退出等待后 UI 线程回调触发 ObjectDisposedException。
                var probeAck = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var sw = Stopwatch.StartNew();

                try
                {
                    Dispatcher.UIThread.Post(() => probeAck.TrySetResult(true), DispatcherPriority.Send);
                }
                catch
                {
                    continue;
                }

                while (!probeAck.Task.Wait(500, token))
                {
                    if (Debugger.IsAttached)
                    {
                        break;
                    }

                    var elapsedMs = sw.ElapsedMilliseconds;
                    if (elapsedMs >= WarnThresholdMs)
                    {
                        _isHung = true;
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

                if (probeAck.Task.IsCompletedSuccessfully)
                {
                    if (warnedForCurrentFreeze)
                    {
                        DebugConsoleService.WriteLog(
                            LogLevel.Information,
                            "UiHangWatchdog",
                            $"UI 线程已恢复响应（本次卡顿耗时 {sw.ElapsedMilliseconds / 1000.0:0.1} 秒）。");
                    }

                    _isHung = false;
                    warnedForCurrentFreeze = false;
                    reportedForCurrentFreeze = false;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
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

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var suffix = Guid.NewGuid().ToString("N")[..6];
            var reportPath = Path.Combine(logDir, $"hang-{stamp}-{Environment.ProcessId}-{suffix}.log");
            var sb = new StringBuilder();
            sb.AppendLine($"应用版本: InkGlide {InkGlideBuildInfo.DisplayVersion}");
            sb.AppendLine($"发生时间: {DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)}");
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
                    sb.AppendLine(InkGlideDiagnosticsService.SanitizeText(line));
                }
            }

            var reportText = sb.ToString();
            File.WriteAllText(reportPath, reportText, new UTF8Encoding(false));

            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = false
                };
                psi.ArgumentList.Add("--crash-report");
                psi.ArgumentList.Add(reportPath);
                psi.ArgumentList.Add("--hung-pid");
                psi.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
                Process.Start(psi);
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

        try
        {
            _cts.Cancel();
        }
        catch
        {
            // 忽略重复取消。
        }

        var thread = _watchdogThread;
        if (thread is not null && thread.IsAlive && Thread.CurrentThread != thread)
        {
            try
            {
                thread.Join(TimeSpan.FromMilliseconds(1500));
            }
            catch
            {
                // 忽略等待超时。
            }
        }

        _cts.Dispose();
    }
}
