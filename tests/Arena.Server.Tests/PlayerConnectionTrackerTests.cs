using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arena.Server.Tests;

public class PlayerConnectionTrackerTests
{
    private static (PlayerConnectionTracker Tracker, ChannelReader<Command> Reader) CreateTracker(
        TimeSpan? gracePeriod = null,
        TimeSpan? pollInterval = null)
    {
        var channel = Channel.CreateUnbounded<Command>();
        var tracker = new PlayerConnectionTracker(
            channel.Writer,
            NullLogger<PlayerConnectionTracker>.Instance,
            gracePeriod ?? TimeSpan.FromMilliseconds(100),
            pollInterval ?? TimeSpan.FromMilliseconds(20));
        return (tracker, channel.Reader);
    }

    private static async Task<Command?> ReadWithTimeoutAsync(ChannelReader<Command> reader, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            return await reader.ReadAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    [Fact]
    public async Task ClosingOneOfTwoConnections_DoesNotEnqueueDisconnect()
    {
        var (tracker, reader) = CreateTracker();
        await tracker.StartAsync(CancellationToken.None);

        try
        {
            tracker.OnConnected(playerId: 1, "conn-a");
            tracker.OnConnected(playerId: 1, "conn-b");
            tracker.OnDisconnected(playerId: 1, "conn-a");

            var cmd = await ReadWithTimeoutAsync(reader, TimeSpan.FromMilliseconds(250));
            Assert.Null(cmd);
        }
        finally
        {
            await tracker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ReconnectingBeforeGracePeriod_CancelsDisconnect()
    {
        var (tracker, reader) = CreateTracker(
            gracePeriod: TimeSpan.FromMilliseconds(180),
            pollInterval: TimeSpan.FromMilliseconds(20));
        await tracker.StartAsync(CancellationToken.None);

        try
        {
            tracker.OnConnected(playerId: 7, "conn-1");
            tracker.OnDisconnected(playerId: 7, "conn-1");

            await Task.Delay(60);
            tracker.OnConnected(playerId: 7, "conn-2");

            var cmd = await ReadWithTimeoutAsync(reader, TimeSpan.FromMilliseconds(350));
            Assert.Null(cmd);
        }
        finally
        {
            await tracker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task StayingDisconnectedPastGracePeriod_EnqueuesDisconnectPlayerCommandOnce()
    {
        var (tracker, reader) = CreateTracker(
            gracePeriod: TimeSpan.FromMilliseconds(80),
            pollInterval: TimeSpan.FromMilliseconds(20));
        await tracker.StartAsync(CancellationToken.None);

        try
        {
            tracker.OnConnected(playerId: 42, "conn-1");
            tracker.OnDisconnected(playerId: 42, "conn-1");

            var cmd = await ReadWithTimeoutAsync(reader, TimeSpan.FromSeconds(1));
            var disconnect = Assert.IsType<DisconnectPlayerCommand>(cmd);
            Assert.Equal(42, disconnect.PlayerId);

            var second = await ReadWithTimeoutAsync(reader, TimeSpan.FromMilliseconds(150));
            Assert.Null(second);
        }
        finally
        {
            await tracker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task StoppingBeforeGracePeriod_CancelsCleanlyWithoutEnqueuing()
    {
        var (tracker, reader) = CreateTracker(
            gracePeriod: TimeSpan.FromMilliseconds(250),
            pollInterval: TimeSpan.FromMilliseconds(20));
        await tracker.StartAsync(CancellationToken.None);

        tracker.OnConnected(playerId: 9, "conn-1");
        tracker.OnDisconnected(playerId: 9, "conn-1");

        await tracker.StopAsync(CancellationToken.None);

        var cmd = await ReadWithTimeoutAsync(reader, TimeSpan.FromMilliseconds(350));
        Assert.Null(cmd);
    }

    [Fact]
    public async Task DuplicateOrUnknownDisconnect_IsIgnored()
    {
        var (tracker, reader) = CreateTracker(
            gracePeriod: TimeSpan.FromMilliseconds(80),
            pollInterval: TimeSpan.FromMilliseconds(20));
        await tracker.StartAsync(CancellationToken.None);

        try
        {
            // Never connected
            tracker.OnDisconnected(playerId: 5, "unknown");

            // Connect then disconnect a different connectionId
            tracker.OnConnected(playerId: 6, "conn-live");
            tracker.OnDisconnected(playerId: 6, "conn-other");

            var cmd = await ReadWithTimeoutAsync(reader, TimeSpan.FromMilliseconds(250));
            Assert.Null(cmd);
        }
        finally
        {
            await tracker.StopAsync(CancellationToken.None);
        }
    }
}
