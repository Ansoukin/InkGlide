using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using InkGlide.Ppt.Models;

namespace InkGlide.Ppt.Providers;

/// <summary>
/// 晚期绑定 COM 辅助方法集：零 Office PIA 依赖，每次调用后及时显式 FinalReleaseComObject 临时子对象。
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LateBoundPptComHelper
{
    public const int PpSlideShowPointerArrow = 1;
    public const int PpSlideShowPointerPen = 2;

    public static object? GetProperty(object target, string name)
    {
        try
        {
            return target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);
        }
        catch
        {
            return null;
        }
    }

    public static bool SetProperty(object target, string name, object? value)
    {
        try
        {
            target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, [value]);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static object? InvokeMethod(object target, string name, params object?[]? args)
    {
        try
        {
            return target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);
        }
        catch
        {
            return null;
        }
    }

    public static void SafeRelease(object? comObj)
    {
        if (comObj is null) return;
        try
        {
            if (Marshal.IsComObject(comObj))
            {
                Marshal.FinalReleaseComObject(comObj);
            }
        }
        catch
        {
            // 忽略已失效代理的释放异常。
        }
    }

    public static bool HasRunningPresentationHostProcess(out bool hasWps)
    {
        hasWps = false;
        var hasPpt = false;
        try
        {
            if (Process.GetProcessesByName("POWERPNT").Length > 0) hasPpt = true;
            if (Process.GetProcessesByName("wpp").Length > 0) hasWps = true;
        }
        catch
        {
            // 忽略进程查询异常。
        }

        return hasPpt || hasWps;
    }

    /// <summary>
    /// 从 PowerPoint 或 WPS Application 对象提取当前放映快照（用完即放全部中间 COM 对象）。
    /// </summary>
    public static bool TryReadSlideshowFromApplication(
        object app,
        string providerName,
        bool isWps,
        out PptSlideshowState state)
    {
        state = PptSlideshowState.Inactive;
        object? windows = null;
        object? activeWindow = null;
        object? view = null;
        object? slide = null;
        object? presentation = null;
        object? slides = null;

        try
        {
            windows = GetProperty(app, "SlideShowWindows");
            if (windows is null) return false;

            var countObj = GetProperty(windows, "Count");
            var count = countObj is int c ? c : Convert.ToInt32(countObj ?? 0);
            if (count <= 0) return false;

            activeWindow = InvokeMethod(windows, "Item", 1);
            if (activeWindow is null) return false;

            view = GetProperty(activeWindow, "View");
            if (view is null) return false;

            var posObj = GetProperty(view, "CurrentShowPosition");
            var pos = posObj is int p ? p : Convert.ToInt32(posObj ?? 1);

            int? slideId = null;
            slide = GetProperty(view, "Slide");
            if (slide is not null)
            {
                var idObj = GetProperty(slide, "SlideID");
                if (idObj is int sid && sid > 0) slideId = sid;
            }

            var presName = string.Empty;
            var totalSlides = Math.Max(1, pos);
            presentation = GetProperty(activeWindow, "Presentation");
            if (presentation is not null)
            {
                presName = GetProperty(presentation, "Name")?.ToString() ?? string.Empty;
                slides = GetProperty(presentation, "Slides");
                if (slides is not null)
                {
                    var totalObj = GetProperty(slides, "Count");
                    totalSlides = Math.Max(1, Convert.ToInt32(totalObj ?? totalSlides));
                }
            }

            var pointerTypeObj = GetProperty(view, "PointerType");
            var pointerType = pointerTypeObj is int pt ? pt : 0;
            var nativeAnnotationActive = pointerType == PpSlideShowPointerPen;

            state = new PptSlideshowState(
                IsActive: true,
                ProviderName: providerName,
                PresentationName: presName,
                CurrentPosition: Math.Max(1, pos),
                TotalSlides: totalSlides,
                SlideId: slideId,
                ShowSessionRevision: 0,
                IsWps: isWps,
                NativeAnnotationDetected: nativeAnnotationActive);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(slides);
            SafeRelease(presentation);
            SafeRelease(slide);
            SafeRelease(view);
            SafeRelease(activeWindow);
            SafeRelease(windows);
        }
    }

    public static bool TryExecuteViewCommand(object app, Action<object> command)
    {
        object? windows = null;
        object? activeWindow = null;
        object? view = null;
        try
        {
            windows = GetProperty(app, "SlideShowWindows");
            if (windows is null) return false;
            var count = Convert.ToInt32(GetProperty(windows, "Count") ?? 0);
            if (count <= 0) return false;
            activeWindow = InvokeMethod(windows, "Item", 1);
            if (activeWindow is null) return false;
            view = GetProperty(activeWindow, "View");
            if (view is null) return false;

            command(view);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(view);
            SafeRelease(activeWindow);
            SafeRelease(windows);
        }
    }
}

/// <summary>
/// 第 1 级主力提供者：基于 Win32 ROT（Running Object Table）遍历 + 多开优先级打分 +
/// 原始 IDispatch 事件槽，支持 PowerPoint 与 WPS 演示且零 VSTO、零僵尸进程残留。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RotDispatchPptProvider : IPptLinkProvider
{
    private static readonly string[] SupportedExtensions = [".pptx", ".ppt", ".ppsx", ".pps", ".pptm", ".dps", ".dpt"];

    private object? _cachedApp;
    private bool _cachedIsWps;
    private RawComEventConnection? _eventConnection;
    private readonly Action? _onRawComEventPulse;

    public string ProviderName => _cachedIsWps ? "ROT 精准联动 (WPS 演示)" : "ROT 精准联动 (PowerPoint)";

    public RotDispatchPptProvider(Action? onRawComEventPulse = null)
    {
        _onRawComEventPulse = onRawComEventPulse;
    }

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(int reserved, out IBindCtx ppbc);

    public bool TryProbeSlideshow(out PptSlideshowState state)
    {
        state = PptSlideshowState.Inactive;
        if (!LateBoundPptComHelper.HasRunningPresentationHostProcess(out _))
        {
            ReleaseComResources();
            return false;
        }

        if (_cachedApp is not null)
        {
            if (LateBoundPptComHelper.TryReadSlideshowFromApplication(_cachedApp, ProviderName, _cachedIsWps, out state))
            {
                return true;
            }

            // 缓存对象已退出放映或失效，释放后重新扫描 ROT
            ReleaseComResources();
        }

        if (!TryAcquireBestApplicationFromRot(out var app, out var isWps))
        {
            return false;
        }

        _cachedApp = app;
        _cachedIsWps = isWps;
        if (!isWps)
        {
            _eventConnection = RawComEventConnection.TryAttach(app, _ => _onRawComEventPulse?.Invoke());
        }

        if (LateBoundPptComHelper.TryReadSlideshowFromApplication(_cachedApp, ProviderName, _cachedIsWps, out state))
        {
            return true;
        }

        ReleaseComResources();
        return false;
    }

    public bool TryNextSlide() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "Next"));

    public bool TryPreviousSlide() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "Previous"));

    public bool TryGoToSlide(int slidePosition) =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "GotoSlide", Math.Max(1, slidePosition)));

    public bool TryEndSlideshow() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "Exit"));

    public bool TryTakeoverNativeAnnotation() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v =>
            LateBoundPptComHelper.SetProperty(v, "PointerType", LateBoundPptComHelper.PpSlideShowPointerArrow));

    public void ReleaseComResources()
    {
        _eventConnection?.Dispose();
        _eventConnection = null;
        LateBoundPptComHelper.SafeRelease(_cachedApp);
        _cachedApp = null;
        _cachedIsWps = false;
    }

    public void Dispose() => ReleaseComResources();

    private static bool TryAcquireBestApplicationFromRot(out object bestApp, out bool bestIsWps)
    {
        bestApp = null!;
        bestIsWps = false;

        IRunningObjectTable? rot = null;
        IEnumMoniker? enumMoniker = null;
        IBindCtx? bindCtx = null;

        object? winnerApp = null;
        var winnerScore = -1;
        var winnerIsWps = false;

        try
        {
            if (GetRunningObjectTable(0, out rot) != 0 || rot is null) return false;
            if (CreateBindCtx(0, out bindCtx) != 0 || bindCtx is null) return false;

            rot.EnumRunning(out enumMoniker);
            if (enumMoniker is null) return false;

            var monikers = new IMoniker[1];
            while (enumMoniker.Next(1, monikers, nint.Zero) == 0)
            {
                var moniker = monikers[0];
                object? rotObj = null;
                object? candidateApp = null;
                try
                {
                    moniker.GetDisplayName(bindCtx, null, out var displayName);
                    if (string.IsNullOrWhiteSpace(displayName) || !LooksLikePresentationMoniker(displayName))
                    {
                        continue;
                    }

                    rot.GetObject(moniker, out rotObj);
                    if (rotObj is null) continue;

                    // ROT 项通常是 Presentation 文档本身，取其 Application 属性；若已是 Application 则直接使用
                    var appProp = LateBoundPptComHelper.GetProperty(rotObj, "Application");
                    if (appProp is not null)
                    {
                        candidateApp = appProp;
                    }
                    else if (LateBoundPptComHelper.GetProperty(rotObj, "SlideShowWindows") is not null)
                    {
                        candidateApp = rotObj;
                        rotObj = null; // 转移所有权给 candidateApp
                    }
                    else
                    {
                        continue;
                    }

                    var appName = LateBoundPptComHelper.GetProperty(candidateApp, "Name")?.ToString() ?? string.Empty;
                    var isWps = appName.Contains("WPS", StringComparison.OrdinalIgnoreCase) ||
                                displayName.EndsWith(".dps", StringComparison.OrdinalIgnoreCase) ||
                                displayName.EndsWith(".dpt", StringComparison.OrdinalIgnoreCase);

                    // 多开课件优先级打分：正在放映 (+100) > 窗口活跃 (+20) > 普通打开 (+5)
                    var score = 5;
                    var showWins = LateBoundPptComHelper.GetProperty(candidateApp, "SlideShowWindows");
                    if (showWins is not null)
                    {
                        try
                        {
                            var count = Convert.ToInt32(LateBoundPptComHelper.GetProperty(showWins, "Count") ?? 0);
                            if (count > 0) score += 100;
                        }
                        finally
                        {
                            LateBoundPptComHelper.SafeRelease(showWins);
                        }
                    }

                    if (score > winnerScore)
                    {
                        LateBoundPptComHelper.SafeRelease(winnerApp);
                        winnerApp = candidateApp;
                        candidateApp = null; // 转移所有权
                        winnerScore = score;
                        winnerIsWps = isWps;
                    }
                }
                catch
                {
                    // 忽略单个无法访问的 ROT 对象。
                }
                finally
                {
                    LateBoundPptComHelper.SafeRelease(candidateApp);
                    LateBoundPptComHelper.SafeRelease(rotObj);
                    LateBoundPptComHelper.SafeRelease(moniker);
                }
            }

            if (winnerApp is not null && winnerScore >= 100)
            {
                bestApp = winnerApp;
                bestIsWps = winnerIsWps;
                winnerApp = null;
                return true;
            }

            return false;
        }
        finally
        {
            LateBoundPptComHelper.SafeRelease(winnerApp);
            LateBoundPptComHelper.SafeRelease(enumMoniker);
            LateBoundPptComHelper.SafeRelease(bindCtx);
            LateBoundPptComHelper.SafeRelease(rot);
        }
    }

    private static bool LooksLikePresentationMoniker(string displayName)
    {
        foreach (var ext in SupportedExtensions)
        {
            if (displayName.Contains(ext, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return displayName.Contains("PowerPoint", StringComparison.OrdinalIgnoreCase) ||
               displayName.Contains("kwpp", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// 第 2 级回退提供者：当精简版 WPS 或异常注册表未写入文档 ROT 项时，
/// 通过 GetActiveObject("PowerPoint.Application" / "kwpp.Application") 晚期绑定连接。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ActiveObjectComPptProvider : IPptLinkProvider
{
    private object? _cachedApp;
    private bool _cachedIsWps;

    public string ProviderName => _cachedIsWps ? "COM 活跃对象回退 (WPS)" : "COM 活跃对象回退 (PowerPoint)";

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, nint pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

    public bool TryProbeSlideshow(out PptSlideshowState state)
    {
        state = PptSlideshowState.Inactive;
        if (!LateBoundPptComHelper.HasRunningPresentationHostProcess(out var hasWps))
        {
            ReleaseComResources();
            return false;
        }

        if (_cachedApp is not null)
        {
            if (LateBoundPptComHelper.TryReadSlideshowFromApplication(_cachedApp, ProviderName, _cachedIsWps, out state))
            {
                return true;
            }
            ReleaseComResources();
        }

        var progIds = hasWps
            ? new[] { ("kwpp.Application", true), ("PowerPoint.Application", false) }
            : new[] { ("PowerPoint.Application", false), ("kwpp.Application", true) };

        foreach (var (progId, isWps) in progIds)
        {
            if (TryGetActiveComObject(progId, out var app) && app is not null)
            {
                if (LateBoundPptComHelper.TryReadSlideshowFromApplication(app, ProviderName, isWps, out state))
                {
                    _cachedApp = app;
                    _cachedIsWps = isWps;
                    return true;
                }
                LateBoundPptComHelper.SafeRelease(app);
            }
        }

        return false;
    }

    public bool TryNextSlide() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "Next"));

    public bool TryPreviousSlide() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "Previous"));

    public bool TryGoToSlide(int slidePosition) =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "GotoSlide", Math.Max(1, slidePosition)));

    public bool TryEndSlideshow() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v => LateBoundPptComHelper.InvokeMethod(v, "Exit"));

    public bool TryTakeoverNativeAnnotation() =>
        _cachedApp is not null &&
        LateBoundPptComHelper.TryExecuteViewCommand(_cachedApp, v =>
            LateBoundPptComHelper.SetProperty(v, "PointerType", LateBoundPptComHelper.PpSlideShowPointerArrow));

    public void ReleaseComResources()
    {
        LateBoundPptComHelper.SafeRelease(_cachedApp);
        _cachedApp = null;
        _cachedIsWps = false;
    }

    public void Dispose() => ReleaseComResources();

    private static bool TryGetActiveComObject(string progId, out object? obj)
    {
        obj = null;
        try
        {
            if (CLSIDFromProgID(progId, out var clsid) != 0) return false;
            return GetActiveObject(ref clsid, nint.Zero, out obj) == 0 && obj is not null;
        }
        catch
        {
            return false;
        }
    }
}
