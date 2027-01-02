using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ClassIsland.Suite.Protocol;
using InkGlide.Core.Cli;

namespace InkGlide.Core.Ipc;

/// <summary>
/// 基于当前 Windows Session 与用户 SID 隔离的本地单实例管道服务，
/// 负责阻止重复进程冲突并将二次启动参数转发至已运行的 InkGlide 主实例。
/// </summary>
public sealed class SingleInstancePipeService : IAsyncDisposable
{
    public const string PipePrefix = "InkGlide.SingleInstance.v1";
    public const int MaxPayloadBytes = 64 * 1024;
    private const int IoTimeoutMs = 2000;

    private static readonly JsonSerializerOptions PipeJsonOptions = new()
    {
        MaxDepth = 16
    };

    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Mutex? _instanceMutex;
    private int _mutexOwnerThreadId = -1;
    private Task? _listenTask;

    public bool IsPrimaryInstance { get; private set; }
    public event Action<InkGlideLaunchOptions>? SecondaryLaunchReceived;

    public SingleInstancePipeService()
    {
        var sessionId = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        var hash = SuiteProtocolConstants.ComputeShortHash8(SuiteProtocolConstants.ResolveCurrentUserSid());
        _pipeName = $"{PipePrefix}.{sessionId}.{hash}";
    }

    /// <summary>
    /// 尝试抢占主实例互斥锁；若已有实例运行则转发清洗后的命令行参数并返回 false。
    /// </summary>
    public async Task<bool> TryAcquirePrimaryOrForwardAsync(
        InkGlideLaunchOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        _instanceMutex = new Mutex(initiallyOwned: true, name: $@"Local\{_pipeName}", out var createdNew);
        if (createdNew)
        {
            _mutexOwnerThreadId = Environment.CurrentManagedThreadId;
            IsPrimaryInstance = true;
            _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token), _cts.Token);
            return true;
        }

        IsPrimaryInstance = false;
        try
        {
            await using var client = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.Out,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var ioCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            ioCts.CancelAfter(IoTimeoutMs);
            await client.ConnectAsync(1500, ioCts.Token).ConfigureAwait(false);
            var payload = JsonSerializer.SerializeToUtf8Bytes(options.SanitizeForIpc(), PipeJsonOptions);
            if (payload.Length <= MaxPayloadBytes)
            {
                await client.WriteAsync(payload, ioCts.Token).ConfigureAwait(false);
                await client.FlushAsync(ioCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // 若旧实例恰好正在退出导致管道不可达，仍安全退出本次二次进程。
        }

        return false;
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readCts.CancelAfter(IoTimeoutMs);
                var payload = await ReadBoundedPayloadAsync(server, MaxPayloadBytes, readCts.Token).ConfigureAwait(false);
                if (payload is null || payload.Length == 0)
                {
                    continue;
                }

                var json = Encoding.UTF8.GetString(payload);
                var parsed = JsonSerializer.Deserialize<InkGlideLaunchOptions>(json, PipeJsonOptions);
                if (parsed is not null)
                {
                    try
                    {
                        SecondaryLaunchReceived?.Invoke(parsed.SanitizeForIpc());
                    }
                    catch
                    {
                        // 订阅者异常不得中断单实例监听循环。
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await Task.Delay(150, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    internal static async Task<byte[]?> ReadBoundedPayloadAsync(
        Stream stream,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        var total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (IsPrimaryInstance && Environment.CurrentManagedThreadId == _mutexOwnerThreadId)
        {
            try
            {
                _instanceMutex?.ReleaseMutex();
            }
            catch
            {
                // 忽略重复释放。
            }
            _mutexOwnerThreadId = -1;
        }

        try
        {
            _cts.Cancel();
        }
        catch
        {
            // 忽略取消异常。
        }

        if (_listenTask is not null)
        {
            try
            {
                await _listenTask.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }
            catch
            {
                // 忽略退出超时。
            }
        }

        _instanceMutex?.Dispose();
        _instanceMutex = null;
        _cts.Dispose();
    }
}
