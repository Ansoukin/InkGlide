using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace InkGlide.Ppt.Providers;

/// <summary>
/// PowerPoint EApplication 原始 IDispatch 事件接口声明：
/// 保留完整 IDispatch 槽位但所有参数维持原始指针，禁止 CLR 把事件 VARIANT 中的窗口对象物化为额外 RCW，
/// 从根源消除关闭 PowerPoint 后残留 POWERPNT.EXE 僵尸进程的顽疾。
/// </summary>
[ComImport]
[ComVisible(true)]
[Guid("914934C2-5A91-11CF-8700-00AA0060263B")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRawApplicationEvents
{
    [PreserveSig]
    int GetTypeInfoCount(out uint count);

    [PreserveSig]
    int GetTypeInfo(uint index, uint locale, out nint typeInfo);

    [PreserveSig]
    int GetIDsOfNames(ref Guid iid, nint names, uint count, uint locale, nint ids);

    [PreserveSig]
    int Invoke(
        int dispId,
        ref Guid iid,
        uint locale,
        ushort flags,
        nint parameters,
        nint result,
        nint exception,
        nint argumentError);
}

[SupportedOSPlatform("windows")]
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
internal sealed class RawApplicationEventSink : IRawApplicationEvents, ICustomQueryInterface
{
    private static readonly Guid ApplicationEventsIid = new("914934C2-5A91-11CF-8700-00AA0060263B");
    private static readonly Guid IDispatchIid = new("00020400-0000-0000-C000-000000000046");

    private Action<int>? _onDispId;

    public RawApplicationEventSink(Action<int> onDispId)
    {
        _onDispId = onDispId;
    }

    public void Deactivate() => Interlocked.Exchange(ref _onDispId, null);

    public CustomQueryInterfaceResult GetInterface(ref Guid iid, out nint pointer)
    {
        pointer = nint.Zero;
        if (iid != ApplicationEventsIid && iid != IDispatchIid)
        {
            return CustomQueryInterfaceResult.NotHandled;
        }

        pointer = Marshal.GetComInterfaceForObject(this, typeof(IRawApplicationEvents), CustomQueryInterfaceMode.Ignore);
        return CustomQueryInterfaceResult.Handled;
    }

    public int GetTypeInfoCount(out uint count)
    {
        count = 0;
        return 0;
    }

    public int GetTypeInfo(uint index, uint locale, out nint typeInfo)
    {
        typeInfo = nint.Zero;
        return unchecked((int)0x80004001);
    }

    public int GetIDsOfNames(ref Guid iid, nint names, uint count, uint locale, nint ids) =>
        unchecked((int)0x80020006);

    public int Invoke(
        int dispId,
        ref Guid iid,
        uint locale,
        ushort flags,
        nint parameters,
        nint result,
        nint exception,
        nint argumentError)
    {
        try
        {
            var cb = Volatile.Read(ref _onDispId);
            cb?.Invoke(dispId);
        }
        catch
        {
            // COM 回调内严禁向宿主 PowerPoint 进程抛出托管异常。
        }
        return 0;
    }
}

/// <summary>
/// 原始 COM 连接点租约，严格配对 Advise / Unadvise 与 FinalReleaseComObject。
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class RawComEventConnection : IDisposable
{
    private static readonly Guid ApplicationEventsIid = new("914934C2-5A91-11CF-8700-00AA0060263B");

    private IConnectionPoint? _point;
    private RawApplicationEventSink? _sink;
    private int _cookie;
    private bool _disposed;

    public static RawComEventConnection? TryAttach(object application, Action<int> onDispId)
    {
        IConnectionPoint? point = null;
        try
        {
            if (application is not IConnectionPointContainer container)
            {
                return null;
            }

            var iid = ApplicationEventsIid;
            container.FindConnectionPoint(ref iid, out point);
            if (point is null)
            {
                return null;
            }

            var sink = new RawApplicationEventSink(onDispId);
            point.Advise(sink, out var cookie);
            var conn = new RawComEventConnection
            {
                _point = point,
                _sink = sink,
                _cookie = cookie
            };
            point = null;
            return conn;
        }
        catch
        {
            if (point is not null)
            {
                try { Marshal.FinalReleaseComObject(point); } catch { }
            }
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _sink?.Deactivate();
        _sink = null;

        if (_point is not null)
        {
            try
            {
                if (_cookie != 0)
                {
                    _point.Unadvise(_cookie);
                }
            }
            catch
            {
                // PowerPoint 进程已退出时静默忽略断连错误。
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(_point); } catch { }
                _point = null;
                _cookie = 0;
            }
        }
    }
}
