using Arena.Contracts;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Tests;

public sealed class LeaderboardViewModelTests
{
    private sealed class FakeArenaConnectionService : IArenaConnectionService
    {
        public ConnectionState State => ConnectionState.Connected;

        public event Action<ConnectionState>? StateChanged { add { } remove { } }
        public event Action<Exception?>? Closed { add { } remove { } }
        public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
        public event Action<LeaderboardEntry[]>? LeaderboardReceived;
        public event Action<string>? MessageReceived { add { } remove { } }

        public void PublishTick(GridSnapshot grid, IReadOnlyList<Event>? events = null) =>
            TickReceived?.Invoke(grid, events ?? []);

        public void PublishLeaderboard(LeaderboardEntry[] entries) =>
            LeaderboardReceived?.Invoke(entries);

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
        int playerId,
        int kills = 0,
        int deaths = 0,
        int health = 100) =>
        new(id, playerId, X: 0, Y: 0, IsAlive: health > 0, Deaths: deaths, Kills: kills, Health: health, AttackPower: 10);

    private static (LeaderboardViewModel Leaderboard, ArenaViewModel Arena, FakeArenaConnectionService Connection)
        CreateSut(int localPlayerId = 2)
    {
        var connection = new FakeArenaConnectionService();
        var arena = new ArenaViewModel(connection) { LocalPlayerId = localPlayerId };
        var leaderboard = new LeaderboardViewModel(arena, connection);
        return (leaderboard, arena, connection);
    }

    [Fact]
    public void Constructor_NullArguments_ThrowsArgumentNullException()
    {
        var connection = new FakeArenaConnectionService();
        using var arena = new ArenaViewModel(connection);

        Assert.Throws<ArgumentNullException>(() => new LeaderboardViewModel(null!, connection));
        Assert.Throws<ArgumentNullException>(() => new LeaderboardViewModel(arena, null!));
    }

    [Fact]
    public void DeadEntity_StaysCountedInStandingsWithZeroAliveCountDuringRespawnWindow()
    {
        var (leaderboard, arena, connection) = CreateSut(localPlayerId: 1);
        using var _arena = arena;
        using var _leaderboard = leaderboard;

        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(id: 10, playerId: 1, kills: 3, deaths: 1)),
            []);
        arena.DrainPendingTicks();

        connection.PublishTick(
            MakeTickSnapshot(20),
            [new EntityDeathEvent(20, victimId: 10, killerIds: [99], victimPlayerId: 1, killerPlayerIds: [2], victimX: 0, victimY: 0)]);
        arena.DrainPendingTicks();

        var row = Assert.Single(leaderboard.Standings);
        Assert.Equal(new Standings(PlayerId: 1, Kills: 3, Deaths: 2, AliveCount: 0, IsLocalPlayer: true), row);
    }

    [Fact]
    public void Standings_AggregatesPerPlayer_SortsByKillsDescDeathsAscPlayerIdAsc_AndMarksLocalPlayer()
    {
        var (leaderboard, arena, connection) = CreateSut(localPlayerId: 3);
        using var _arena = arena;
        using var _leaderboard = leaderboard;

        var snapshot = MakeTickSnapshot(
            10,
            // Player 4: 5 kills, 2 deaths, 2 alive
            MakeEntity(id: 1, playerId: 4, kills: 2, deaths: 1),
            MakeEntity(id: 2, playerId: 4, kills: 3, deaths: 1),
            // Player 3 (local): 5 kills, 1 death, 1 alive
            MakeEntity(id: 3, playerId: 3, kills: 5, deaths: 1),
            // Player 2: 5 kills, 1 death, 1 alive (beats player 3 on PlayerId asc)
            MakeEntity(id: 4, playerId: 2, kills: 5, deaths: 1),
            // Player 1: 8 kills, 4 deaths, 1 alive (highest kills)
            MakeEntity(id: 5, playerId: 1, kills: 8, deaths: 4));

        connection.PublishTick(snapshot, []);
        arena.DrainPendingTicks();

        Assert.Equal(
            [
                new Standings(PlayerId: 1, Kills: 8, Deaths: 4, AliveCount: 1, IsLocalPlayer: false),
                new Standings(PlayerId: 2, Kills: 5, Deaths: 1, AliveCount: 1, IsLocalPlayer: false),
                new Standings(PlayerId: 3, Kills: 5, Deaths: 1, AliveCount: 1, IsLocalPlayer: true),
                new Standings(PlayerId: 4, Kills: 5, Deaths: 2, AliveCount: 2, IsLocalPlayer: false),
            ],
            leaderboard.Standings);
    }

    [Fact]
    public void LeaderboardReceived_PopulatesGlobalTopWithOneBasedRanks()
    {
        var (leaderboard, arena, connection) = CreateSut();
        using var _arena = arena;
        using var _leaderboard = leaderboard;

        connection.PublishLeaderboard(
        [
            new LeaderboardEntry(PlayerId: 12, Kills: 100),
            new LeaderboardEntry(PlayerId: 5, Kills: 42),
            new LeaderboardEntry(PlayerId: 8, Kills: 17)
        ]);

        Assert.Equal(
            [
                new LeaderboardRankedEntry(Rank: 1, PlayerId: 12, Kills: 100),
                new LeaderboardRankedEntry(Rank: 2, PlayerId: 5, Kills: 42),
                new LeaderboardRankedEntry(Rank: 3, PlayerId: 8, Kills: 17)
            ],
            leaderboard.GlobalTop);

        connection.PublishLeaderboard([]);
        Assert.Empty(leaderboard.GlobalTop);
    }

    [Fact]
    public void MatchEnded_ShowsBannerWithWinner_AndDismissBannerCommandHidesIt()
    {
        var (leaderboard, arena, connection) = CreateSut();
        using var _arena = arena;
        using var _leaderboard = leaderboard;

        Assert.False(leaderboard.IsBannerVisible);
        Assert.Equal(string.Empty, leaderboard.BannerText);

        connection.PublishTick(MakeTickSnapshot(100), [new MatchEnded(100, winnerIds: [7], matchId: 42)]);
        arena.DrainPendingTicks();

        Assert.True(leaderboard.IsBannerVisible);
        Assert.Equal("Match #42 ended — Winner: Player 7", leaderboard.BannerText);

        leaderboard.DismissBannerCommand.Execute(null);
        Assert.False(leaderboard.IsBannerVisible);
    }

    [Fact]
    public void MatchEnded_WhenMultipleWinners_ShowsDrawBanner()
    {
        var (leaderboard, arena, connection) = CreateSut();
        using var _arena = arena;
        using var _leaderboard = leaderboard;

        connection.PublishTick(MakeTickSnapshot(80), [new MatchEnded(80, winnerIds: [1, 4], matchId: 12)]);
        arena.DrainPendingTicks();

        Assert.True(leaderboard.IsBannerVisible);
        Assert.Equal("Match #12 ended — Draw: Players 1, 4", leaderboard.BannerText);
    }

    [Fact]
    public void MatchEnded_WhenWinnerIdsEmpty_ShowsNoWinnerBanner()
    {
        var (leaderboard, arena, connection) = CreateSut();
        using var _arena = arena;
        using var _leaderboard = leaderboard;

        connection.PublishTick(MakeTickSnapshot(50), [new MatchEnded(50, winnerIds: [], matchId: 9)]);
        arena.DrainPendingTicks();

        Assert.True(leaderboard.IsBannerVisible);
        Assert.Equal("Match #9 ended — Winner: No winner", leaderboard.BannerText);
    }

    [Fact]
    public void ClearForLogout_ClearsGlobalTopStandingsAndBanner()
    {
        var (leaderboard, arena, connection) = CreateSut(localPlayerId: 1);
        using var _arena = arena;
        using var _leaderboard = leaderboard;

        connection.PublishLeaderboard([new LeaderboardEntry(PlayerId: 1, Kills: 10)]);
        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(id: 1, playerId: 1, kills: 2, deaths: 1)),
            [new MatchEnded(10, winnerIds: [1], matchId: 3)]);
        arena.DrainPendingTicks();

        Assert.NotEmpty(leaderboard.GlobalTop);
        Assert.NotEmpty(leaderboard.Standings);
        Assert.True(leaderboard.IsBannerVisible);
        Assert.NotEmpty(leaderboard.BannerText);

        leaderboard.ClearForLogout();

        Assert.Empty(leaderboard.GlobalTop);
        Assert.Empty(leaderboard.Standings);
        Assert.False(leaderboard.IsBannerVisible);
        Assert.Equal(string.Empty, leaderboard.BannerText);
    }

    [Fact]
    public void Dispose_UnsubscribesFromArenaAndConnectionEvents()
    {
        var (leaderboard, arena, connection) = CreateSut(localPlayerId: 1);
        using var _arena = arena;

        leaderboard.Dispose();

        connection.PublishLeaderboard([new LeaderboardEntry(PlayerId: 1, Kills: 5)]);
        connection.PublishTick(
            MakeTickSnapshot(10, MakeEntity(id: 1, playerId: 1, kills: 1, deaths: 0)),
            [new MatchEnded(10, winnerIds: [1], matchId: 1)]);
        arena.DrainPendingTicks();

        Assert.Empty(leaderboard.GlobalTop);
        Assert.Empty(leaderboard.Standings);
        Assert.False(leaderboard.IsBannerVisible);
    }
}
