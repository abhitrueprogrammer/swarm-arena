using System.Reflection;
using System.Text.Json;
using Arena.Contracts;

namespace Arena.Core.Tests;

public class PowerUpTests
{
    private static readonly FieldInfo GridField =
        typeof(ArenaObject).GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo EntitiesField =
        typeof(ArenaObject).GetField("_entities", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo PowerUpsField =
        typeof(ArenaObject).GetField("_powerUps", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo NextEntityIdField =
        typeof(ArenaObject).GetField("_nextEntityId", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo NextPowerUpIdField =
        typeof(ArenaObject).GetField("_nextPowerUpId", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo TickField =
        typeof(ArenaObject).GetField("_tick", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static (ArenaObject Arena, Grid Grid, Dictionary<int, Entity> Entities, List<PowerUpSnapshot> PowerUps) CreateCustomArena(int seed = 1, int tick = 1)
    {
        var arena = new ArenaObject(seed);
        var grid = (Grid)GridField.GetValue(arena)!;
        var entities = (Dictionary<int, Entity>)EntitiesField.GetValue(arena)!;
        var powerUps = (List<PowerUpSnapshot>)PowerUpsField.GetValue(arena)!;
        TickField.SetValue(arena, tick);
        return (arena, grid, entities, powerUps);
    }

    private static Entity PlaceEntity(Grid grid, Dictionary<int, Entity> entities, int id, int playerId, int x, int y, int health = GameRules.MaxHealth, ActiveBuff? buff = null)
    {
        var entity = new Entity(id, x, y, playerId);
        Assert.True(grid.TryPlace(x, y, entity));
        entities.Add(id, entity);

        if (health < GameRules.MaxHealth)
        {
            entity.TakeDamage(GameRules.MaxHealth - health);
        }

        if (buff is { } activeBuff)
        {
            entity.ApplyBuff(activeBuff.Type, activeBuff.TicksRemaining);
        }

        return entity;
    }

    private static PowerUpSnapshot PlacePowerUp(ArenaObject arena, List<PowerUpSnapshot> powerUps, PowerUpType type, int x, int y, int ticksRemaining = GameRules.PowerUpTtlTicks, int armingTicks = 0)
    {
        var nextId = (int)NextPowerUpIdField.GetValue(arena)!;
        NextPowerUpIdField.SetValue(arena, nextId + 1);
        var pickup = new PowerUpSnapshot(nextId, type, x, y, ticksRemaining, armingTicks);
        powerUps.Add(pickup);
        return pickup;
    }

    private static (GridSnapshot Grid, IReadOnlyList<Event> Events) EmptyStep(ArenaObject arena) =>
        arena.Step(TickCommands.Collapse(Array.Empty<Command>()));

    private static int FindSeedWithFirstNonShockwaveSpawn()
    {
        for (var seed = 1; seed < 500; seed++)
        {
            var arena = new ArenaObject(seed);
            IReadOnlyList<Event> lastEvents = Array.Empty<Event>();
            for (var t = 1; t <= GameRules.PowerUpSpawnIntervalTicks; t++)
            {
                (_, lastEvents) = EmptyStep(arena);
            }

            var spawned = lastEvents.OfType<PowerUpSpawned>().Single();
            if (spawned.Type != PowerUpType.ShockwaveCore)
            {
                return seed;
            }
        }

        throw new InvalidOperationException("No suitable seed found.");
    }

    // -----------------------------------------------------------------------
    // 1. Spawn, cap, zone, TTL & ResetBoard
    // -----------------------------------------------------------------------

    [Fact]
    public void SpawnCadence_SpawnsAtTick40_Not39_HitsCap5At200_Expires1AndSpawns6At240()
    {
        var seed = FindSeedWithFirstNonShockwaveSpawn();
        var arena = new ArenaObject(seed);
        GridSnapshot grid = null!;
        IReadOnlyList<Event> events = Array.Empty<Event>();

        // Tick 1..39: no spawns yet
        for (var t = 1; t < GameRules.PowerUpSpawnIntervalTicks; t++)
        {
            (grid, events) = EmptyStep(arena);
            Assert.Empty(grid.PowerUps);
            Assert.DoesNotContain(events, e => e is PowerUpSpawned);
        }

        // Tick 40: first spawn (#0)
        (grid, events) = EmptyStep(arena);
        var spawn1 = Assert.Single(events.OfType<PowerUpSpawned>());
        Assert.Equal(40, spawn1.Tick);
        Assert.Equal(0, spawn1.PowerUpId);
        Assert.Single(grid.PowerUps);
        Assert.Equal(GameRules.PowerUpTtlTicks, grid.PowerUps[0].TicksRemaining);

        // Advance to tick 200 (cap = 5 active)
        var spawnTicks = new List<int> { 40 };
        for (var t = 41; t <= 200; t++)
        {
            (grid, events) = EmptyStep(arena);
            foreach (var sp in events.OfType<PowerUpSpawned>())
            {
                spawnTicks.Add(sp.Tick);
            }
        }

        Assert.Equal([40, 80, 120, 160, 200], spawnTicks);
        Assert.Equal(GameRules.MaxActivePowerUps, grid.PowerUps.Count);

        // Tick 201..239: still at cap, #0 has not expired yet
        for (var t = 201; t < 240; t++)
        {
            (grid, events) = EmptyStep(arena);
            Assert.DoesNotContain(events, e => e is PowerUpExpired);
            Assert.DoesNotContain(events, e => e is PowerUpSpawned);
        }

        // Tick 240: #0 expires (TTL 200 elapsed) and #5 (6th pickup) spawns
        (grid, events) = EmptyStep(arena);
        var expired = Assert.Single(events.OfType<PowerUpExpired>());
        var spawn6 = Assert.Single(events.OfType<PowerUpSpawned>());
        Assert.Equal(240, expired.Tick);
        Assert.Equal(0, expired.PowerUpId);
        Assert.Equal(240, spawn6.Tick);
        Assert.Equal(5, spawn6.PowerUpId);
        Assert.Equal(GameRules.MaxActivePowerUps, grid.PowerUps.Count);
    }

    [Fact]
    public void SpawnZones_CentralOnlyBuffsAlwaysInCentral16x16_NoOverlaps()
    {
        for (var seed = 1; seed <= 25; seed++)
        {
            var arena = new ArenaObject(seed);
            // Put a handful of entities on the board to check overlap invariants too
            var (g1, _) = arena.Step(TickCommands.Collapse(Enumerable.Range(0, 6).Select(p => (Command)new JoinCommand(p)).ToArray()));
            var occupiedByEntities = g1.Entities.Select(e => (e.X, e.Y)).ToHashSet();

            for (var t = 2; t <= 400; t++)
            {
                var (grid, events) = EmptyStep(arena);

                var pickupCoords = grid.PowerUps.Select(p => (p.X, p.Y)).ToList();
                Assert.Equal(pickupCoords.Count, pickupCoords.Distinct().Count());
                Assert.All(pickupCoords, c => Assert.DoesNotContain(c, occupiedByEntities));

                foreach (var sp in events.OfType<PowerUpSpawned>())
                {
                    if (sp.Type is PowerUpType.PiercingLance or PowerUpType.ReflectShield or PowerUpType.ShockwaveCore)
                    {
                        Assert.InRange(sp.X, GameRules.CentralZoneMin, GameRules.CentralZoneMax);
                        Assert.InRange(sp.Y, GameRules.CentralZoneMin, GameRules.CentralZoneMax);
                    }
                }
            }
        }
    }

    [Fact]
    public void ResetBoard_ClearsPowerUps_Buffs_PendingBlasts_AndResetsIds()
    {
        var (arena, grid, entities, powerUps) = CreateCustomArena(seed: 12, tick: 10);
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 5, y: 5, health: 40, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 50));
        PlaceEntity(grid, entities, id: 1, playerId: 2, x: 6, y: 5, health: 100);
        PlacePowerUp(arena, powerUps, PowerUpType.RepairKit, 10, 10);
        PlacePowerUp(arena, powerUps, PowerUpType.ShockwaveCore, 12, 12, armingTicks: 5);
        NextEntityIdField.SetValue(arena, 2);

        arena.ResetBoard();

        Assert.Empty(powerUps);
        Assert.Equal(0, (int)NextPowerUpIdField.GetValue(arena)!);
        Assert.Null(entities[0].Buff);
        Assert.Equal(GameRules.MaxHealth, entities[0].Health);

        // Next spawn after reset starts at ID 0 on tick 40
        GridSnapshot snap = null!;
        IReadOnlyList<Event> events = Array.Empty<Event>();
        for (var t = 1; t <= 40; t++)
        {
            (snap, events) = EmptyStep(arena);
        }

        var spawned = Assert.Single(events.OfType<PowerUpSpawned>());
        Assert.Equal(40, spawned.Tick);
        Assert.Equal(0, spawned.PowerUpId);
        Assert.Single(snap.PowerUps);
    }

    // -----------------------------------------------------------------------
    // 2. Pickup & RepairKit
    // -----------------------------------------------------------------------

    [Fact]
    public void ContestedMoveOntoPickup_LeavesPickupUncollected()
    {
        var (arena, grid, entities, powerUps) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 9, y: 10);
        PlaceEntity(grid, entities, id: 1, playerId: 2, x: 11, y: 10);
        var pickup = PlacePowerUp(arena, powerUps, PowerUpType.RepairKit, 10, 10);

        var (snap, events) = arena.Step(TickCommands.Collapse(
        [
            new MoveCommand(1, 0, Direction.Right),
            new MoveCommand(2, 1, Direction.Left)
        ]));

        Assert.Contains(snap.PowerUps, p => p.Id == pickup.Id);
        Assert.DoesNotContain(events, e => e is PowerUpPicked);
        Assert.Equal(2, events.OfType<ActionCancelled>().Count());
    }

    [Fact]
    public void RepairKit_Heals50CappedAt100_ConsumedAtFullHp_PreservesTimedBuff_SavesFromLethalSameTick()
    {
        // Case A: +50 capped at 100 and preserves existing timed buff
        var (arenaA, gridA, entitiesA, powerUpsA) = CreateCustomArena();
        PlaceEntity(gridA, entitiesA, id: 0, playerId: 1, x: 4, y: 5, health: 70, buff: new ActiveBuff(PowerUpType.PiercingLance, 50));
        PlacePowerUp(arenaA, powerUpsA, PowerUpType.RepairKit, 5, 5);

        var (snapA, evA) = arenaA.Step(TickCommands.Collapse([new MoveCommand(1, 0, Direction.Right)]));
        var pickedA = Assert.Single(evA.OfType<PowerUpPicked>());
        Assert.Equal(PowerUpType.RepairKit, pickedA.Type);
        Assert.Equal(PowerUpType.None, pickedA.ReplacedBuff);
        Assert.Empty(snapA.PowerUps);
        var eA = snapA.Entities.Single(e => e.Id == 0);
        Assert.Equal(100, eA.Health);
        Assert.Equal(new ActiveBuff(PowerUpType.PiercingLance, 49), eA.Buff);

        // Case B: consumed even at 100 HP
        var (arenaB, gridB, entitiesB, powerUpsB) = CreateCustomArena();
        PlaceEntity(gridB, entitiesB, id: 0, playerId: 1, x: 4, y: 5, health: 100);
        PlacePowerUp(arenaB, powerUpsB, PowerUpType.RepairKit, 5, 5);

        var (snapB, evB) = arenaB.Step(TickCommands.Collapse([new MoveCommand(1, 0, Direction.Right)]));
        Assert.Single(evB.OfType<PowerUpPicked>());
        Assert.Empty(snapB.PowerUps);
        Assert.Equal(100, snapB.Entities.Single(e => e.Id == 0).Health);

        // Case C: saves bot from lethal Phase 3 combat on the same tick
        var (arenaC, gridC, entitiesC, powerUpsC) = CreateCustomArena();
        PlaceEntity(gridC, entitiesC, id: 0, playerId: 1, x: 4, y: 5, health: 10);
        PlaceEntity(gridC, entitiesC, id: 1, playerId: 2, x: 5, y: 4, health: 100); // attacks Down into (5, 5)
        PlacePowerUp(arenaC, powerUpsC, PowerUpType.RepairKit, 5, 5);

        var (snapC, evC) = arenaC.Step(TickCommands.Collapse(
        [
            new MoveCommand(1, 0, Direction.Right),
            new AttackCommand(2, 1, Direction.Down)
        ]));

        Assert.Single(evC.OfType<PowerUpPicked>());
        Assert.DoesNotContain(evC, e => e is EntityDeathEvent);
        var survivor = snapC.Entities.Single(e => e.Id == 0);
        Assert.True(survivor.IsAlive);
        Assert.Equal(50, survivor.Health); // 10 + 50 - 10
    }

    // -----------------------------------------------------------------------
    // 3. Buff duration & death cleanup
    // -----------------------------------------------------------------------

    [Fact]
    public void TimedBuff_Initializes100_Publishes99OnPickupTick_LastsExact100CombatPhases_ThenExpires()
    {
        var (arena, grid, entities, powerUps) = CreateCustomArena(seed: 5, tick: 1);
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 4, y: 5);
        PlaceEntity(grid, entities, id: 1, playerId: 2, x: 6, y: 5); // enemy right of pickup
        PlacePowerUp(arena, powerUps, PowerUpType.ReflectShield, 5, 5);

        // Pickup tick (tick 2): Phase 2 applies 100, Phase 3 uses buff (takes 5, reflects 10), Phase 5 publishes 99
        var (snapPickup, evPickup) = arena.Step(TickCommands.Collapse(
        [
            new MoveCommand(1, 0, Direction.Right),
            new AttackCommand(2, 1, Direction.Left)
        ]));

        Assert.Equal(2, snapPickup.Tick);
        Assert.Equal(new ActiveBuff(PowerUpType.ReflectShield, 99), snapPickup.Entities.Single(e => e.Id == 0).Buff);
        Assert.Equal(5, evPickup.OfType<EntityHitEvent>().Single(h => h.VictimId == 0).Damage);
        Assert.Single(evPickup.OfType<EntityHitEvent>(), h => h.Source == DamageSource.Reflect);

        // Combat phase 1 (tick 2): bot 0 picks up WhirlwindBlade while enemy 1 attacks (cannot Move+Attack same bot in 1 tick).
        // Use a second scenario for WhirlwindBlade exact 100 combat phases: bot 0 picks up on tick 2 (phase 1 = 100 -> publishes 99),
        // then swings on ticks 3..101 (phases 2..100), expires at end of tick 101, falls back to melee on tick 102.
        var (arenaW, gridW, entitiesW, powerUpsW) = CreateCustomArena(seed: 5, tick: 1);
        PlaceEntity(gridW, entitiesW, id: 0, playerId: 1, x: 4, y: 5);
        PlacePowerUp(arenaW, powerUpsW, PowerUpType.WhirlwindBlade, 5, 5);

        // Tick 2 (combat phase 1 of 100): pick up -> Buff initialized to 100, Phase 5 ticks down to 99
        var (snapW1, evW1) = arenaW.Step(TickCommands.Collapse([new MoveCommand(1, 0, Direction.Right)]));
        Assert.Single(evW1.OfType<PowerUpPicked>());
        Assert.Equal(99, snapW1.Entities.Single(e => e.Id == 0).Buff?.TicksRemaining);

        // Combat phases 2..99 (ticks 3..100)
        for (var combatPhase = 2; combatPhase <= 99; combatPhase++)
        {
            var (snap, ev) = arenaW.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
            Assert.Single(ev.OfType<WhirlwindSwung>());
            Assert.DoesNotContain(ev, e => e is BuffExpired);
            Assert.Equal(GameRules.TimedBuffDurationTicks - combatPhase, snap.Entities.Single(e => e.Id == 0).Buff?.TicksRemaining);
        }

        // Combat phase 100 (tick 101): buff still active in Phase 3, expires in Phase 5
        var (snap100, ev100) = arenaW.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
        Assert.Single(ev100.OfType<WhirlwindSwung>());
        var expired = Assert.Single(ev100.OfType<BuffExpired>());
        Assert.Equal(PowerUpType.WhirlwindBlade, expired.Type);
        Assert.Equal(0, expired.EntityId);
        Assert.Null(snap100.Entities.Single(e => e.Id == 0).Buff);

        // Combat phase 101 (tick 102): buff gone, falls back to normal melee (cancelled on empty tile)
        var (_, ev101) = arenaW.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
        Assert.Empty(ev101.OfType<WhirlwindSwung>());
        Assert.Single(ev101.OfType<ActionCancelled>());
    }

    [Fact]
    public void TimedBuff_ClearedImmediatelyOnDeath_AndReportsReplacedBuffOnSwap()
    {
        var (arena, grid, entities, powerUps) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 5, y: 5, health: 10, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 80));
        PlaceEntity(grid, entities, id: 1, playerId: 2, x: 5, y: 4);

        var (_, events) = arena.Step(TickCommands.Collapse([new AttackCommand(2, 1, Direction.Down)]));
        Assert.Single(events.OfType<EntityDeathEvent>());
        Assert.False(entities[0].IsAlive);
        Assert.Null(entities[0].Buff);

        // Different timed buff replaces previous and reports ReplacedBuff
        var (arenaR, gridR, entitiesR, powerUpsR) = CreateCustomArena();
        PlaceEntity(gridR, entitiesR, id: 0, playerId: 1, x: 4, y: 5, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 25));
        PlacePowerUp(arenaR, powerUpsR, PowerUpType.PiercingLance, 5, 5);

        var (snapR, evR) = arenaR.Step(TickCommands.Collapse([new MoveCommand(1, 0, Direction.Right)]));
        var picked = Assert.Single(evR.OfType<PowerUpPicked>());
        Assert.Equal(PowerUpType.PiercingLance, picked.Type);
        Assert.Equal(PowerUpType.WhirlwindBlade, picked.ReplacedBuff);
        Assert.Equal(new ActiveBuff(PowerUpType.PiercingLance, 99), snapR.Entities.Single(e => e.Id == 0).Buff);
    }

    // -----------------------------------------------------------------------
    // 4. WhirlwindBlade
    // -----------------------------------------------------------------------

    [Fact]
    public void WhirlwindBlade_HitsAll8SurroundingEnemiesOnce_SkipsAllies_IgnoresFacing_EmitsSwungFirst()
    {
        var (arena, grid, entities, _) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 10, y: 10, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 10));

        // Surround with 8 enemies
        var nextId = 1;
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                PlaceEntity(grid, entities, id: nextId++, playerId: 2, x: 10 + dx, y: 10 + dy);
            }
        }

        // Attack Up (should ignore facing and hit all 8)
        var (snap, events) = arena.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
        var swungIndex = events.ToList().FindIndex(e => e is WhirlwindSwung);
        var firstHitIndex = events.ToList().FindIndex(e => e is EntityHitEvent);
        Assert.True(swungIndex >= 0 && firstHitIndex > swungIndex);

        var hits = events.OfType<EntityHitEvent>().ToList();
        Assert.Equal(8, hits.Count);
        Assert.All(hits, h => Assert.Equal(DamageSource.Whirlwind, h.Source));
        Assert.All(hits, h => Assert.Equal(10, h.Damage));
        Assert.Equal(8, hits.Select(h => h.VictimId).Distinct().Count());

        // Check ally skipped and 0-hit still emits WhirlwindSwung without ActionCancelled
        var (arenaAlly, gridAlly, entitiesAlly, _) = CreateCustomArena();
        PlaceEntity(gridAlly, entitiesAlly, id: 0, playerId: 1, x: 10, y: 10, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 10));
        PlaceEntity(gridAlly, entitiesAlly, id: 1, playerId: 1, x: 10, y: 9); // ally

        var (snapAlly, evAlly) = arenaAlly.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
        Assert.Single(evAlly.OfType<WhirlwindSwung>());
        Assert.Empty(evAlly.OfType<EntityHitEvent>());
        Assert.Empty(evAlly.OfType<ActionCancelled>());
        Assert.Equal(100, snapAlly.Entities.Single(e => e.Id == 1).Health);
    }

    // -----------------------------------------------------------------------
    // 5. PiercingLance
    // -----------------------------------------------------------------------

    [Fact]
    public void PiercingLance_HitsCardinalLineToBoardEdge_SkipsEmptyAndAllies_EmitsFiredBeforeHits()
    {
        var (arena, grid, entities, _) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 5, y: 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 10));
        PlaceEntity(grid, entities, id: 1, playerId: 1, x: 7, y: 10);  // ally (skipped)
        PlaceEntity(grid, entities, id: 2, playerId: 2, x: 9, y: 10);  // enemy 1
        PlaceEntity(grid, entities, id: 3, playerId: 3, x: 20, y: 10); // enemy 2
        PlaceEntity(grid, entities, id: 4, playerId: 2, x: 31, y: 10); // enemy 3 on edge
        PlaceEntity(grid, entities, id: 5, playerId: 2, x: 10, y: 11); // off-line enemy

        var (_, events) = arena.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Right)]));
        var eventList = events.ToList();
        var firedIndex = eventList.FindIndex(e => e is PiercingLanceFired);
        var firstHitIndex = eventList.FindIndex(e => e is EntityHitEvent);

        Assert.True(firedIndex >= 0 && firstHitIndex > firedIndex);
        var fired = (PiercingLanceFired)eventList[firedIndex];
        Assert.Equal((5, 10), (fired.OriginX, fired.OriginY));
        Assert.Equal((31, 10), (fired.EndX, fired.EndY));

        var hits = events.OfType<EntityHitEvent>().ToList();
        Assert.Equal([2, 3, 4], hits.Select(h => h.VictimId).OrderBy(id => id).ToArray());
        Assert.All(hits, h => Assert.Equal(DamageSource.PiercingLance, h.Source));
        Assert.Equal(100, entities[1].Health);
        Assert.Equal(100, entities[5].Health);
    }

    [Fact]
    public void PiercingLance_ZeroHitsStillEmitsFired_NoActionCancelled_EdgeOutwardSkipsFiring()
    {
        var (arena, grid, entities, _) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 5, y: 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 10));

        var (_, events) = arena.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Left)]));
        var fired = Assert.Single(events.OfType<PiercingLanceFired>());
        Assert.Equal((5, 10), (fired.OriginX, fired.OriginY));
        Assert.Equal((0, 10), (fired.EndX, fired.EndY));
        Assert.Empty(events.OfType<EntityHitEvent>());
        Assert.Empty(events.OfType<ActionCancelled>());

        // Board edge facing outward (end == origin) -> skips firing
        var (arenaEdge, gridEdge, entitiesEdge, _) = CreateCustomArena();
        PlaceEntity(gridEdge, entitiesEdge, id: 0, playerId: 1, x: 0, y: 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 10));

        var (_, edgeEvents) = arenaEdge.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Left)]));
        Assert.Empty(edgeEvents.OfType<PiercingLanceFired>());
        Assert.Empty(edgeEvents.OfType<EntityHitEvent>());
        Assert.Empty(edgeEvents.OfType<ActionCancelled>());
    }

    [Fact]
    public void PiercingLance_OrderIndependentAcrossCommandInsertionOrders()
    {
        var cmdA = new AttackCommand(1, 0, Direction.Right);
        var cmdB = new AttackCommand(2, 1, Direction.Left);

        var (arena1, grid1, entities1, _) = CreateCustomArena();
        PlaceEntity(grid1, entities1, id: 0, playerId: 1, x: 5, y: 10, health: 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 10));
        PlaceEntity(grid1, entities1, id: 1, playerId: 2, x: 12, y: 10, health: 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 10));

        var (arena2, grid2, entities2, _) = CreateCustomArena();
        PlaceEntity(grid2, entities2, id: 0, playerId: 1, x: 5, y: 10, health: 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 10));
        PlaceEntity(grid2, entities2, id: 1, playerId: 2, x: 12, y: 10, health: 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 10));

        var ticks1 = TickCommands.Collapse([cmdA, cmdB]);
        var ticks2 = TickCommands.Collapse([cmdB, cmdA]);

        var (s1, _) = arena1.Step(ticks1);
        var (s2, _) = arena2.Step(ticks2);

        Assert.Equal(entities1[0].IsAlive, entities2[0].IsAlive);
        Assert.Equal(entities1[1].IsAlive, entities2[1].IsAlive);
        Assert.Equal(entities1[0].Kills, entities2[0].Kills);
        Assert.Equal(entities1[1].Kills, entities2[1].Kills);
        Assert.Equal(entities1[0].Deaths, entities2[0].Deaths);
        Assert.Equal(entities1[1].Deaths, entities2[1].Deaths);
        Assert.Equal(s1.Entities.Count, s2.Entities.Count);
    }

    // -----------------------------------------------------------------------
    // 6. ReflectShield
    // -----------------------------------------------------------------------

    [Fact]
    public void ReflectShield_HalvesIncomingDamage_ReflectsFullRawDamage_StacksAcross3ShieldedTargets()
    {
        var (arena, grid, entities, _) = CreateCustomArena();
        // Attacker has WhirlwindBlade, surrounded by 3 ReflectShield enemies
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 10, y: 10, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 10));
        PlaceEntity(grid, entities, id: 1, playerId: 2, x: 10, y: 9, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));
        PlaceEntity(grid, entities, id: 2, playerId: 3, x: 11, y: 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));
        PlaceEntity(grid, entities, id: 3, playerId: 4, x: 9, y: 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));

        var (_, events) = arena.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));

        Assert.Equal(70, entities[0].Health); // 100 - 3 * 10
        Assert.Equal(95, entities[1].Health);
        Assert.Equal(95, entities[2].Health);
        Assert.Equal(95, entities[3].Health);
        Assert.Equal(3, events.OfType<EntityHitEvent>().Count(h => h.Source == DamageSource.Reflect && h.VictimId == 0 && h.Damage == 10));
    }

    [Fact]
    public void ReflectShield_NonRecursive_IgnoresFriendlyHits_KillCreditDedupes()
    {
        // Shielded attacker vs shielded defender: exactly 2 hits (no recursion)
        var (arena, grid, entities, _) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 10, y: 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));
        PlaceEntity(grid, entities, id: 1, playerId: 2, x: 10, y: 9, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));

        var (_, events) = arena.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
        var hits = events.OfType<EntityHitEvent>().ToList();
        Assert.Equal(2, hits.Count);
        Assert.Equal(95, entities[1].Health);
        Assert.Equal(90, entities[0].Health);

        // Friendly hit ignores reflect shield
        var (arenaF, gridF, entitiesF, _) = CreateCustomArena();
        PlaceEntity(gridF, entitiesF, id: 0, playerId: 1, x: 10, y: 10);
        PlaceEntity(gridF, entitiesF, id: 1, playerId: 1, x: 10, y: 9, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));

        var (_, evF) = arenaF.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
        var singleHit = Assert.Single(evF.OfType<EntityHitEvent>());
        Assert.Equal(10, singleHit.Damage);
        Assert.Equal(100, entitiesF[0].Health);
        Assert.Equal(90, entitiesF[1].Health);

        // Kill credit dedupes when reflect + melee both hit on lethal tick
        var (arenaK, gridK, entitiesK, _) = CreateCustomArena();
        PlaceEntity(gridK, entitiesK, id: 0, playerId: 1, x: 10, y: 10, health: 10);
        PlaceEntity(gridK, entitiesK, id: 1, playerId: 2, x: 10, y: 9, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));

        var (_, evK) = arenaK.Step(TickCommands.Collapse(
        [
            new AttackCommand(1, 0, Direction.Up),
            new AttackCommand(2, 1, Direction.Down)
        ]));
        var death = Assert.Single(evK.OfType<EntityDeathEvent>());
        Assert.Equal(0, death.VictimId);
        Assert.Equal(1, entitiesK[1].Kills);
        Assert.Equal([1], death.KillerIds!);
    }

    // -----------------------------------------------------------------------
    // 7. ShockwaveCore
    // -----------------------------------------------------------------------

    [Fact]
    public void ShockwaveCore_UnpickupableWhileArming_AutoCollectsAndDetonatesWhenBotStays_OrLeavesUncollectedIfSteppedOff()
    {
        // Case A: Bot steps onto arming core (ArmingTicksRemaining = 2) -> unpickupable
        // T: arming 2 -> 1 (not picked)
        // T+1: arming 1 -> 0 (not picked)
        // T+2: Phase 2 auto-collects (PowerUpPicked on T+2), Phase 3 detonates (ShockwaveDetonated on T+2)
        var (arena, grid, entities, powerUps) = CreateCustomArena(seed: 1, tick: 1);
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 10, y: 10);
        PlaceEntity(grid, entities, id: 1, playerId: 2, x: 12, y: 12); // corner of 5x5 (|dx|=2, |dy|=2)
        PlaceEntity(grid, entities, id: 2, playerId: 3, x: 13, y: 10); // outside 5x5 (|dx|=3)
        PlaceEntity(grid, entities, id: 3, playerId: 1, x: 11, y: 10); // ally inside 5x5
        PlacePowerUp(arena, powerUps, PowerUpType.ShockwaveCore, 10, 10, armingTicks: 2);

        // Tick 2: arming 2 -> 1
        var (s2, e2) = EmptyStep(arena);
        Assert.Single(s2.PowerUps);
        Assert.Equal(1, s2.PowerUps[0].ArmingTicksRemaining);
        Assert.DoesNotContain(e2, e => e is PowerUpPicked or ShockwaveDetonated);

        // Tick 3: arming 1 -> 0 (Phase 5)
        var (s3, e3) = EmptyStep(arena);
        Assert.Single(s3.PowerUps);
        Assert.Equal(0, s3.PowerUps[0].ArmingTicksRemaining);
        Assert.DoesNotContain(e3, e => e is PowerUpPicked or ShockwaveDetonated);

        // Tick 4: bot remained on (10, 10) -> auto-collects & detonates
        var (s4, e4) = EmptyStep(arena);
        Assert.Empty(s4.PowerUps);
        var list4 = e4.ToList();
        var picked = Assert.Single(list4.OfType<PowerUpPicked>());
        var detonated = Assert.Single(list4.OfType<ShockwaveDetonated>());
        Assert.Equal(4, picked.Tick);
        Assert.Equal(4, detonated.Tick);
        Assert.Equal((10, 10, GameRules.ShockwaveRadius), (detonated.X, detonated.Y, detonated.Radius));
        Assert.True(list4.IndexOf(detonated) < list4.FindIndex(e => e is EntityHitEvent));
        Assert.Equal(60, entities[1].Health);
        Assert.Equal(100, entities[2].Health);
        Assert.Equal(100, entities[3].Health);

        // Case B: Bot steps off in Phase 2 of tick + 1 -> core remains uncollected
        var (arenaB, gridB, entitiesB, powerUpsB) = CreateCustomArena(seed: 1, tick: 1);
        PlaceEntity(gridB, entitiesB, id: 0, playerId: 1, x: 10, y: 10);
        PlacePowerUp(arenaB, powerUpsB, PowerUpType.ShockwaveCore, 10, 10, armingTicks: 1);

        var (sb2, _) = EmptyStep(arenaB);
        Assert.Equal(0, sb2.PowerUps[0].ArmingTicksRemaining);

        var (sb3, eb3) = arenaB.Step(TickCommands.Collapse([new MoveCommand(1, 0, Direction.Right)]));
        Assert.Single(sb3.PowerUps);
        Assert.DoesNotContain(eb3, e => e is PowerUpPicked or ShockwaveDetonated);
    }

    [Fact]
    public void ShockwaveCore_Empty5x5StillEmitsDetonated_DoesNotTriggerReflect()
    {
        var (arena, grid, entities, powerUps) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 9, y: 10);
        PlacePowerUp(arena, powerUps, PowerUpType.ShockwaveCore, 10, 10, armingTicks: 0);

        var (_, events) = arena.Step(TickCommands.Collapse([new MoveCommand(1, 0, Direction.Right)]));
        var det = Assert.Single(events.OfType<ShockwaveDetonated>());
        Assert.Equal((10, 10, GameRules.ShockwaveRadius), (det.X, det.Y, det.Radius));
        Assert.Empty(events.OfType<EntityHitEvent>());

        // ReflectShield target inside 5x5 does NOT reflect shockwave damage
        var (arenaR, gridR, entitiesR, powerUpsR) = CreateCustomArena();
        PlaceEntity(gridR, entitiesR, id: 0, playerId: 1, x: 9, y: 10);
        PlaceEntity(gridR, entitiesR, id: 1, playerId: 2, x: 11, y: 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 10));
        PlacePowerUp(arenaR, powerUpsR, PowerUpType.ShockwaveCore, 10, 10, armingTicks: 0);

        var (_, evR) = arenaR.Step(TickCommands.Collapse([new MoveCommand(1, 0, Direction.Right)]));
        Assert.DoesNotContain(evR.OfType<EntityHitEvent>(), h => h.Source == DamageSource.Reflect);
        Assert.Equal(100, entitiesR[0].Health);
        Assert.Equal(80, entitiesR[1].Health); // (40 + 1) / 2
    }

    // -----------------------------------------------------------------------
    // 8. Cast events carry no damage/victim data & friendly fire preserved
    // -----------------------------------------------------------------------

    [Fact]
    public void CastEvents_CarryNoDamageOrVictimData_AndFriendlyFireRemainsWithZeroKillCredit()
    {
        foreach (var type in new[] { typeof(PiercingLanceFired), typeof(WhirlwindSwung), typeof(ShockwaveDetonated) })
        {
            var props = type.GetProperties().Select(p => p.Name).ToList();
            Assert.DoesNotContain(props, n => n.Contains("Damage", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(props, n => n.Contains("Victim", StringComparison.OrdinalIgnoreCase));
        }

        // Regular melee between allies still damages and awards 0 kill credit
        var (arena, grid, entities, _) = CreateCustomArena();
        PlaceEntity(grid, entities, id: 0, playerId: 1, x: 10, y: 10);
        PlaceEntity(grid, entities, id: 1, playerId: 1, x: 10, y: 9, health: 10);

        var (_, events) = arena.Step(TickCommands.Collapse([new AttackCommand(1, 0, Direction.Up)]));
        Assert.Single(events.OfType<EntityHitEvent>());
        var death = Assert.Single(events.OfType<EntityDeathEvent>());
        Assert.Equal(1, death.VictimId);
        Assert.Empty(death.KillerIds!);
        Assert.Equal(0, entities[0].Kills);
    }

    // -----------------------------------------------------------------------
    // 9. Determinism & JSON serialization
    // -----------------------------------------------------------------------

    [Fact]
    public void Determinism_SameSeedAndCommands_ProduceIdenticalPowerUpsBuffsAndEvents()
    {
        var arena1 = new ArenaObject(seed: 2026);
        var arena2 = new ArenaObject(seed: 2026);

        var join = TickCommands.Collapse([new JoinCommand(1), new JoinCommand(2)]);
        arena1.Step(join);
        arena2.Step(join);

        for (var t = 2; t <= 260; t++)
        {
            var cmds = TickCommands.Collapse(
            [
                new MoveCommand(1, 0, (Direction)(t % 4)),
                new MoveCommand(2, 1, (Direction)((t + 2) % 4))
            ]);
            var (g1, e1) = arena1.Step(cmds);
            var (g2, e2) = arena2.Step(cmds);

            Assert.Equal(g1.PowerUps, g2.PowerUps);
            Assert.Equal(g1.Entities, g2.Entities);
            Assert.Equal(e1, e2);
        }
    }

    [Fact]
    public void JsonSerialization_EnumsAsStrings_ActiveBuff_CastEvents_AndBackCompatDefaults()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        // Enums serialize as strings
        var hit = new EntityHitEvent(5, 0, 1, 10, 1, 2, DamageSource.PiercingLance);
        var hitJson = JsonSerializer.Serialize<Event>(hit, options);
        Assert.Contains("\"PiercingLance\"", hitJson);

        // ActiveBuff? null vs object
        var unbuffed = new EntitySnapshot(0, 1, 2, 3, true, 0, 0, 100, 10, null);
        var buffed = new EntitySnapshot(0, 1, 2, 3, true, 0, 0, 100, 10, new ActiveBuff(PowerUpType.ReflectShield, 77));
        Assert.Contains("\"buff\":null", JsonSerializer.Serialize(unbuffed, options));
        var buffedJson = JsonSerializer.Serialize(buffed, options);
        Assert.Contains("\"ReflectShield\"", buffedJson);
        Assert.Contains("\"ticksRemaining\":77", buffedJson);

        // Cast events round-trip with discriminators
        Event[] eventsToRoundTrip =
        [
            new PowerUpSpawned(40, 0, PowerUpType.ShockwaveCore, 10, 10, 40),
            new PowerUpPicked(81, 0, PowerUpType.ShockwaveCore, 1, 2, 10, 10, PowerUpType.WhirlwindBlade),
            new PowerUpExpired(240, 1, PowerUpType.RepairKit, 5, 5),
            new BuffExpired(101, 1, 2, PowerUpType.WhirlwindBlade),
            new PiercingLanceFired(12, 0, 1, 5, 10, 31, 10),
            new WhirlwindSwung(13, 0, 1, 10, 10),
            new ShockwaveDetonated(14, 0, 1, 10, 10, 2)
        ];

        string[] expectedDiscriminators =
        [
            "powerUpSpawned",
            "powerUpPicked",
            "powerUpExpired",
            "buffExpired",
            "piercingLanceFired",
            "whirlwindSwung",
            "shockwaveDetonated"
        ];

        for (var i = 0; i < eventsToRoundTrip.Length; i++)
        {
            var json = JsonSerializer.Serialize(eventsToRoundTrip[i], options);
            Assert.Contains($"\"$type\":\"{expectedDiscriminators[i]}\"", json);
            var roundTripped = JsonSerializer.Deserialize<Event>(json, options);
            Assert.Equal(eventsToRoundTrip[i], roundTripped);
        }

        // Old 9-arg EntitySnapshot JSON & old 3-arg GridSnapshot JSON deserialize with defaults
        const string oldEntityJson = """{"id":3,"playerId":1,"x":4,"y":5,"isAlive":true,"deaths":1,"kills":2,"health":80,"attackPower":10}""";
        var oldEntity = JsonSerializer.Deserialize<EntitySnapshot>(oldEntityJson, options)!;
        Assert.Null(oldEntity.Buff);

        const string oldGridJson = """{"width":32,"height":32,"entities":[]}""";
        var oldGrid = JsonSerializer.Deserialize<GridSnapshot>(oldGridJson, options)!;
        Assert.Empty(oldGrid.PowerUps);
    }
}
