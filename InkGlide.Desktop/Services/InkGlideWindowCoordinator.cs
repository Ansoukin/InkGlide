using Avalonia.Controls;
using InkGlide.Desktop.Views;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Services;

public enum InkGlideWorkspaceScene
{
    Desktop = 0,
    FullscreenBoard = 1
}

public enum InkGlideWindowTier
{
    NormalAppWindow = 0,
    DesktopCanvas = 1,
    FullscreenStage = 2,
    DesktopFloatingChrome = 3,
    ElevatedUtility = 4,
    SystemNotification = 5
}

// 统一管理桌面态与全屏白板/展台态的窗口显隐隔离及 6 层优先级栈，避免各窗口各自争抢 Topmost。
public sealed class InkGlideWindowCoordinator
{
    private readonly Func<AnnotationCanvasWindow?> _getAnnotationWindow;
    private readonly Func<FloatingToolbarWindow?> _getToolbarWindow;
    private readonly Func<WhiteboardWindow?> _getWhiteboardWindow;
    private readonly Func<PptControlsOverlayWindow?> _getPptControlsWindow;
    private readonly Func<PptResumeDialogWindow?> _getPptResumeDialog;
    private readonly Func<SettingsWindow?> _getSettingsWindow;
    private readonly Func<FRandomMainWindow?> _getFRandomMainWindow;
    private readonly Func<FRandomSettingsWindow?>? _getFRandomSettingsWindow;
    private readonly Func<FRandomMiniFloatWindow?> _getFRandomMiniFloat;
    private readonly Func<FRandomResultOverlayWindow?> _getFRandomResultOverlay;
    private readonly Func<nint> _getNotificationToastHwnd;
    private readonly Func<DevBuildWatermarkWindow?>? _getDevWatermarkWindow;

    private bool _toolbarWasVisibleBeforeBoard;
    private bool _pptControlsWasVisibleBeforeBoard;

    public InkGlideWorkspaceScene CurrentScene { get; private set; } = InkGlideWorkspaceScene.Desktop;

    public InkGlideWindowCoordinator(
        Func<AnnotationCanvasWindow?> getAnnotationWindow,
        Func<FloatingToolbarWindow?> getToolbarWindow,
        Func<WhiteboardWindow?> getWhiteboardWindow,
        Func<PptControlsOverlayWindow?> getPptControlsWindow,
        Func<PptResumeDialogWindow?> getPptResumeDialog,
        Func<SettingsWindow?> getSettingsWindow,
        Func<FRandomMainWindow?> getFRandomMainWindow,
        Func<FRandomMiniFloatWindow?> getFRandomMiniFloat,
        Func<FRandomResultOverlayWindow?> getFRandomResultOverlay,
        Func<nint> getNotificationToastHwnd,
        Func<DevBuildWatermarkWindow?>? getDevWatermarkWindow = null,
        Func<FRandomSettingsWindow?>? getFRandomSettingsWindow = null)
    {
        _getAnnotationWindow = getAnnotationWindow;
        _getToolbarWindow = getToolbarWindow;
        _getWhiteboardWindow = getWhiteboardWindow;
        _getPptControlsWindow = getPptControlsWindow;
        _getPptResumeDialog = getPptResumeDialog;
        _getSettingsWindow = getSettingsWindow;
        _getFRandomMainWindow = getFRandomMainWindow;
        _getFRandomSettingsWindow = getFRandomSettingsWindow;
        _getFRandomMiniFloat = getFRandomMiniFloat;
        _getFRandomResultOverlay = getFRandomResultOverlay;
        _getNotificationToastHwnd = getNotificationToastHwnd;
        _getDevWatermarkWindow = getDevWatermarkWindow;
    }

    public bool IsFullscreenBoardActive =>
        CurrentScene == InkGlideWorkspaceScene.FullscreenBoard &&
        _getWhiteboardWindow() is { IsVisible: true };

    public void EnterFullscreenBoardScene()
    {
        var toolbar = _getToolbarWindow();
        if (CurrentScene != InkGlideWorkspaceScene.FullscreenBoard)
        {
            _toolbarWasVisibleBeforeBoard = toolbar is { IsVisible: true };
            _pptControlsWasVisibleBeforeBoard = _getPptControlsWindow() is { IsVisible: true };
        }

        CurrentScene = InkGlideWorkspaceScene.FullscreenBoard;

        // 进入全屏白板/展台时挂起桌面悬浮栏、二级弹层与桌面批注层，避免叠在白板底栏上方。
        toolbar?.SuspendForFullscreenScene();
        _getAnnotationWindow()?.SuspendForFullscreenScene();
        if (_getPptControlsWindow() is { IsVisible: true } ppt)
        {
            ppt.Hide();
        }
        _getPptResumeDialog()?.DismissSilently();

        SyncContextualUtilityElevation(elevate: true);
        RestackAll();
    }

    public void ExitFullscreenBoardScene()
    {
        CurrentScene = InkGlideWorkspaceScene.Desktop;

        SyncContextualUtilityElevation(elevate: false);

        _getAnnotationWindow()?.ResumeFromFullscreenScene();
        var toolbar = _getToolbarWindow();
        if (toolbar is not null && _toolbarWasVisibleBeforeBoard)
        {
            toolbar.ResumeFromFullscreenScene();
        }

        if (_pptControlsWasVisibleBeforeBoard && _getPptControlsWindow() is { } ppt)
        {
            ppt.Show();
        }

        _toolbarWasVisibleBeforeBoard = false;
        _pptControlsWasVisibleBeforeBoard = false;

        RestackAll();
    }

    public void RestackAll()
    {
        var orderedTopMost = new List<nint>(8);

        void AddIfVisible(nint hwnd)
        {
            if (hwnd != nint.Zero && Win32WindowHelper.IsWindowVisible(hwnd) && !orderedTopMost.Contains(hwnd))
            {
                orderedTopMost.Add(hwnd);
            }
        }

        void AddWindowIfVisible(Window? w)
        {
            if (w is not { IsVisible: true }) return;
            var h = w.TryGetPlatformHandle()?.Handle ?? nint.Zero;
            AddIfVisible(h);
        }

        // Tier 5: 系统级提醒胶囊与开发构建穿透水印
        AddWindowIfVisible(_getDevWatermarkWindow?.Invoke());
        AddIfVisible(_getNotificationToastHwnd());

        // Tier 4: 高优先级浮窗、确认对话框与全屏场景下被提升的工具窗口
        AddWindowIfVisible(_getPptResumeDialog());
        AddWindowIfVisible(_getFRandomResultOverlay());
        AddWindowIfVisible(_getFRandomMiniFloat());

        var inBoard = CurrentScene == InkGlideWorkspaceScene.FullscreenBoard;
        if (inBoard)
        {
            AddWindowIfVisible(_getSettingsWindow());
            AddWindowIfVisible(_getFRandomSettingsWindow?.Invoke());
            AddWindowIfVisible(_getFRandomMainWindow());

            // Tier 2: 全屏白板/展台舞台，强制确保桌面悬浮栏不残留显示
            var toolbar = _getToolbarWindow();
            if (toolbar is { IsVisible: true })
            {
                toolbar.SuspendForFullscreenScene();
            }
            AddWindowIfVisible(_getWhiteboardWindow());
        }
        else
        {
            // Tier 3: 桌面悬浮控件（二级弹层 > 主悬浮栏 > PPT 翻页控件）
            var toolbar = _getToolbarWindow();
            AddIfVisible(toolbar?.ActiveFlyoutHwnd ?? nint.Zero);
            AddWindowIfVisible(toolbar);
            AddWindowIfVisible(_getPptControlsWindow());

            // Tier 1: 透明桌面批注层
            AddWindowIfVisible(_getAnnotationWindow());
        }

        if (orderedTopMost.Count == 0)
        {
            return;
        }

        var flags = Win32WindowHelper.SwpNoMove | Win32WindowHelper.SwpNoSize | Win32WindowHelper.SwpNoActivate;
        var prev = Win32WindowHelper.HwndTopMost;
        foreach (var hwnd in orderedTopMost)
        {
            Win32WindowHelper.SetWindowPos(hwnd, prev, 0, 0, 0, 0, flags);
            prev = hwnd;
        }
    }

    private void SyncContextualUtilityElevation(bool elevate)
    {
        if (_getSettingsWindow() is { IsVisible: true } settings)
        {
            settings.PresentWithContextZOrder(elevate);
        }
        if (_getFRandomSettingsWindow?.Invoke() is { IsVisible: true } frandomSettings)
        {
            frandomSettings.PresentWithContextZOrder(elevate);
        }
        if (_getFRandomMainWindow() is { IsVisible: true } frandom)
        {
            frandom.Topmost = elevate;
            var h = frandom.TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (h != nint.Zero && !elevate)
            {
                Win32WindowHelper.SetWindowPos(
                    h,
                    Win32WindowHelper.HwndNoTopMost,
                    0, 0, 0, 0,
                    Win32WindowHelper.SwpNoMove | Win32WindowHelper.SwpNoSize | Win32WindowHelper.SwpNoActivate);
            }
        }
    }
}
