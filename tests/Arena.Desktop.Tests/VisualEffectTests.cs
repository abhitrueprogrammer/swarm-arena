using Arena.Contracts;
using Arena.Desktop.Controls;
using Arena.Desktop.Models;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Tests;

public sealed class VisualEffectTests
{
    private static readonly DateTime NowUtc = new(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);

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

    [Fact]
    public void BuildEffects_EmptyEvents_ReturnsEmpty()
    {
        var effects = ArenaGridCanvas.BuildEffects([], NowUtc);

        Assert.Empty(effects);
    }

    [Fact]
    public void BuildEffects_CastEventsWithNoHits_EmitOnceEach()
    {
        Event[] events =
        [
            new PiercingLanceFired(tick: 1, entityId: 10, playerId: 1, originX: 2, originY: 3, endX: 15, endY: 3),
            new WhirlwindSwung(tick: 1, entityId: 11, playerId: 1, x: 7, y: 8),
            new ShockwaveDetonated(tick: 1, entityId: 12, playerId: 2, x: 10, y: 12, radius: 2)
        ];

        var effects = ArenaGridCanvas.BuildEffects(events, NowUtc);

        Assert.Equal(3, effects.Count);
        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.LanceBeam, 2, 3, NowUtc, 350, TargetX: 15, TargetY: 3),
            effects[0]);
        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.Sweep, 7, 8, NowUtc, 300, Radius: 1),
            effects[1]);
        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.Blast, 10, 12, NowUtc, 450, Radius: 2),
            effects[2]);
    }

    [Fact]
    public void BuildEffects_MeleeHit_EmitsHitFlashAndStrikeLine()
    {
        var hit = new EntityHitEvent(
            tick: 5,
            attackerId: 1,
            victimId: 2,
            damage: 10,
            attackerPlayerId: 1,
            victimPlayerId: 2,
            source: DamageSource.Melee,
            victimX: 6,
            victimY: 4,
            attackerX: 5,
            attackerY: 4);

        var effects = ArenaGridCanvas.BuildEffects([hit], NowUtc);

        Assert.Equal(2, effects.Count);
        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.HitFlash, 6, 4, NowUtc, 250),
            effects[0]);
        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.StrikeLine, 6, 4, NowUtc, 250, TargetX: 5, TargetY: 4),
            effects[1]);
    }

    [Fact]
    public void BuildEffects_ReflectHit_AnchorsAtShieldOwnerAndTargetsOriginalAttacker()
    {
        // Long-range reflect (e.g., PiercingLance reflected back across the board).
        var reflect = new EntityHitEvent(
            tick: 5,
            attackerId: 2,
            victimId: 1,
            damage: 10,
            attackerPlayerId: 2,
            victimPlayerId: 1,
            source: DamageSource.Reflect,
            victimX: 2,
            victimY: 9,
            attackerX: 20,
            attackerY: 9);

        var effect = Assert.Single(ArenaGridCanvas.BuildEffects([reflect], NowUtc));

        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.ShieldReflect, 20, 9, NowUtc, 300, TargetX: 2, TargetY: 9),
            effect);
    }

    [Theory]
    [InlineData(DamageSource.Whirlwind)]
    [InlineData(DamageSource.PiercingLance)]
    [InlineData(DamageSource.Shockwave)]
    public void BuildEffects_AreaAndLanceHits_EmitHitFlashOnly(DamageSource source)
    {
        var hit = new EntityHitEvent(
            tick: 8,
            attackerId: 1,
            victimId: 2,
            damage: 15,
            attackerPlayerId: 1,
            victimPlayerId: 2,
            source: source,
            victimX: 9,
            victimY: 11,
            attackerX: 4,
            attackerY: 4);

        var effect = Assert.Single(ArenaGridCanvas.BuildEffects([hit], NowUtc));

        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.HitFlash, 9, 11, NowUtc, 250),
            effect);
    }

    [Fact]
    public void BuildEffects_DeathEvent_EmitsDeathBurstAtVictimTile()
    {
        var death = new EntityDeathEvent(
            tick: 12,
            victimId: 42,
            killerIds: [7],
            victimPlayerId: 2,
            killerPlayerIds: [1],
            victimX: 13,
            victimY: 6);

        var effect = Assert.Single(ArenaGridCanvas.BuildEffects([death], NowUtc));

        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.DeathBurst, 13, 6, NowUtc, 1200),
            effect);
    }

    [Fact]
    public void BuildEffects_JoinedAndRespawned_EmitSpawnAndRespawnPulses()
    {
        Event[] events =
        [
            new EntityJoined(tick: 10, entityId: 1, playerId: 1, x: 3, y: 4),
            new EntityRespawned(tick: 10, entityId: 2, x: 14, y: 15)
        ];

        var effects = ArenaGridCanvas.BuildEffects(events, NowUtc);

        Assert.Equal(2, effects.Count);
        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.SpawnPulse, 3, 4, NowUtc, 400),
            effects[0]);
        Assert.Equal(
            new TransientVisualEffect(VisualEffectKind.RespawnPulse, 14, 15, NowUtc, 400),
            effects[1]);
    }

    [Fact]
    public void PruneExpiredAndCap_PrunesExpiredBeforeTrimmingOldest()
    {
        var effects = new List<TransientVisualEffect>
        {
            // Expired — must be removed first so the live effects are preserved.
            new(VisualEffectKind.HitFlash, 0, 0, NowUtc.AddMilliseconds(-500), 250),
            new(VisualEffectKind.HitFlash, 1, 0, NowUtc.AddMilliseconds(-250), 250),
            // Live effects — oldest of these should be kept when pruning frees enough room.
            new(VisualEffectKind.SpawnPulse, 2, 0, NowUtc.AddMilliseconds(-100), 400),
            new(VisualEffectKind.RespawnPulse, 3, 0, NowUtc.AddMilliseconds(-50), 400),
            new(VisualEffectKind.DeathBurst, 4, 0, NowUtc, 1200)
        };

        ArenaGridCanvas.PruneExpiredAndCap(effects, NowUtc, maxCount: 3);

        Assert.Equal(3, effects.Count);
        Assert.Equal([2, 3, 4], effects.Select(fx => fx.X));
    }

    [Fact]
    public void PruneExpiredAndCap_DefaultCapIsMaxActiveEffects_TrimsOldestLive()
    {
        var count = ArenaGridCanvas.MaxActiveEffects + 10;
        var effects = Enumerable.Range(0, count)
            .Select(i => new TransientVisualEffect(VisualEffectKind.DeathBurst, i, 0, NowUtc, 1200))
            .ToList();

        ArenaGridCanvas.PruneExpiredAndCap(effects, NowUtc);

        Assert.Equal(ArenaGridCanvas.MaxActiveEffects, effects.Count);
        Assert.Equal(10, effects[0].X);
        Assert.Equal(count - 1, effects[^1].X);
    }

    [Theory]
    [InlineData(-100, 0.0)]
    [InlineData(0, 0.0)]
    [InlineData(250, 0.25)]
    [InlineData(500, 0.5)]
    [InlineData(1000, 1.0)]
    [InlineData(1500, 1.0)]
    public void ComputeProgress_ClampsToUnitInterval(double elapsedMs, double expected)
    {
        var fx = new TransientVisualEffect(VisualEffectKind.DeathBurst, 0, 0, NowUtc, DurationMs: 1000);

        var progress = ArenaGridCanvas.ComputeProgress(fx, NowUtc.AddMilliseconds(elapsedMs));

        Assert.Equal(expected, progress, precision: 6);
    }

    [Fact]
    public void ArenaViewModel_ClearTrackedEntities_RaisesEffectsCleared()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        var clearedCount = 0;
        vm.EffectsCleared += () => clearedCount++;

        vm.ClearTrackedEntities();

        Assert.Equal(1, clearedCount);
    }

    [Fact]
    public void ArenaViewModel_MatchEnded_DoesNotRaiseEffectsCleared()
    {
        var connection = new FakeArenaConnectionService();
        using var vm = new ArenaViewModel(connection);

        var clearedCount = 0;
        vm.EffectsCleared += () => clearedCount++;

        connection.PublishTick(
            new GridSnapshot(32, 32, []) { Tick = 6000 },
            [new MatchEnded(6000, winnerIds: [1], matchId: 42)]);
        vm.DrainPendingTicks();

        Assert.Equal(0, clearedCount);
    }
}
