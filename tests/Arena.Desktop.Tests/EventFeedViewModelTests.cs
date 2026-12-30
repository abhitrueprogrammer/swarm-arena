using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Tests;

public sealed class EventFeedViewModelTests
{
    private const int LocalPlayerId = 1;

    private sealed class FakeConnection : IArenaConnectionService
    {
        public ConnectionState State => ConnectionState.Connected;
        public event Action<ConnectionState>? StateChanged { add { } remove { } }
        public event Action<Exception?>? Closed { add { } remove { } }
        public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
        public event Action<LeaderboardEntry[]>? LeaderboardReceived { add { } remove { } }
        public event Action<string>? MessageReceived;

        public void PublishTick(int tick, IReadOnlyList<Event> events, params EntitySnapshot[] entities) =>
            TickReceived?.Invoke(new GridSnapshot(32, 32, entities) { Tick = tick }, events);

        public void PublishMessage(string message) => MessageReceived?.Invoke(message);

        public Task ConnectAsync(string serverUrl, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task SpawnAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task MoveAsync(int entityId, Direction direction, CancellationToken ct = default) => Task.CompletedTask;
        public Task AttackAsync(int entityId, Direction direction, CancellationToken ct = default) => Task.CompletedTask;
        public Task SkipAsync(int entityId, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static (EventFeedViewModel Feed, ArenaViewModel Arena, FakeConnection Connection, BotRunnerService Runner) CreateSut()
    {
        var connection = new FakeConnection();
        var arena = new ArenaViewModel(connection) { LocalPlayerId = LocalPlayerId };
        var runner = new BotRunnerService(connection, new StrategyRegistry([]));
        var feed = new EventFeedViewModel(arena, connection, runner);
        return (feed, arena, connection, runner);
    }

    private static List<EventFeedItem> VisibleItems(EventFeedViewModel feed) =>
        feed.FilteredItems.Cast<EventFeedItem>().ToList();

    [Fact]
    public async Task AllFilter_ShowsMilestonesAndMessages_HidesHitsAndActionCancelled()
    {
        var (feed, arena, connection, runner) = CreateSut();
        await using var _ = runner;

        connection.PublishTick(
            10,
            [
                new MatchStarted(123, 1),
                new EntityJoined(10, 5, LocalPlayerId, 1, 2),
                new EntityHitEvent(10, 5, 6, 10, LocalPlayerId, 2),
                new ActionCancelled(10, 5, LocalPlayerId, "MoveCommand", "Target position (1, 3) is already occupied."),
                new EntityDeathEvent(10, 6, [5], 2, [LocalPlayerId], 0, 0),
                new EntityRespawned(10, 6, 4, 4),
                new EntityRemoved(10, 6),
                new MatchEnded(10, [LocalPlayerId], 1)
            ]);
        arena.DrainPendingTicks();
        connection.PublishMessage("Server notice");

        var items = VisibleItems(feed);
        Assert.Equal(7, items.Count);
        Assert.DoesNotContain(items, i => i.Text.StartsWith("Entity hit:", StringComparison.Ordinal));
        Assert.DoesNotContain(items, i => i.Category == EventFeedCategory.Cancelled);
        Assert.Contains(items, i => i.Text.StartsWith("Match started:", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Text.StartsWith("Entity joined:", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Text.StartsWith("Entity death:", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Text.StartsWith("Entity respawned:", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Text.StartsWith("Entity removed:", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Text.StartsWith("Match ended:", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Text == "Server notice");
    }

    [Fact]
    public async Task KillsFilter_ShowsDeathsAndMatchesOnly_ExcludesHits()
    {
        var (feed, arena, connection, runner) = CreateSut();
        await using var _ = runner;

        connection.PublishTick(
            12,
            [
                new MatchStarted(1, 1),
                new EntityHitEvent(12, 5, 6, 10, LocalPlayerId, 2),
                new EntityDeathEvent(12, 6, [5], 2, [LocalPlayerId], 0, 0),
                new EntityJoined(12, 7, 2, 0, 0),
                new MatchEnded(12, [LocalPlayerId], 1)
            ]);
        arena.DrainPendingTicks();

        feed.SetFilterCommand.Execute("KillsAndMatches");
        var items = VisibleItems(feed);

        Assert.Equal(3, items.Count);
        Assert.All(items, i => Assert.True(i.Category is EventFeedCategory.Kill or EventFeedCategory.Match));
    }

    [Fact]
    public async Task MineFilter_ExcludesActionCancelled()
    {
        var (feed, arena, connection, runner) = CreateSut();
        await using var _ = runner;

        var owned = new EntitySnapshot(5, LocalPlayerId, 1, 2, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);
        connection.PublishTick(
            20,
            [
                new ActionCancelled(20, 5, LocalPlayerId, "MoveCommand", "Movement contested by another entity."),
                new EntityDeathEvent(20, 6, [5], 2, [LocalPlayerId], 0, 0)
            ],
            owned);
        arena.DrainPendingTicks();

        feed.SetFilterCommand.Execute("Mine");
        var items = VisibleItems(feed);

        var single = Assert.Single(items);
        Assert.Equal(EventFeedCategory.Kill, single.Category);
    }

    [Fact]
    public async Task WarningsFilter_ShowsActionCancelled()
    {
        var (feed, arena, connection, runner) = CreateSut();
        await using var _ = runner;

        var owned = new EntitySnapshot(5, LocalPlayerId, 1, 2, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);
        connection.PublishTick(
            20,
            [
                new EntityJoined(20, 9, 2, 3, 3),
                new ActionCancelled(20, 5, LocalPlayerId, "MoveCommand", "Blocked"),
                new ActionCancelled(20, 5, LocalPlayerId, "AttackCommand", "No target")
            ],
            owned);
        arena.DrainPendingTicks();

        feed.SetFilterCommand.Execute("Warnings");
        var items = VisibleItems(feed);

        Assert.Equal(2, items.Count);
        Assert.All(items, i => Assert.Equal(EventFeedCategory.Cancelled, i.Category));
        Assert.All(items, i => Assert.True(i.IsMine));
        Assert.Equal("Action cancelled: entityId=5, commandType=MoveCommand, reason=Blocked", items[0].Text);
        Assert.Equal("Action cancelled: entityId=5, commandType=AttackCommand, reason=No target", items[1].Text);
    }

    [Fact]
    public async Task EntityRemoved_UsesTrackedOwnershipForIsMine_IncludingSameTickJoinAndAfterPriorTick()
    {
        var (feed, arena, connection, runner) = CreateSut();
        await using var _ = runner;

        var owned = new EntitySnapshot(5, LocalPlayerId, 1, 2, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);
        connection.PublishTick(10, [], owned);
        arena.DrainPendingTicks();

        // Remove entity 5 (seen previously), join+remove entity 7 in the same batch, remove enemy entity 9.
        connection.PublishTick(
            11,
            [
                new EntityRemoved(11, 5),
                new EntityJoined(11, 7, LocalPlayerId, 3, 3),
                new EntityRemoved(11, 7),
                new EntityRemoved(11, 9)
            ]);
        arena.DrainPendingTicks();

        // Subsequent events for removed entity 5 should no longer be marked as mine.
        connection.PublishTick(12, [new EntityRespawned(12, 5, 1, 1)]);
        arena.DrainPendingTicks();

        var items = VisibleItems(feed);
        Assert.True(items.Single(i => i.Text == "Entity removed: entityId=5").IsMine);
        Assert.True(items.Single(i => i.Text == "Entity removed: entityId=7").IsMine);
        Assert.False(items.Single(i => i.Text == "Entity removed: entityId=9").IsMine);
        Assert.False(items.Single(i => i.Text == "Entity respawned: entityId=5, x=1, y=1").IsMine);
    }

    [Fact]
    public async Task ClearForLogout_ClearsItemsAndOwnedEntityIds()
    {
        var (feed, arena, connection, runner) = CreateSut();
        await using var _ = runner;

        var owned = new EntitySnapshot(5, LocalPlayerId, 1, 2, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);
        connection.PublishTick(10, [new EntityJoined(10, 5, LocalPlayerId, 1, 2)], owned);
        arena.DrainPendingTicks();
        Assert.NotEmpty(VisibleItems(feed));

        feed.ClearForLogout();
        Assert.Empty(VisibleItems(feed));

        connection.PublishTick(11, [new EntityRemoved(11, 5)]);
        arena.DrainPendingTicks();
        var item = Assert.Single(VisibleItems(feed));
        Assert.False(item.IsMine);
    }

    [Fact]
    public async Task PowerUpEvents_FormatAndFilterInAllAndMine_CastAndMapLifecycleEventsAreSkipped()
    {
        var (feed, arena, connection, runner) = CreateSut();
        await using var _ = runner;

        var owned = new EntitySnapshot(5, LocalPlayerId, 1, 2, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);
        var enemy = new EntitySnapshot(6, 2, 4, 4, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);

        connection.PublishTick(
            40,
            [
                // Skipped events (must NOT appear or fall through to "-")
                new PowerUpSpawned(40, 0, PowerUpType.WhirlwindBlade, 10, 10),
                new PowerUpExpired(40, 1, PowerUpType.RepairKit, 2, 2),
                new PiercingLanceFired(40, 5, LocalPlayerId, 1, 2, 31, 2),
                new WhirlwindSwung(40, 5, LocalPlayerId, 1, 2),
                new ShockwaveDetonated(40, 5, LocalPlayerId, 10, 10, GameRules.ShockwaveRadius),

                // Shown events
                new PowerUpPicked(40, 2, PowerUpType.PiercingLance, 5, LocalPlayerId, 1, 2, PowerUpType.WhirlwindBlade),
                new PowerUpPicked(40, 3, PowerUpType.RepairKit, 6, 2, 4, 4),
                new BuffExpired(40, 5, LocalPlayerId, PowerUpType.PiercingLance),
                new BuffExpired(40, 6, 2, PowerUpType.ReflectShield)
            ],
            owned,
            enemy);
        arena.DrainPendingTicks();

        var allItems = VisibleItems(feed);
        Assert.Equal(4, allItems.Count);
        Assert.DoesNotContain(allItems, i => i.Text == "-");
        Assert.All(allItems, i => Assert.Equal(EventFeedCategory.Info, i.Category));

        var minePicked = allItems[0];
        Assert.True(minePicked.IsMine);
        Assert.Contains("PiercingLance", minePicked.Text);
        Assert.Contains("WhirlwindBlade", minePicked.Text); // ReplacedBuff included

        var enemyPicked = allItems[1];
        Assert.False(enemyPicked.IsMine);
        Assert.Contains("RepairKit", enemyPicked.Text);

        var mineExpired = allItems[2];
        Assert.True(mineExpired.IsMine);
        Assert.Contains("PiercingLance", mineExpired.Text);

        var enemyExpired = allItems[3];
        Assert.False(enemyExpired.IsMine);
        Assert.Contains("ReflectShield", enemyExpired.Text);

        feed.SetFilterCommand.Execute("Mine");
        var mineItems = VisibleItems(feed);
        Assert.Equal(2, mineItems.Count);
        Assert.All(mineItems, i => Assert.True(i.IsMine));
    }
}
