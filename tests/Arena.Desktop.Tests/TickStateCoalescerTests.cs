using Arena.Contracts;
using Arena.Desktop.Services;

namespace Arena.Desktop.Tests;

public sealed class TickStateCoalescerTests
{
    private static GridSnapshot MakeSnapshot(int width) =>
        new(width, width, []);

    private static EntityRemoved MakeEvent(int tick) =>
        new(tick, tick);

    [Fact]
    public void Publish_MultipleRapidCalls_CoalescesToLatestSnapshotAndPreservesEventsInOrder()
    {
        var coalescer = new TickStateCoalescer();
        var s1 = MakeSnapshot(10);
        var s2 = MakeSnapshot(20);
        var s3 = MakeSnapshot(30);
        var e1 = MakeEvent(1);
        var e2 = MakeEvent(2);
        var e3 = MakeEvent(3);
        var e4 = MakeEvent(4);

        Assert.True(coalescer.Publish(s1, [e1]));
        Assert.False(coalescer.Publish(s2, [e2, e3]));
        Assert.False(coalescer.Publish(s3, [e4]));

        var consumed = coalescer.TryConsume(out var grid, out var events, out var dropped);

        Assert.True(consumed);
        Assert.Same(s3, grid);
        Assert.Equal([e1, e2, e3, e4], events);
        Assert.Equal(0, dropped);
    }

    [Fact]
    public void TryConsume_ListHandoff_IsolatesConsumedEventsFromSubsequentPublish()
    {
        var coalescer = new TickStateCoalescer();
        var e1 = MakeEvent(1);
        var e2 = MakeEvent(2);

        Assert.True(coalescer.Publish(MakeSnapshot(10), [e1]));
        Assert.True(coalescer.TryConsume(out _, out var firstBatch, out _));

        Assert.True(coalescer.Publish(MakeSnapshot(12), [e2]));
        Assert.Equal([e1], firstBatch);

        Assert.True(coalescer.TryConsume(out var secondGrid, out var secondBatch, out _));
        Assert.Equal(12, secondGrid!.Width);
        Assert.Equal([e2], secondBatch);
    }

    [Fact]
    public void Publish_ExceedingMaxPendingEvents_DropsOldestAndReportsDroppedCount()
    {
        var coalescer = new TickStateCoalescer();
        var batch1 = Enumerable.Range(1, 300).Select(MakeEvent).ToArray();
        var batch2 = Enumerable.Range(301, 205).Select(MakeEvent).ToArray();

        Assert.True(coalescer.Publish(MakeSnapshot(10), batch1));
        Assert.False(coalescer.Publish(MakeSnapshot(11), batch2));

        Assert.True(coalescer.TryConsume(out var grid, out var events, out var dropped));
        Assert.Equal(11, grid!.Width);
        Assert.Equal(5, dropped);
        Assert.Equal(TickStateCoalescer.MaxPendingEvents, events.Count);
        Assert.Equal(6, events[0].Tick);
        Assert.Equal(505, events[^1].Tick);

        // Dropped counter resets after TryConsume.
        Assert.True(coalescer.Publish(MakeSnapshot(12), [MakeEvent(506)]));
        Assert.True(coalescer.TryConsume(out _, out var nextEvents, out var nextDropped));
        Assert.Equal(0, nextDropped);
        Assert.Equal([MakeEvent(506)], nextEvents);
    }

    [Fact]
    public void Publish_SingleBatchExceedingCap_TruncatesToLatestMaxPendingEvents()
    {
        var coalescer = new TickStateCoalescer();
        var oversized = Enumerable.Range(1, 520).Select(MakeEvent).ToArray();

        Assert.True(coalescer.Publish(MakeSnapshot(16), oversized));

        Assert.True(coalescer.TryConsume(out _, out var events, out var dropped));
        Assert.Equal(20, dropped);
        Assert.Equal(TickStateCoalescer.MaxPendingEvents, events.Count);
        Assert.Equal(21, events[0].Tick);
        Assert.Equal(520, events[^1].Tick);
    }

    [Fact]
    public void TryConsume_WhenEmpty_ReturnsFalseWithEmptyOutputsAndResetsDrainScheduling()
    {
        var coalescer = new TickStateCoalescer();

        var consumed = coalescer.TryConsume(out var grid, out var events, out var dropped);

        Assert.False(consumed);
        Assert.Null(grid);
        Assert.Empty(events);
        Assert.Equal(0, dropped);

        // Publish after empty TryConsume must still schedule a drain.
        Assert.True(coalescer.Publish(MakeSnapshot(8), []));
    }

    [Fact]
    public void ResetDrainFlag_AllowsSubsequentPublishToScheduleDrain()
    {
        var coalescer = new TickStateCoalescer();
        var s1 = MakeSnapshot(8);
        var s2 = MakeSnapshot(9);

        Assert.True(coalescer.Publish(s1, [MakeEvent(1)]));
        Assert.False(coalescer.Publish(s1, [MakeEvent(2)]));

        coalescer.ResetDrainFlag();

        Assert.True(coalescer.Publish(s2, [MakeEvent(3)]));
        Assert.True(coalescer.TryConsume(out var grid, out var events, out var dropped));
        Assert.Same(s2, grid);
        Assert.Equal([MakeEvent(1), MakeEvent(2), MakeEvent(3)], events);
        Assert.Equal(0, dropped);
    }

    [Fact]
    public void Publish_NullArguments_ThrowsArgumentNullException()
    {
        var coalescer = new TickStateCoalescer();

        Assert.Throws<ArgumentNullException>(() => coalescer.Publish(null!, []));
        Assert.Throws<ArgumentNullException>(() => coalescer.Publish(MakeSnapshot(8), null!));
    }

    [Fact]
    public async Task ConcurrentPublishAndConsume_PreservesEventAccountingAndLatestSnapshot()
    {
        var coalescer = new TickStateCoalescer();
        const int totalPublished = 1000;
        var consumedCount = 0;
        var droppedCount = 0;
        var lastWidth = 0;
        using var producerDone = new ManualResetEventSlim(false);

        var producer = Task.Run(() =>
        {
            for (var i = 1; i <= totalPublished; i++)
            {
                coalescer.Publish(MakeSnapshot(i), [MakeEvent(i)]);
            }

            producerDone.Set();
        });

        var consumer = Task.Run(() =>
        {
            while (!producerDone.IsSet)
            {
                if (coalescer.TryConsume(out var grid, out var events, out var dropped))
                {
                    if (grid is not null)
                    {
                        lastWidth = grid.Width;
                    }

                    consumedCount += events.Count;
                    droppedCount += dropped;
                }
            }
        });

        await Task.WhenAll(producer, consumer);

        // Final drain after producer finishes.
        if (coalescer.TryConsume(out var finalGrid, out var finalEvents, out var finalDropped))
        {
            if (finalGrid is not null)
            {
                lastWidth = finalGrid.Width;
            }

            consumedCount += finalEvents.Count;
            droppedCount += finalDropped;
        }

        Assert.Equal(totalPublished, lastWidth);
        Assert.Equal(totalPublished, consumedCount + droppedCount);
    }
}
