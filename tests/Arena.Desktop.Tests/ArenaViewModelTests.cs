using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Tests;

public sealed class ArenaViewModelTests
{
    private sealed class FakeArenaConnectionService : IArenaConnectionService
    {
        public ConnectionState State => ConnectionState.Connected;

        public event Action<ConnectionState>? StateChanged { add { } remove { } }
        public event Action<Exception?>? Closed { add { } remove { } }
        public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
        public event Action<LeaderboardEntry[]>? LeaderboardReceived { add { } remove { } }
        public event Action<string>? MessageReceived { add { } remove { } }

        public void PublishTick(GridSnapshot grid, IReadOnlyList<Event>? events = null) =>
            TickReceived?.Invoke(grid, events ?? []);

        public Task ConnectAsync(string serverUrl, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task SpawnAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task MoveAsync(int entityId, Direction direction, CancellationToken ct = default) => Task.CompletedTask;
        public Task AttackAsync(int entityId, Direction direction, CancellationToken ct = default) => Task.CompletedTask;
        public Task SkipAsync(int entityId, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static GridSnapshot MakeTickSnapshot(int tick, params EntitySnapshot[] entities) =>
        new(32, 32, entities) { Tick = tick };

    private static EntitySnapshot MakeEntity(
        int id,
        int playerId = 1,
        int x = 0,
        int y = 0,
        int health = 100,
        int attackPower = 10,
        int kills = 0,
        int deaths = 0) =>
        new(id, playerId, x, y, IsAlive: health > 0, Deaths: deaths, Kills: kills, Health: health, AttackPower: attackPower);

    [Fact]
    public void Constructor_NullArenaService_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ArenaViewModel(null!));
    }

    [Fact]
    public void EntityJoined_AddsTrackedEntity_AndDoesNotOverwriteExisting()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(
            MakeTickSnapshot(10),
            [new EntityJoined(10, entityId: 7, playerId: 2, x: 4, y: 5)]);
        vm.DrainPendingTicks();

        Assert.NotNull(lastTracked);
        var added = Assert.Single(lastTracked!).Value;
        Assert.Equal(new TrackedEntity(7, 2, 4, 5, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10, DiedAtTick: null), added);

        // Update entity via snapshot, then receive duplicate EntityJoined.
        connection.PublishTick(
            MakeTickSnapshot(11, MakeEntity(7, playerId: 2, x: 9, y: 8, health: 65, attackPower: 15, kills: 3, deaths: 1)),
            []);
        vm.DrainPendingTicks();

        connection.PublishTick(
            MakeTickSnapshot(12),
            [new EntityJoined(12, entityId: 7, playerId: 2, x: 1, y: 1)]);
        vm.DrainPendingTicks();

        var existing = lastTracked![7];
        Assert.Equal(9, existing.X);
        Assert.Equal(8, existing.Y);
        Assert.Equal(65, existing.Health);
        Assert.Equal(15, existing.AttackPower);
        Assert.Equal(3, existing.Kills);
        Assert.Equal(1, existing.Deaths);
    }

    [Fact]
    public void EntityDeathEvent_KeepsDeadEntityInTrackedEntitiesWithIncrementedDeathsAndLastPosition()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(42, playerId: 1, x: 6, y: 7, health: 25, attackPower: 12, kills: 4, deaths: 1)),
            []);
        vm.DrainPendingTicks();

        connection.PublishTick(
            MakeTickSnapshot(20),
            [new EntityDeathEvent(20, victimId: 42, killerIds: [99], victimPlayerId: 1, killerPlayerIds: [2], victimX: 6, victimY: 7)]);
        vm.DrainPendingTicks();

        Assert.NotNull(lastTracked);
        var dead = lastTracked![42];
        Assert.False(dead.IsAlive);
        Assert.Equal(0, dead.Health);
        Assert.Equal(20, dead.DiedAtTick);
        Assert.Equal(2, dead.Deaths);
        Assert.Equal(4, dead.Kills);
        Assert.Equal(6, dead.X);
        Assert.Equal(7, dead.Y);
        Assert.Equal(12, dead.AttackPower);
        Assert.Equal(1, dead.PlayerId);
    }

    [Fact]
    public void EntityDeathEvent_ForUnknownEntity_IsIgnored()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(
            MakeTickSnapshot(10),
            [new EntityDeathEvent(10, victimId: 999, killerIds: [1], victimPlayerId: 2, killerPlayerIds: [1], victimX: 0, victimY: 0)]);
        vm.DrainPendingTicks();

        Assert.NotNull(lastTracked);
        Assert.Empty(lastTracked!);
    }

    [Fact]
    public void SelectingEntityAfterDeath_PopulatesSelectedEntityWithDeadState()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(42, playerId: 1, x: 5, y: 9, health: 50, kills: 2, deaths: 0)),
            []);
        vm.DrainPendingTicks();

        connection.PublishTick(
            MakeTickSnapshot(25),
            [new EntityDeathEvent(25, victimId: 42, killerIds: [7], victimPlayerId: 1, killerPlayerIds: [2], victimX: 5, victimY: 9)]);
        vm.DrainPendingTicks();

        Assert.Null(vm.SelectedEntity);

        vm.SelectedEntityId = 42;

        Assert.NotNull(vm.SelectedEntity);
        Assert.Equal(42, vm.SelectedEntity!.Id);
        Assert.False(vm.SelectedEntity.IsAlive);
        Assert.Equal(0, vm.SelectedEntity.Health);
        Assert.Equal(25, vm.SelectedEntity.DiedAtTick);
        Assert.Equal(1, vm.SelectedEntity.Deaths);
        Assert.Equal(5, vm.SelectedEntity.X);
        Assert.Equal(9, vm.SelectedEntity.Y);
    }

    [Fact]
    public void EntityRespawned_AndNextSnapshot_RestoresAliveAndOverwritesStatsAuthoritatively()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(42, playerId: 1, x: 3, y: 4, health: 40, kills: 2, deaths: 0)),
            []);
        vm.DrainPendingTicks();

        vm.SelectedEntityId = 42;

        connection.PublishTick(
            MakeTickSnapshot(20),
            [new EntityDeathEvent(20, victimId: 42, killerIds: [7], victimPlayerId: 1, killerPlayerIds: [2], victimX: 3, victimY: 4)]);
        vm.DrainPendingTicks();

        // Respawn event without entity in snapshot yet.
        connection.PublishTick(
            MakeTickSnapshot(80),
            [new EntityRespawned(80, entityId: 42, x: 11, y: 12)]);
        vm.DrainPendingTicks();

        var respawned = lastTracked![42];
        Assert.True(respawned.IsAlive);
        Assert.Equal(100, respawned.Health);
        Assert.Null(respawned.DiedAtTick);
        Assert.Equal(11, respawned.X);
        Assert.Equal(12, respawned.Y);
        Assert.Equal(1, respawned.Deaths);
        Assert.Equal(2, respawned.Kills);

        // Authoritative snapshot overwrites all fields.
        connection.PublishTick(
            MakeTickSnapshot(81, MakeEntity(42, playerId: 1, x: 12, y: 12, health: 95, attackPower: 20, kills: 3, deaths: 1)),
            []);
        vm.DrainPendingTicks();

        var authoritative = lastTracked![42];
        Assert.Equal(new TrackedEntity(42, 1, 12, 12, IsAlive: true, Deaths: 1, Kills: 3, Health: 95, AttackPower: 20, DiedAtTick: null), authoritative);
        Assert.Equal(authoritative, vm.SelectedEntity);
    }

    [Fact]
    public void SnapshotAppliedAfterEvents_WinsWhenDeathAndEntitySnapshotArriveTogether()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(42, playerId: 1, x: 1, y: 1, health: 100, kills: 0, deaths: 0)),
            []);
        vm.DrainPendingTicks();

        // Both EntityDeathEvent and living snapshot in the same coalesced batch.
        connection.PublishTick(
            MakeTickSnapshot(80, MakeEntity(42, playerId: 1, x: 9, y: 9, health: 100, kills: 1, deaths: 1)),
            [new EntityDeathEvent(20, victimId: 42, killerIds: [7], victimPlayerId: 1, killerPlayerIds: [2], victimX: 1, victimY: 1)]);
        vm.DrainPendingTicks();

        var entity = lastTracked![42];
        Assert.True(entity.IsAlive);
        Assert.Null(entity.DiedAtTick);
        Assert.Equal(9, entity.X);
        Assert.Equal(9, entity.Y);
        Assert.Equal(1, entity.Kills);
        Assert.Equal(1, entity.Deaths);
    }

    [Fact]
    public void EntityRemoved_RemovesFromTrackedEntities_AndClearsSelectionOnlyWhenRemovedEntitySelected()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(1, x: 1, y: 1), MakeEntity(2, x: 2, y: 2)),
            []);
        vm.DrainPendingTicks();

        vm.SelectedEntityId = 1;
        Assert.NotNull(vm.SelectedEntity);

        // Removing a different entity preserves selection.
        connection.PublishTick(MakeTickSnapshot(11, MakeEntity(1, x: 1, y: 1)), [new EntityRemoved(11, 2)]);
        vm.DrainPendingTicks();

        Assert.False(lastTracked!.ContainsKey(2));
        Assert.Equal(1, vm.SelectedEntityId);
        Assert.NotNull(vm.SelectedEntity);

        // Removing the selected entity clears both SelectedEntityId and SelectedEntity.
        connection.PublishTick(MakeTickSnapshot(12), [new EntityRemoved(12, 1)]);
        vm.DrainPendingTicks();

        Assert.Empty(lastTracked!);
        Assert.Null(vm.SelectedEntityId);
        Assert.Null(vm.SelectedEntity);
    }

    [Fact]
    public void MatchStarted_SetsMatchId_AndMatchEnded_ClearsMatchIdAndResetsEntitiesWhileKeepingThem()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(
            MakeTickSnapshot(1, MakeEntity(10, playerId: 1, x: 4, y: 5, health: 75, attackPower: 14, kills: 5, deaths: 2)),
            [new MatchStarted(seed: 123, matchId: 77)]);
        vm.DrainPendingTicks();

        Assert.Equal(77, vm.MatchId);

        connection.PublishTick(
            MakeTickSnapshot(20),
            [new EntityDeathEvent(20, victimId: 10, killerIds: [2], victimPlayerId: 1, killerPlayerIds: [2], victimX: 4, victimY: 5)]);
        vm.DrainPendingTicks();

        connection.PublishTick(
            MakeTickSnapshot(30),
            [new MatchEnded(30, winnerIds: [2], matchId: 77)]);
        vm.DrainPendingTicks();

        Assert.Null(vm.MatchId);
        var entity = Assert.Single(lastTracked!).Value;
        Assert.Equal(10, entity.Id);
        Assert.Equal(1, entity.PlayerId);
        Assert.Equal(4, entity.X);
        Assert.Equal(5, entity.Y);
        Assert.Equal(14, entity.AttackPower);
        Assert.True(entity.IsAlive);
        Assert.Equal(100, entity.Health);
        Assert.Null(entity.DiedAtTick);
        Assert.Equal(0, entity.Kills);
        Assert.Equal(0, entity.Deaths);
    }

    [Fact]
    public void ClearTrackedEntities_EmptiesDictionaryAndNullsSelectedEntity()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        IReadOnlyDictionary<int, TrackedEntity>? lastTracked = null;
        vm.TickReceived += (_, _, tracked) => lastTracked = tracked;

        connection.PublishTick(MakeTickSnapshot(10, MakeEntity(5, x: 2, y: 3)), []);
        vm.DrainPendingTicks();

        vm.SelectedEntityId = 5;
        Assert.NotNull(vm.SelectedEntity);

        vm.ClearTrackedEntities();
        Assert.Null(vm.SelectedEntity);

        connection.PublishTick(MakeTickSnapshot(11), []);
        vm.DrainPendingTicks();

        Assert.NotNull(lastTracked);
        Assert.Empty(lastTracked!);
    }

    [Fact]
    public void ClearTrackedEntities_FlushesQueuedTicksSoDrainDoesNotRepopulate()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        var tickRaised = false;
        vm.TickReceived += (_, _, _) => tickRaised = true;

        connection.PublishTick(MakeTickSnapshot(10, MakeEntity(5, x: 2, y: 3)), []);
        vm.ClearTrackedEntities();
        vm.DrainPendingTicks();

        Assert.False(tickRaised);
        Assert.Equal(0, vm.LatestSnapshot.Tick);
        Assert.Empty(vm.LatestSnapshot.Entities);
        Assert.Null(vm.SelectedEntity);
    }

    [Fact]
    public void Dispose_UnsubscribesFromConnectionTickReceived()
    {
        var connection = new FakeArenaConnectionService();
        var vm = new ArenaViewModel(connection);

        var tickCount = 0;
        vm.TickReceived += (_, _, _) => tickCount++;

        vm.Dispose();

        connection.PublishTick(MakeTickSnapshot(10, MakeEntity(1)), []);
        vm.DrainPendingTicks();

        Assert.Equal(0, tickCount);
    }

    [Theory]
    [InlineData(-5, "05:00")]
    [InlineData(0, "05:00")]
    [InlineData(20, "04:59")]
    [InlineData(3000, "02:30")]
    [InlineData(6000, "00:00")]
    [InlineData(6500, "00:00")]
    public void MatchTimeRemainingText_FormatsAndClampsTick(int tick, string expected)
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        connection.PublishTick(MakeTickSnapshot(tick), []);
        vm.DrainPendingTicks();

        Assert.Equal(expected, vm.MatchTimeRemainingText);
    }

    [Fact]
    public void MatchEnded_ClearsMatchTimeRemaining_EvenWhenSnapshotTickIsZero()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        connection.PublishTick(MakeTickSnapshot(3000), []);
        vm.DrainPendingTicks();
        Assert.Equal("02:30", vm.MatchTimeRemainingText);

        connection.PublishTick(MakeTickSnapshot(0), [new MatchEnded(6000, winnerIds: [1], matchId: 1)]);
        vm.DrainPendingTicks();

        Assert.Equal(string.Empty, vm.MatchTimeRemainingText);
    }

    [Fact]
    public void CoalescedMatchEndedAndMatchStarted_UpdatesCountdownFromGrid()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        connection.PublishTick(
            MakeTickSnapshot(20),
            [
                new MatchEnded(6000, winnerIds: [1], matchId: 1),
                new MatchStarted(seed: 123, matchId: 2)
            ]);
        vm.DrainPendingTicks();

        Assert.Equal("04:59", vm.MatchTimeRemainingText);
    }
}
