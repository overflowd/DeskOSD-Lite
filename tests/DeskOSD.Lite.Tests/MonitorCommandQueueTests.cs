using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.Tests;

public sealed class MonitorCommandQueueTests
{
    [Fact]
    public async Task EnqueueCoalescedWrite_CoalescesIntermediateValuesAndWritesLatest()
    {
        await using var queue = new MonitorCommandQueue(TimeSpan.FromMilliseconds(10), maxRetries: 0);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writtenValues = new List<ushort>();

        // Hold the worker busy so subsequent writes coalesce in the queue
        var blocker = queue.EnqueueAsync(_ =>
        {
            gate.Task.GetAwaiter().GetResult();
            return true;
        });

        var t1 = queue.EnqueueCoalescedWriteAsync(0x10, 20, v => { writtenValues.Add(v); return true; });
        var t2 = queue.EnqueueCoalescedWriteAsync(0x10, 45, v => { writtenValues.Add(v); return true; });
        var t3 = queue.EnqueueCoalescedWriteAsync(0x10, 80, v => { writtenValues.Add(v); return true; });

        gate.SetResult();
        await Task.WhenAll(blocker, t1, t2, t3);

        Assert.Single(writtenValues);
        Assert.Equal((ushort)80, writtenValues[0]);
        Assert.True(await t1);
        Assert.True(await t2);
        Assert.True(await t3);
    }

    [Fact]
    public async Task EnqueueAsync_RetriesTransientFailureUpToMaxRetries()
    {
        await using var queue = new MonitorCommandQueue(TimeSpan.Zero, maxRetries: 2, retryDelay: TimeSpan.FromMilliseconds(1));
        var attempts = 0;

        var result = await queue.EnqueueAsync(
            _ =>
            {
                attempts++;
                return attempts >= 3;
            },
            isTransientFailure: ok => !ok);

        Assert.True(result);
        Assert.Equal(3, attempts);
    }
}
