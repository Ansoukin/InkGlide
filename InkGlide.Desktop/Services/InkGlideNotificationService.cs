using Avalonia.Threading;
using InkGlide.Core.Models;
using InkGlide.Core.Services;
using InkGlide.Desktop.Views;

namespace InkGlide.Desktop.Services;

public enum InkGlideNotificationSeverity
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Recovery = 3
}

public sealed class InkGlideNotificationService : IDisposable
{
    private readonly InkGlideSettingsService _settingsService;
    private readonly InkGlideFabricBusService _fabricBus;
    private NotificationToastWindow? _toastWindow;

    public nint ActiveToastHwnd =>
        _toastWindow is { IsVisible: true }
            ? _toastWindow.TryGetPlatformHandle()?.Handle ?? nint.Zero
            : nint.Zero;

    public InkGlideNotificationService(
        InkGlideSettingsService settingsService,
        InkGlideFabricBusService fabricBus)
    {
        _settingsService = settingsService;
        _fabricBus = fabricBus;
    }

    public async Task NotifyAsync(
        string title,
        string? message = null,
        InkGlideNotificationSeverity severity = InkGlideNotificationSeverity.Info,
        int durationMs = 3600)
    {
        var settings = _settingsService.Current;
        if (settings.NotificationRouteMode == NotificationRouteMode.Silent)
        {
            return;
        }

        var allowHostGateway = settings.NotificationRouteMode == NotificationRouteMode.AutoPreferHost &&
                               settings.FabricBusEnabled &&
                               _fabricBus.IsConnected;

        if (allowHostGateway)
        {
            var hostRes = await _fabricBus.NotifyHostAsync(title, message, durationMs).ConfigureAwait(false);
            if (hostRes is { Accepted: true })
            {
                return;
            }
        }

        ShowBuiltInToast(title, message, severity, durationMs);
    }

    public void ShowInteractiveCard(
        string title,
        string? message,
        InkGlideNotificationSeverity severity,
        string primaryActionText,
        Action primaryAction,
        string? secondaryActionText = null,
        Action? secondaryAction = null,
        Action? onDismissed = null,
        bool sticky = true,
        int durationMs = 10000,
        string? tag = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            EnsureWindow().ShowToast(
                title,
                message,
                severity,
                durationMs,
                primaryActionText,
                primaryAction,
                secondaryActionText,
                secondaryAction,
                onDismissed,
                sticky,
                tag);
        });
    }

    public void DismissByTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_toastWindow is { IsVisible: true } win &&
                string.Equals(win.ActiveTag, tag, StringComparison.Ordinal))
            {
                win.DismissSilently();
            }
        });
    }

    private void ShowBuiltInToast(
        string title,
        string? message,
        InkGlideNotificationSeverity severity,
        int durationMs)
    {
        Dispatcher.UIThread.Post(() =>
        {
            EnsureWindow().ShowToast(title, message, severity, durationMs);
        });
    }

    private NotificationToastWindow EnsureWindow()
    {
        if (_toastWindow is null)
        {
            _toastWindow = new NotificationToastWindow();
            _toastWindow.Closed += (_, _) => _toastWindow = null;
        }
        return _toastWindow;
    }

    public void Dispose()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _toastWindow?.Close();
            _toastWindow = null;
        });
    }
}
