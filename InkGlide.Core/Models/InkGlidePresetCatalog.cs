namespace InkGlide.Core.Models;

/// <summary>
/// OOBE 与设置页共享的一键场景预设包目录，涵盖大屏课堂、极简批注与桌面数位板三套推荐配置。
/// </summary>
public static class InkGlidePresetCatalog
{
    public sealed record PresetDescriptor(
        DevicePresetKind Kind,
        string Title,
        string Subtitle,
        string Highlights);

    public static IReadOnlyList<PresetDescriptor> Presets { get; } =
    [
        new(
            DevicePresetKind.ClassroomTouchBoard,
            "教学大屏课堂标准预设（推荐）",
            "专为 65–98 寸红外/电容教学触控大屏调优",
            "120 FPS 画布 · 断触接续 · 物理手掌擦 · 清晰胶囊柄 · 展开批注自动切笔 · 双退出按钮"),
        new(
            DevicePresetKind.MinimalClean,
            "极简纯净批注预设",
            "适合轻量化板书演示与低功耗教室 OPS",
            "60 FPS 省电画布 · 清晰胶囊柄 · FRandom 精简模式 · 保持断触接续与手掌擦"),
        new(
            DevicePresetKind.DesktopTablet,
            "桌面数位板预设",
            "专为教师办公电脑、笔记本与数位板录课调优",
            "120 FPS 硬件压感 · 极简隐身收纳 · 高亮圆点光标 · 关闭大屏手掌擦防误触")
    ];

    public static void ApplyPreset(InkGlideSettings settings, DevicePresetKind preset)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.DevicePreset = preset;

        switch (preset)
        {
            case DevicePresetKind.ClassroomTouchBoard:
                settings.ToolbarMode = ToolbarMode.ClassicBar;
                settings.ToolbarScale = 1.15;
                settings.FoldStyle = ToolbarFoldStyle.ClearCapsule;
                settings.ExitButtonLayout = ExitButtonLayout.BothBottomLeftAndCenter;
                settings.TouchReconnectEnabled = true;
                settings.PalmEraserEnabled = true;
                settings.ShapeSnapMode = ShapeSnapMode.HoldToSnap;
                settings.PressureMode = PressureInputMode.VelocitySimulated;
                settings.ScreenPenCursorStyle = CursorStyleKind.Dot;
                settings.PptEnabled = true;
                settings.PptAutoEnterPenOnExpand = true;
                settings.PerformanceUiFps = 60;
                settings.PerformanceCanvasFps = 120;
                settings.FRandomSimpleModeEnabled = false;
                break;

            case DevicePresetKind.MinimalClean:
                settings.ToolbarMode = ToolbarMode.ClassicBar;
                settings.ToolbarScale = 1.00;
                settings.FoldStyle = ToolbarFoldStyle.ClearCapsule;
                settings.ExitButtonLayout = ExitButtonLayout.BothBottomLeftAndCenter;
                settings.TouchReconnectEnabled = true;
                settings.PalmEraserEnabled = true;
                settings.ShapeSnapMode = ShapeSnapMode.HoldToSnap;
                settings.PressureMode = PressureInputMode.VelocitySimulated;
                settings.ScreenPenCursorStyle = CursorStyleKind.Dot;
                settings.PptEnabled = true;
                settings.PptAutoEnterPenOnExpand = true;
                settings.PerformanceUiFps = 60;
                settings.PerformanceCanvasFps = 60;
                settings.FRandomSimpleModeEnabled = true;
                break;

            case DevicePresetKind.DesktopTablet:
                settings.ToolbarMode = ToolbarMode.ClassicBar;
                settings.ToolbarScale = 0.95;
                settings.FoldStyle = ToolbarFoldStyle.EdgeMinimal;
                settings.ExitButtonLayout = ExitButtonLayout.CenterOnly;
                settings.TouchReconnectEnabled = false;
                settings.PalmEraserEnabled = false;
                settings.ShapeSnapMode = ShapeSnapMode.HoldToSnap;
                settings.PressureMode = PressureInputMode.HardwarePressure;
                settings.ScreenPenCursorStyle = CursorStyleKind.HighlightDot;
                settings.PptEnabled = false;
                settings.PptAutoEnterPenOnExpand = true;
                settings.PerformanceUiFps = 60;
                settings.PerformanceCanvasFps = 120;
                settings.FRandomSimpleModeEnabled = false;
                break;
        }
    }
}
