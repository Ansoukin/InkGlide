using SkiaSharp;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 跨渲染线程安全的 SKBitmap 引用计数包装，防止 UI 线程释放位图时渲染线程正在读取原生句柄。
/// </summary>
public sealed class RetainedSkBitmap
{
    private SKBitmap? _bitmap;
    private int _refCount = 1;

    public RetainedSkBitmap(SKBitmap bitmap)
    {
        _bitmap = bitmap;
    }

    public Lease? TryAcquireLease()
    {
        while (true)
        {
            var current = Volatile.Read(ref _refCount);
            if (current <= 0)
            {
                return null;
            }

            if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
            {
                var bmp = Volatile.Read(ref _bitmap);
                if (bmp is null || bmp.Handle == nint.Zero)
                {
                    Release();
                    return null;
                }

                return new Lease(this, bmp);
            }
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refCount) == 0)
        {
            var bmp = Interlocked.Exchange(ref _bitmap, null);
            bmp?.Dispose();
        }
    }

    public sealed class Lease : IDisposable
    {
        private RetainedSkBitmap? _owner;
        public SKBitmap Bitmap { get; }

        internal Lease(RetainedSkBitmap owner, SKBitmap bitmap)
        {
            _owner = owner;
            Bitmap = bitmap;
        }

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.Release();
        }
    }
}
