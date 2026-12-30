using System.Diagnostics;
using System.Text;
using System.Web;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Windowing;
using InkGlide.Core.Services;
using InkGlide.Desktop.Services;

namespace InkGlide.Desktop.Views;

public sealed partial class CrashWindow : FAAppWindow
{
    private readonly bool _isCritical;
    private readonly int? _hungProcessId;
    private readonly string _crashReportText;

    public CrashWindow() : this("未知异常", allowIgnore: true, isCritical: false)
    {
    }

    public CrashWindow(
        string crashReportText,
        bool allowIgnore,
        bool isCritical,
        int? hungProcessId = null)
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 40;

        _isCritical = isCritical;
        _hungProcessId = hungProcessId;
        _crashReportText = crashReportText;

        TrySetWindowIcon();
        CrashInfoBox.Text = _crashReportText;

        if (hungProcessId is > 0)
        {
            TitleHeaderText.Text = "InkGlide 长时间无响应 ヽ(*。>Д<)o゜";
            SummaryText.Text = "检测到 InkGlide 主界面长时间失去响应，已自动由独立诊断进程接管。您可以复制下方日志用于排查，然后选择重启或退出卡死的应用。";
        }

        CriticalInfoBar.IsVisible = isCritical;
        CriticalInfoBar.IsOpen = isCritical;

        // 与 ClassFabric 一致：仅严重不可忽略异常显示「调试」按钮，普通可忽略异常不显示。
        DebugButton.IsVisible = isCritical && hungProcessId is null;
        IgnoreButton.IsVisible = allowIgnore && !isCritical;

        DebugButton.Content = CreateIconLabel(FluentIcons.OptionsRegular, "调试");
        IgnoreButton.Content = CreateIconLabel(FluentIcons.ArrowRightRegular, "忽略");
        ExitButton.Content = CreateIconLabel(FluentIcons.DismissRegular, "退出应用");
        RestartButton.Content = CreateIconLabel(FluentIcons.ArrowResetRegular, "重启应用");
        CopyButton.Content = CreateIconLabel(FluentIcons.CopyRegular, "复制");
        FeedbackButton.Content = CreateIconLabel(FluentIcons.InfoRegular, "反馈问题");
    }

    public static string BuildDiagnosticReport(Exception exception, string sourceLabel, string? fatalLogPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"应用版本: InkGlide {InkGlideBuildInfo.DisplayVersion}");
        sb.AppendLine($"发生时间: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}");
        sb.AppendLine($"异常来源: {sourceLabel}");
        sb.AppendLine($"系统环境: {Environment.OSVersion} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")}) · .NET {Environment.Version}");
        if (!string.IsNullOrWhiteSpace(fatalLogPath))
        {
            sb.AppendLine($"日志文件: {InkGlideDiagnosticsService.SanitizeText(fatalLogPath)}");
        }

        sb.AppendLine();
        sb.AppendLine("[异常详情]");
        sb.AppendLine(InkGlideDiagnosticsService.SanitizeText(exception.ToString()));

        var recent = DebugConsoleService.SnapshotRecentLogs(24);
        if (recent.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("[最近运行日志]");
            foreach (var line in recent)
            {
                sb.AppendLine(line);
            }
        }

        return sb.ToString();
    }

    private void TrySetWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://InkGlide/Assets/AppLogo.ico"));
            Icon = new Bitmap(stream);
        }
        catch
        {
            // 图标缺失时静默回退。
        }
    }

    private static StackPanel CreateIconLabel(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 5,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new TextBlock
            {
                Text = glyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center
            },
            new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            }
        }
    };

    private void TryTerminateHungProcess()
    {
        if (_hungProcessId is not > 0) return;
        try
        {
            using var proc = Process.GetProcessById(_hungProcessId.Value);
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(2000);
            }
        }
        catch
        {
            // 目标进程已退出或无权结束时忽略。
        }
    }

    private void OnDebugClick(object? sender, RoutedEventArgs e)
    {
        if (Debugger.Launch())
        {
            Close();
        }
    }

    private void OnIgnoreClick(object? sender, RoutedEventArgs e) => Close();

    private void OnExitClick(object? sender, RoutedEventArgs e)
    {
        if (_hungProcessId is > 0)
        {
            TryTerminateHungProcess();
            Close();
            Environment.Exit(0);
            return;
        }

        if (_isCritical)
        {
            Environment.Exit(1);
            return;
        }

        App.CurrentApp.ShutdownApplication();
    }

    private void OnRestartClick(object? sender, RoutedEventArgs e)
    {
        if (_hungProcessId is > 0)
        {
            TryTerminateHungProcess();
            try
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    Process.Start(new ProcessStartInfo { FileName = exePath, UseShellExecute = true });
                }
            }
            catch
            {
                // 忽略拉起新实例失败。
            }
            Close();
            Environment.Exit(0);
            return;
        }

        App.CurrentApp.RestartApplication();
    }

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard is not null)
            {
                await Clipboard.SetTextAsync(_crashReportText);
            }
            else
            {
                CrashInfoBox.Focus();
                CrashInfoBox.SelectAll();
                CrashInfoBox.Copy();
            }

            CopyButton.Content = CreateIconLabel(FluentIcons.CheckmarkFilled, "已复制");
            _ = Task.Delay(1800).ContinueWith(_ =>
                Dispatcher.UIThread.Post(() =>
                    CopyButton.Content = CreateIconLabel(FluentIcons.CopyRegular, "复制")));
        }
        catch
        {
            CrashInfoBox.Focus();
            CrashInfoBox.SelectAll();
            CrashInfoBox.Copy();
        }
    }

    private void OnFeedbackClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var snippet = _crashReportText.Length > 1500
                ? _crashReportText[..1500] + "\n...（完整详情请粘贴已复制的诊断文本）"
                : _crashReportText;
            var url = $"https://github.com/Ansoukin/InkGlide/issues/new?title={HttpUtility.UrlEncode("[崩溃反馈] InkGlide 发生错误")}&body={HttpUtility.UrlEncode($"```\n{snippet}\n```")}";
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch
        {
            // 忽略打开浏览器异常。
        }
    }
}
