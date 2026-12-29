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

    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Mutex? _instanceMutex;
    private Task? _listenTask;

    public bool IsPrimaryInstance { get; private set; }
    public event Action<InkGlideLaunchOptions>? SecondaryLaunchReceived;

    public SingleInstancePipeService()
    {
        var sid = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        var hash = SuiteProtocolConstants.ComputeShortHash8(SuiteProtocolConstants.ResolveCurrentUserSid());
        _pipeName = $"{PipePrefix}.{sid}.{hash}";
    }

    /// <summary>
    /// 尝试抢占主实例互斥锁；若已有实例运行则直接转发命令行参数并返回 false。
    /// </summary>
    public async Task<bool> TryAcquirePrimaryOrForwardAsync(
        InkGlideLaunchOptions options,
        CancellationToken cancellationToken = default)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, name: $@"Local\{_pipeName}", out var createdNew);
        if (createdNew)
        {
            IsPrimaryInstance = true;
            _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token), _cts.Token);
            return true;
        }

        IsPrimaryInstance = false;
        try
        {
            await using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            await client.ConnectAsync(1500, cancellationToken).ConfigureAwait(false);
            var payload = JsonSerializer.SerializeToUtf8Bytes(options);
            await client.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await client.FlushAsync(cancellationToken).ConfigureAwait(false);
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
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var ms = new MemoryStream();
                await server.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
                if (ms.Length == 0)
                {
                    continue;
                }

                var json = Encoding.UTF8.GetString(ms.ToArray());
                var parsed = JsonSerializer.Deserialize<InkGlideLaunchOptions>(json);
                if (parsed is not null)
                {
                    SecondaryLaunchReceived?.Invoke(parsed);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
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

        if (IsPrimaryInstance)
        {
            try
            {
                _instanceMutex?.ReleaseMutex();
            }
            catch
            {
                // 忽略非持有线程释放。
            }
        }

        _instanceMutex?.Dispose();
        _cts.Dispose();
    }
}
