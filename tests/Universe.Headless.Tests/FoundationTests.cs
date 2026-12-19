using System.Threading.Channels;
using Universe.Simulation;
using Universe.Streaming;

namespace Universe.Headless.Tests;

public sealed class FoundationTests
{
    [Fact]
    public void FixedStepIsIndependentOfElapsedTimePartition()
    {
        var whole = new FixedStepClock(60, 60);
        var partitioned = new FixedStepClock(60, 60);
        List<SimulationTick> wholeTicks = [];
        List<SimulationTick> partitionedTicks = [];

        whole.Advance(TimeSpan.FromSeconds(1), wholeTicks.Add);
        for (int i = 0; i < 100; i++)
            partitioned.Advance(TimeSpan.FromMilliseconds(10), partitionedTicks.Add);

        Assert.Equal(60, wholeTicks.Count);
        Assert.Equal(wholeTicks, partitionedTicks);
        Assert.Equal(1, whole.Current.Seconds);
    }

    [Fact]
    public void FixedStepBudgetsCatchUpAndRetainsBacklog()
    {
        var clock = new FixedStepClock(60, 2);
        List<SimulationTick> ticks = [];
        Assert.Equal(2, clock.Advance(TimeSpan.FromMilliseconds(70), ticks.Add));
        Assert.Equal(2, clock.Advance(TimeSpan.Zero, ticks.Add));
        Assert.Equal(0, clock.Advance(TimeSpan.Zero, ticks.Add));
        Assert.Equal(new long[] { 1, 2, 3, 4 }, ticks.Select(tick => tick.Index));
    }

    [Fact]
    public async Task BoundedQueueRejectsOverflowAndDrainsAfterCompletion()
    {
        var jobs = new BoundedJobQueue<int>(2);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.True(jobs.TryEnqueue(1));
        Assert.True(jobs.TryEnqueue(2));
        Assert.False(jobs.TryEnqueue(3));
        Assert.Equal(1, await jobs.DequeueAsync(timeout.Token));
        Assert.True(jobs.TryEnqueue(3));

        jobs.Complete();
        Assert.False(jobs.TryEnqueue(4));
        Assert.Equal(2, await jobs.DequeueAsync(timeout.Token));
        Assert.Equal(3, await jobs.DequeueAsync(timeout.Token));
        await Assert.ThrowsAsync<ChannelClosedException>(() => jobs.DequeueAsync(timeout.Token).AsTask());
    }

    [Fact]
    public async Task WaitingForWorkCanBeCancelledWithoutClosingQueue()
    {
        var jobs = new BoundedJobQueue<int>(1);
        using var cancellation = new CancellationTokenSource();
        Task<int> waiting = jobs.DequeueAsync(cancellation.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.True(jobs.TryEnqueue(4));
        Assert.Equal(4, await jobs.DequeueAsync(timeout.Token));
    }
}
