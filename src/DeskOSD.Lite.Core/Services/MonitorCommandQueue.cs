namespace DeskOSD.Lite.Core.Services;

public sealed class MonitorCommandQueue : IAsyncDisposable
{
    private readonly TimeSpan _commandPacing;
    private readonly int _maxRetries;
    private readonly TimeSpan _retryDelay;
    private readonly object _sync = new();
    private readonly Queue<IQueueItem> _items = new();
    private readonly Dictionary<byte, CoalescedWriteItem> _pendingCoalesced = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Task _workerTask;
    private bool _disposed;

    public MonitorCommandQueue(TimeSpan commandPacing, int maxRetries = 2, TimeSpan? retryDelay = null)
    {
        _commandPacing = commandPacing < TimeSpan.Zero ? TimeSpan.Zero : commandPacing;
        _maxRetries = Math.Max(0, maxRetries);
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(40);
        _workerTask = Task.Run(ProcessLoopAsync);
    }

    public Task<T> EnqueueAsync<T>(
        Func<CancellationToken, T> operation,
        Func<T, bool>? isTransientFailure = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        var item = new StandardWorkItem<T>(operation, isTransientFailure, cancellationToken);
        lock (_sync)
        {
            if (_disposed)
            {
                return Task.FromCanceled<T>(new CancellationToken(canceled: true));
            }

            _items.Enqueue(item);
        }

        _signal.Release();
        return item.Completion.Task;
    }

    public Task<bool> EnqueueCoalescedWriteAsync(
        byte vcpCode,
        ushort value,
        Func<ushort, bool> writeAction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writeAction);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<bool>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var enqueuedNew = false;

        lock (_sync)
        {
            if (_disposed)
            {
                return Task.FromCanceled<bool>(new CancellationToken(canceled: true));
            }

            if (_pendingCoalesced.TryGetValue(vcpCode, out var existing))
            {
                existing.Update(value, writeAction, tcs);
            }
            else
            {
                var item = new CoalescedWriteItem(vcpCode, value, writeAction, tcs);
                _pendingCoalesced[vcpCode] = item;
                _items.Enqueue(item);
                enqueuedNew = true;
            }
        }

        if (enqueuedNew)
        {
            _signal.Release();
        }

        return tcs.Task;
    }

    private async Task ProcessLoopAsync()
    {
        var hasExecutedAny = false;

        while (true)
        {
            try
            {
                await _signal.WaitAsync(_disposeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            IQueueItem? item;
            lock (_sync)
            {
                if (_disposed || _items.Count == 0)
                {
                    continue;
                }

                item = _items.Dequeue();
                if (item is CoalescedWriteItem coalesced)
                {
                    _pendingCoalesced.Remove(coalesced.VcpCode);
                }
            }

            if (hasExecutedAny && _commandPacing > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(_commandPacing, _disposeCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    item.Cancel();
                    break;
                }
            }

            await item.ExecuteAsync(_maxRetries, _retryDelay, _disposeCts.Token).ConfigureAwait(false);
            hasExecutedAny = true;
        }

        CancelAllPending();
    }

    private void CancelAllPending()
    {
        List<IQueueItem> remaining;
        lock (_sync)
        {
            remaining = [.. _items];
            _items.Clear();
            _pendingCoalesced.Clear();
        }

        foreach (var item in remaining)
        {
            item.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        CancelAllPending();
        _disposeCts.Cancel();

        try
        {
            await _workerTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown
        }
        finally
        {
            _signal.Dispose();
            _disposeCts.Dispose();
        }
    }

    private interface IQueueItem
    {
        Task ExecuteAsync(int maxRetries, TimeSpan retryDelay, CancellationToken queueToken);
        void Cancel();
    }

    private sealed class StandardWorkItem<T>(
        Func<CancellationToken, T> operation,
        Func<T, bool>? isTransientFailure,
        CancellationToken callerToken) : IQueueItem
    {
        public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ExecuteAsync(int maxRetries, TimeSpan retryDelay, CancellationToken queueToken)
        {
            if (callerToken.IsCancellationRequested || queueToken.IsCancellationRequested)
            {
                Cancel();
                return;
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(callerToken, queueToken);
            try
            {
                T result = default!;
                for (var attempt = 0; attempt <= maxRetries; attempt++)
                {
                    linked.Token.ThrowIfCancellationRequested();
                    result = operation(linked.Token);

                    if (isTransientFailure is null || !isTransientFailure(result) || attempt == maxRetries)
                    {
                        break;
                    }

                    if (retryDelay > TimeSpan.Zero)
                    {
                        await Task.Delay(retryDelay, linked.Token).ConfigureAwait(false);
                    }
                }

                Completion.TrySetResult(result);
            }
            catch (OperationCanceledException)
            {
                Cancel();
            }
            catch (Exception ex)
            {
                Completion.TrySetException(ex);
            }
        }

        public void Cancel() => Completion.TrySetCanceled();
    }

    private sealed class CoalescedWriteItem : IQueueItem
    {
        private readonly object _itemSync = new();
        private ushort _value;
        private Func<ushort, bool> _writeAction;
        private readonly List<TaskCompletionSource<bool>> _waiters = [];

        public byte VcpCode { get; }

        public CoalescedWriteItem(
            byte vcpCode,
            ushort value,
            Func<ushort, bool> writeAction,
            TaskCompletionSource<bool> initialWaiter)
        {
            VcpCode = vcpCode;
            _value = value;
            _writeAction = writeAction;
            _waiters.Add(initialWaiter);
        }

        public void Update(ushort value, Func<ushort, bool> writeAction, TaskCompletionSource<bool> waiter)
        {
            lock (_itemSync)
            {
                _value = value;
                _writeAction = writeAction;
                _waiters.Add(waiter);
            }
        }

        public async Task ExecuteAsync(int maxRetries, TimeSpan retryDelay, CancellationToken queueToken)
        {
            ushort value;
            Func<ushort, bool> action;
            List<TaskCompletionSource<bool>> waiters;

            lock (_itemSync)
            {
                value = _value;
                action = _writeAction;
                waiters = [.. _waiters];
            }

            if (queueToken.IsCancellationRequested)
            {
                foreach (var waiter in waiters)
                {
                    waiter.TrySetCanceled();
                }

                return;
            }

            try
            {
                var success = false;
                for (var attempt = 0; attempt <= maxRetries; attempt++)
                {
                    queueToken.ThrowIfCancellationRequested();
                    success = action(value);
                    if (success || attempt == maxRetries)
                    {
                        break;
                    }

                    if (retryDelay > TimeSpan.Zero)
                    {
                        await Task.Delay(retryDelay, queueToken).ConfigureAwait(false);
                    }
                }

                foreach (var waiter in waiters)
                {
                    waiter.TrySetResult(success);
                }
            }
            catch (OperationCanceledException)
            {
                foreach (var waiter in waiters)
                {
                    waiter.TrySetCanceled();
                }
            }
            catch (Exception ex)
            {
                foreach (var waiter in waiters)
                {
                    waiter.TrySetException(ex);
                }
            }
        }

        public void Cancel()
        {
            List<TaskCompletionSource<bool>> waiters;
            lock (_itemSync)
            {
                waiters = [.. _waiters];
            }

            foreach (var waiter in waiters)
            {
                waiter.TrySetCanceled();
            }
        }
    }
}
