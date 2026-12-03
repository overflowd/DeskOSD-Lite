using System.IO;
using System.IO.Pipes;
using System.Text;

namespace DeskOSD.Lite.App.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const string DefaultMutexName = @"Local\DeskOSD_Lite_SingleInstance_Mutex_v1";
    private const string DefaultPipeName = "DeskOSD_Lite_SingleInstance_Pipe_v1";

    private readonly string _mutexName;
    private readonly string _pipeName;
    private Mutex? _mutex;
    private CancellationTokenSource? _listenerCts;
    private bool _ownsMutex;
    private bool _disposed;

    public event EventHandler? ActivationRequested;

    public SingleInstanceService()
        : this(DefaultMutexName, DefaultPipeName)
    {
    }

    public SingleInstanceService(string mutexName, string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        _mutexName = mutexName;
        _pipeName = pipeName;
    }

    public bool TryAcquirePrimaryInstance()
    {
        _mutex = new Mutex(initiallyOwned: false, _mutexName);
        try
        {
            _ownsMutex = _mutex.WaitOne(0, exitContext: false);
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true;
        }

        if (!_ownsMutex)
        {
            return false;
        }

        _listenerCts = new CancellationTokenSource();
        _ = Task.Run(() => ListenLoopAsync(_listenerCts.Token));
        return true;
    }

    public void SignalPrimaryInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(timeout: 1000);
            var payload = Encoding.UTF8.GetBytes("TOGGLE");
            client.Write(payload, 0, payload.Length);
            client.Flush();
        }
        catch
        {
            // Best-effort wakeup of existing instance
        }
    }

    private async Task ListenLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                var message = await reader.ReadToEndAsync(token).ConfigureAwait(false);
                if (message.Contains("TOGGLE", StringComparison.Ordinal) || message.Contains("SHOW", StringComparison.Ordinal))
                {
                    ActivationRequested?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Keep listening if a single connection fails
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _listenerCts?.Cancel();
        _listenerCts?.Dispose();
        _listenerCts = null;

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Ignore cross-thread release during shutdown
                }
            }

            _mutex.Dispose();
            _mutex = null;
        }
    }
}
