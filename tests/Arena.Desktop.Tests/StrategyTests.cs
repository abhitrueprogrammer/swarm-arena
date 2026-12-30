using Arena.Bot.Core;
using Arena.Contracts;

namespace Arena.Desktop.Tests;

public sealed class StrategyTests
{
    private const int LocalPlayerId = 1;
    private const int EnemyPlayerId = 2;

    private static EntitySnapshot MakeEntity(
        int id,
        int playerId,
        int x,
        int y,
        bool isAlive = true,
        int health = 100,
        int attackPower = 10,
        ActiveBuff? buff = null) =>
        new(
            id,
            playerId,
            x,
            y,
            isAlive,
            Deaths: 0,
            Kills: 0,
            Health: isAlive ? health : 0,
            AttackPower: attackPower,
            Buff: buff);

    private static EntityContext MakeContext(EntitySnapshot self, params EntitySnapshot[] others) =>
        MakeContext(self, others, powerUps: null, events: null);

    private static EntityContext MakeContext(
        EntitySnapshot self,
        IReadOnlyList<EntitySnapshot> others,
        IReadOnlyList<PowerUpSnapshot>? powerUps = null,
        IReadOnlyList<Event>? events = null,
        int tick = 10,
        int matchId = 1,
        int width = 32,
        int height = 32)
    {
        var all = new List<EntitySnapshot> { self };
        all.AddRange(others);
        var snapshot = new GridSnapshot(width, height, all)
        {
            Tick = tick,
            MatchId = matchId,
            PowerUps = powerUps ?? []
        };
        return new EntityContext(
            self.PlayerId,
            self.Id,
            snapshot,
            events ?? [],
            all.Where(e => e.PlayerId == self.PlayerId).ToList(),
            all.Where(e => e.PlayerId != self.PlayerId).ToList());
    }

    [Theory]
    [InlineData(5, 4, Direction.Up)]
    [InlineData(5, 6, Direction.Down)]
    [InlineData(4, 5, Direction.Left)]
    [InlineData(6, 5, Direction.Right)]
    public void HunterStrategy_AdjacentAliveEnemy_ReturnsAttackInEnemyDirection(
        int enemyX, int enemyY, Direction expectedDirection)
    {
        var self = MakeEntity(1, LocalPlayerId, 5, 5);
        var enemy = MakeEntity(2, EnemyPlayerId, enemyX, enemyY);
        var strategy = new HunterStrategy();

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(self.Id, attack.EntityId);
        Assert.Equal(expectedDirection, attack.Direction);
    }

    [Fact]
    public void HunterStrategy_IgnoresDeadAdjacentEnemy_AndMovesTowardClosestAliveEnemy()
    {
        var self = MakeEntity(1, LocalPlayerId, 5, 5);
        var deadAdjacent = MakeEntity(2, EnemyPlayerId, 5, 4, isAlive: false);
        var farEnemy = MakeEntity(3, EnemyPlayerId, 20, 20, isAlive: true);
        var closerEnemy = MakeEntity(4, EnemyPlayerId, 2, 5, isAlive: true);
        var strategy = new HunterStrategy();

        var decision = strategy.Decide(self, MakeContext(self, deadAdjacent, farEnemy, closerEnemy));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(self.Id, move.EntityId);
        Assert.Equal(Direction.Left, move.Direction);
    }

    [Fact]
    public void HunterStrategy_NoAliveEnemies_ReturnsSkipDecision()
    {
        var self = MakeEntity(1, LocalPlayerId, 5, 5);
        var deadEnemy = MakeEntity(2, EnemyPlayerId, 6, 5, isAlive: false);
        var strategy = new HunterStrategy();

        var decision = strategy.Decide(self, MakeContext(self, deadEnemy));

        var skip = Assert.IsType<SkipDecision>(decision);
        Assert.Equal(self.Id, skip.EntityId);
    }

    [Fact]
    public void RandomWalkerStrategy_AdjacentAliveEnemy_AttacksAdjacentEnemy()
    {
        var self = MakeEntity(1, LocalPlayerId, 5, 5);
        var enemy = MakeEntity(2, EnemyPlayerId, 6, 5, isAlive: true);
        var strategy = new RandomWalkerStrategy();

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(self.Id, attack.EntityId);
        Assert.Equal(Direction.Right, attack.Direction);
    }

    [Fact]
    public void RandomWalkerStrategy_NoAdjacentAliveEnemy_ReturnsMoveWithValidDirection()
    {
        var self = MakeEntity(1, LocalPlayerId, 5, 5);
        var deadAdjacent = MakeEntity(2, EnemyPlayerId, 6, 5, isAlive: false);
        var strategy = new RandomWalkerStrategy();

        var decision = strategy.Decide(self, MakeContext(self, deadAdjacent));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(self.Id, move.EntityId);
        Assert.True(Enum.IsDefined(move.Direction));
    }

    // -------------------------------------------------------------------------
    // BuiltInStrategies smoke tests
    // -------------------------------------------------------------------------

    [Fact]
    public void BuiltInStrategies_HasUniqueIds_AndAllFactoriesRunWithoutThrowing()
    {
        var all = BuiltInStrategies.All;
        Assert.Equal(12, all.Count);
        Assert.Equal(all.Count, all.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count());

        var self = MakeEntity(1, LocalPlayerId, 15, 15);
        var emptyContext = MakeContext(self);

        foreach (var definition in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(definition.Id));
            Assert.False(string.IsNullOrWhiteSpace(definition.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(definition.Description));

            var first = definition.Create();
            var second = definition.Create();
            Assert.NotSame(first, second);

            var decision = first.Decide(self, emptyContext);
            Assert.True(decision is MoveDecision or AttackDecision or SkipDecision);
        }
    }

    // -------------------------------------------------------------------------
    // Wave 1: PreFireKiterStrategy
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(7, 5, Direction.Right)] // straight dist 2 -> enemy steps Left to (6,5)
    [InlineData(6, 6, Direction.Down)]  // diagonal dist 2 -> Hunter steps X-first Left to (5,6)
    public void PreFireKiter_EnemyAtDistanceTwo_PreFiresPredictedEmptyTile(
        int enemyX, int enemyY, Direction expectedDirection)
    {
        var self = MakeEntity(1, LocalPlayerId, 5, 5);
        var enemy = MakeEntity(2, EnemyPlayerId, enemyX, enemyY);
        var strategy = new PreFireKiterStrategy();

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(self.Id, attack.EntityId);
        Assert.Equal(expectedDirection, attack.Direction);
    }

    [Fact]
    public void PreFireKiter_AdjacentHealthyEnemy_StepsBackToDistanceTwoOrMore()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var enemy = MakeEntity(2, EnemyPlayerId, 11, 10, health: 100);
        var strategy = new PreFireKiterStrategy(greedRatio: 0.0);

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var move = Assert.IsType<MoveDecision>(decision);
        var (nx, ny) = DirectionExtensions.GetDestinationCoords(self.X, self.Y, move.Direction);
        Assert.True(Math.Abs(nx - enemy.X) + Math.Abs(ny - enemy.Y) >= 2);
    }

    [Fact]
    public void PreFireKiter_AdjacentNearEdge_LTurnsAwayFromWall()
    {
        var self = MakeEntity(1, LocalPlayerId, 0, 10);
        var enemy = MakeEntity(2, EnemyPlayerId, 0, 9, health: 100);
        var strategy = new PreFireKiterStrategy(greedRatio: 0.0);

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Right, move.Direction);
    }

    [Fact]
    public void PreFireKiter_WithWhirlwindBlade_SwingsAtDiagonalEnemy()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 50));
        var enemy = MakeEntity(2, EnemyPlayerId, 11, 11);
        var strategy = new PreFireKiterStrategy();

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        Assert.IsType<AttackDecision>(decision);
    }

    [Fact]
    public void PreFireKiter_WithPiercingLance_FiresRayWithMostEnemiesThroughAlly()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 50));
        var ally = MakeEntity(2, LocalPlayerId, 12, 10);
        var enemyRight1 = MakeEntity(3, EnemyPlayerId, 14, 10);
        var enemyRight2 = MakeEntity(4, EnemyPlayerId, 20, 10);
        var enemyUp = MakeEntity(5, EnemyPlayerId, 10, 4);
        var strategy = new PreFireKiterStrategy();

        var decision = strategy.Decide(self, MakeContext(self, ally, enemyRight1, enemyRight2, enemyUp));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(Direction.Right, attack.Direction);
    }

    // -------------------------------------------------------------------------
    // Wave 1: EvenStepEvaderStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void EvenStepEvader_OddDistanceAtSafeRange_SkipsToResyncParity()
    {
        var self = MakeEntity(1, LocalPlayerId, 5, 5);
        var enemy = MakeEntity(2, EnemyPlayerId, 8, 5); // dist 3 (odd)
        var strategy = new EvenStepEvaderStrategy();

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var skip = Assert.IsType<SkipDecision>(decision);
        Assert.Equal(self.Id, skip.EntityId);
    }

    [Fact]
    public void EvenStepEvader_EvenDistance_MovesWhileStayingAtDistanceTwoOrMore()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var enemy = MakeEntity(2, EnemyPlayerId, 12, 10); // dist 2 (even)
        var strategy = new EvenStepEvaderStrategy();

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var move = Assert.IsType<MoveDecision>(decision);
        var (nx, ny) = DirectionExtensions.GetDestinationCoords(self.X, self.Y, move.Direction);
        Assert.True(Math.Abs(nx - enemy.X) + Math.Abs(ny - enemy.Y) >= 2);
    }

    [Fact]
    public void EvenStepEvader_AdjacentHealthyEnemy_StepsOff()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var enemy = MakeEntity(2, EnemyPlayerId, 11, 10, health: 100);
        var strategy = new EvenStepEvaderStrategy(diveThresholdHp: 20);

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var move = Assert.IsType<MoveDecision>(decision);
        var (nx, ny) = DirectionExtensions.GetDestinationCoords(self.X, self.Y, move.Direction);
        Assert.True(Math.Abs(nx - enemy.X) + Math.Abs(ny - enemy.Y) >= 2);
    }

    [Fact]
    public void EvenStepEvader_AdjacentLowHpNonReflectEnemy_Dives()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var enemy = MakeEntity(2, EnemyPlayerId, 11, 10, health: 15);
        var strategy = new EvenStepEvaderStrategy(diveThresholdHp: 20);

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(Direction.Right, attack.Direction);
    }

    [Fact]
    public void EvenStepEvader_WithPiercingLance_FiresNonReflectRay()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 50));
        var reflectEnemy = MakeEntity(2, EnemyPlayerId, 14, 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 50));
        var normalEnemy = MakeEntity(3, EnemyPlayerId, 10, 14);
        var strategy = new EvenStepEvaderStrategy();

        var decision = strategy.Decide(self, MakeContext(self, reflectEnemy, normalEnemy));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(Direction.Down, attack.Direction);
    }

    // -------------------------------------------------------------------------
    // Wave 1: MoveBlockerStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void MoveBlocker_FleeingLowHpEnemyHeadingToRepairKit_BlocksPredictedTile()
    {
        // Enemy at (10,10) heading Right toward RepairKit at (15,10) -> predicted next tile is (11,10).
        var self = MakeEntity(1, LocalPlayerId, 11, 11);
        var enemy = MakeEntity(2, EnemyPlayerId, 10, 10, health: 30);
        var kit = new PowerUpSnapshot(1, PowerUpType.RepairKit, 15, 10, TicksRemaining: 100);
        var strategy = new MoveBlockerStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [kit]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Up, move.Direction); // steps onto (11,10)
    }

    [Fact]
    public void MoveBlocker_PowerUpRunner_BlocksPredictedTile()
    {
        // Healthy enemy at (10,10) near ready WhirlwindBlade at (14,10) -> predicted tile is (11,10).
        var self = MakeEntity(1, LocalPlayerId, 11, 9);
        var enemy = MakeEntity(2, EnemyPlayerId, 10, 10, health: 100);
        var blade = new PowerUpSnapshot(1, PowerUpType.WhirlwindBlade, 14, 10, TicksRemaining: 100);
        var strategy = new MoveBlockerStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [blade]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Down, move.Direction); // steps onto (11,10)
    }

    [Fact]
    public void MoveBlocker_HoldPatienceExceeded_AttacksAdjacentEnemy_AndResetsOnMatchEnded()
    {
        var self = MakeEntity(1, LocalPlayerId, 11, 11);
        var enemy = MakeEntity(2, EnemyPlayerId, 10, 10, health: 30);
        var kit = new PowerUpSnapshot(1, PowerUpType.RepairKit, 15, 10, TicksRemaining: 100);
        var strategy = new MoveBlockerStrategy(holdPatienceTicks: 2);

        // First two ticks block (11,10) -> counter reaches 2.
        Assert.IsType<MoveDecision>(strategy.Decide(self, MakeContext(self, [enemy], powerUps: [kit], tick: 1)));
        Assert.IsType<MoveDecision>(strategy.Decide(self, MakeContext(self, [enemy], powerUps: [kit], tick: 2)));

        // Move self adjacent to enemy on tick 3: patience reached -> attacks!
        var adjacentSelf = MakeEntity(1, LocalPlayerId, 11, 10);
        var attackDecision = strategy.Decide(adjacentSelf, MakeContext(adjacentSelf, [enemy], powerUps: [kit], tick: 3));
        Assert.IsType<AttackDecision>(attackDecision);

        // MatchEnded resets hold counter so blocking resumes cleanly.
        var afterReset = strategy.Decide(
            self,
            MakeContext(self, [enemy], powerUps: [kit], events: [new MatchEnded(4, [1], 1)], tick: 4));
        Assert.IsType<MoveDecision>(afterReset);
    }

    // -------------------------------------------------------------------------
    // Wave 1: LowHpFinisherStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void LowHpFinisher_AdjacentHealthyEnemy_StepsAwayInsteadOfAttacking()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var healthy = MakeEntity(2, EnemyPlayerId, 11, 10, health: 80);
        var strategy = new LowHpFinisherStrategy();

        var decision = strategy.Decide(self, MakeContext(self, healthy));

        var move = Assert.IsType<MoveDecision>(decision);
        var (nx, ny) = DirectionExtensions.GetDestinationCoords(self.X, self.Y, move.Direction);
        Assert.True(Math.Abs(nx - healthy.X) + Math.Abs(ny - healthy.Y) >= 2);
    }

    [Fact]
    public void LowHpFinisher_AdjacentLowHpNonReflectEnemy_AttacksLowestHp()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var lowA = MakeEntity(2, EnemyPlayerId, 11, 10, health: 25);
        var lowB = MakeEntity(3, EnemyPlayerId, 10, 9, health: 10);
        var strategy = new LowHpFinisherStrategy();

        var decision = strategy.Decide(self, MakeContext(self, lowA, lowB));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(Direction.Up, attack.Direction);
    }

    [Fact]
    public void LowHpFinisher_AdjacentLowHpReflectShieldEnemy_AvoidsAttackAndStepsBack()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var reflectLow = MakeEntity(2, EnemyPlayerId, 11, 10, health: 20, buff: new ActiveBuff(PowerUpType.ReflectShield, 40));
        var strategy = new LowHpFinisherStrategy();

        var decision = strategy.Decide(self, MakeContext(self, reflectLow));

        Assert.IsType<MoveDecision>(decision);
    }

    [Fact]
    public void LowHpFinisher_AtHoverDistanceFromDamagedEnemy_Skips()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var damaged = MakeEntity(2, EnemyPlayerId, 12, 10, health: 35); // dist 2, above lethal 10
        var strategy = new LowHpFinisherStrategy(maxHoverHp: 40);

        var decision = strategy.Decide(self, MakeContext(self, damaged));

        Assert.IsType<SkipDecision>(decision);
    }

    [Fact]
    public void LowHpFinisher_SeeksNearbyReadyShockwaveCoreNearWeakenedEnemies()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var core = new PowerUpSnapshot(1, PowerUpType.ShockwaveCore, 12, 10, TicksRemaining: 100, ArmingTicksRemaining: 0);
        var weakEnemy = MakeEntity(2, EnemyPlayerId, 13, 10, health: 30);
        var strategy = new LowHpFinisherStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [weakEnemy], powerUps: [core]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Right, move.Direction);
    }

    // -------------------------------------------------------------------------
    // Wave 1: VendettaChaserStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void VendettaChaser_LocksAttackerFromHitEvent_AndIgnoresCloserEnemy()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var closer = MakeEntity(2, EnemyPlayerId, 10, 12); // Down, dist 2
        var attacker = MakeEntity(3, EnemyPlayerId, 15, 10); // Right, dist 5
        var hit = new EntityHitEvent(10, attacker.Id, self.Id, 10, EnemyPlayerId, LocalPlayerId);
        var strategy = new VendettaChaserStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [closer, attacker], events: [hit], tick: 10));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Right, move.Direction);
    }

    [Fact]
    public void VendettaChaser_ResetsLockOnMatchEnded_AndOnTickRewind()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var closer = MakeEntity(2, EnemyPlayerId, 10, 12); // Down, dist 2
        var attacker = MakeEntity(3, EnemyPlayerId, 15, 10); // Right, dist 5
        var hit = new EntityHitEvent(10, attacker.Id, self.Id, 10, EnemyPlayerId, LocalPlayerId);
        var strategy = new VendettaChaserStrategy();

        // Lock attacker on tick 10.
        var locked = strategy.Decide(self, MakeContext(self, [closer, attacker], events: [hit], tick: 10));
        Assert.Equal(Direction.Right, Assert.IsType<MoveDecision>(locked).Direction);

        // MatchEnded clears lock -> chases closer enemy (Down).
        var afterMatchEnd = strategy.Decide(
            self,
            MakeContext(self, [closer, attacker], events: [new MatchEnded(11, [1], 1)], tick: 11));
        Assert.Equal(Direction.Down, Assert.IsType<MoveDecision>(afterMatchEnd).Direction);

        // Lock again on tick 12, then rewind to tick 5 -> clears lock!
        var lockedAgain = strategy.Decide(
            self,
            MakeContext(self, [closer, attacker], events: [new EntityHitEvent(12, attacker.Id, self.Id, 10, EnemyPlayerId, LocalPlayerId)], tick: 12));
        Assert.Equal(Direction.Right, Assert.IsType<MoveDecision>(lockedAgain).Direction);

        var afterRewind = strategy.Decide(self, MakeContext(self, [closer, attacker], tick: 5));
        Assert.Equal(Direction.Down, Assert.IsType<MoveDecision>(afterRewind).Direction);
    }

    [Fact]
    public void VendettaChaser_LockedTargetDies_ChainLocksNearestEnemyWithinRange()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var attacker = MakeEntity(2, EnemyPlayerId, 14, 10);
        var nearby = MakeEntity(3, EnemyPlayerId, 10, 15); // dist 5 <= 6
        var far = MakeEntity(4, EnemyPlayerId, 30, 30);
        var hit = new EntityHitEvent(10, attacker.Id, self.Id, 10, EnemyPlayerId, LocalPlayerId);
        var strategy = new VendettaChaserStrategy();

        strategy.Decide(self, MakeContext(self, [attacker, nearby, far], events: [hit], tick: 10));

        // Attacker dies -> chain-locks nearby (Down).
        var deadAttacker = MakeEntity(2, EnemyPlayerId, 14, 10, isAlive: false);
        var decision = strategy.Decide(self, MakeContext(self, [deadAttacker, nearby, far], tick: 11));
        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Down, move.Direction);
    }

    [Fact]
    public void VendettaChaser_DetoursForCloseWhirlwindBlade_IgnoresDistantRepairKit()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, health: 40);
        var enemy = MakeEntity(2, EnemyPlayerId, 20, 10);
        var blade = new PowerUpSnapshot(1, PowerUpType.WhirlwindBlade, 10, 8, TicksRemaining: 100); // dist 2
        var farKit = new PowerUpSnapshot(2, PowerUpType.RepairKit, 10, 12, TicksRemaining: 100); // dist 2
        var strategy = new VendettaChaserStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [blade, farKit]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Up, move.Direction);
    }

    // -------------------------------------------------------------------------
    // Wave 1: SurroundPackStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void SurroundPack_FourBotsAssignDistinctCardinalSlotsAroundTarget()
    {
        var target = MakeEntity(100, EnemyPlayerId, 15, 15);
        var b1 = MakeEntity(1, LocalPlayerId, 15, 12); // Up
        var b2 = MakeEntity(2, LocalPlayerId, 15, 18); // Down
        var b3 = MakeEntity(3, LocalPlayerId, 12, 15); // Left
        var b4 = MakeEntity(4, LocalPlayerId, 18, 15); // Right
        var all = new[] { b1, b2, b3, b4, target };
        var strategy = new SurroundPackStrategy(maxBotsPerTarget: 4);

        var destinations = new HashSet<(int X, int Y)>();
        foreach (var bot in new[] { b1, b2, b3, b4 })
        {
            var others = all.Where(e => e.Id != bot.Id).ToList();
            var decision = strategy.Decide(bot, MakeContext(bot, others));
            var move = Assert.IsType<MoveDecision>(decision);
            destinations.Add(DirectionExtensions.GetDestinationCoords(bot.X, bot.Y, move.Direction));
        }

        Assert.Equal(4, destinations.Count);
    }

    [Fact]
    public void SurroundPack_FifthBotOverflowsToNextTarget()
    {
        var enemyA = MakeEntity(100, EnemyPlayerId, 10, 10, health: 50);
        var enemyB = MakeEntity(101, EnemyPlayerId, 25, 25, health: 100);
        var b1 = MakeEntity(1, LocalPlayerId, 9, 10);
        var b2 = MakeEntity(2, LocalPlayerId, 11, 10);
        var b3 = MakeEntity(3, LocalPlayerId, 10, 9);
        var b4 = MakeEntity(4, LocalPlayerId, 10, 11);
        var b5 = MakeEntity(5, LocalPlayerId, 12, 12); // closer to A, but overflow pushes it to B
        var all = new[] { b1, b2, b3, b4, b5, enemyA, enemyB };
        var strategy = new SurroundPackStrategy(maxBotsPerTarget: 4);

        var othersForB5 = all.Where(e => e.Id != b5.Id).ToList();
        var decision = strategy.Decide(b5, MakeContext(b5, othersForB5));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.True(move.Direction is Direction.Right or Direction.Down);
    }

    [Fact]
    public void SurroundPack_ClosestPackBotStealsNearbyReadyShockwaveCore()
    {
        var enemy = MakeEntity(100, EnemyPlayerId, 20, 20);
        var closerBot = MakeEntity(1, LocalPlayerId, 10, 10);
        var fartherBot = MakeEntity(2, LocalPlayerId, 10, 12);
        var core = new PowerUpSnapshot(1, PowerUpType.ShockwaveCore, 10, 8, TicksRemaining: 100, ArmingTicksRemaining: 0);
        var strategy = new SurroundPackStrategy();

        var d1 = strategy.Decide(closerBot, MakeContext(closerBot, [fartherBot, enemy], powerUps: [core]));
        Assert.Equal(Direction.Up, Assert.IsType<MoveDecision>(d1).Direction);

        var d2 = strategy.Decide(fartherBot, MakeContext(fartherBot, [closerBot, enemy], powerUps: [core]));
        Assert.NotEqual(Direction.Up, Assert.IsType<MoveDecision>(d2).Direction);
    }

    // -------------------------------------------------------------------------
    // Wave 2: ReflectTankStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void ReflectTank_WithActiveShield_DivesTowardDensestCluster()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 20));
        var loneEnemy = MakeEntity(2, EnemyPlayerId, 10, 7); // Up, cluster size 1
        var clusterA = MakeEntity(3, EnemyPlayerId, 18, 10); // Right, cluster size 2
        var clusterB = MakeEntity(4, EnemyPlayerId, 19, 10);
        var strategy = new ReflectTankStrategy(bailTickThreshold: 8);

        var decision = strategy.Decide(self, MakeContext(self, loneEnemy, clusterA, clusterB));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Right, move.Direction);
    }

    [Fact]
    public void ReflectTank_WithExpiringShield_DisengagesFromNearbyEnemies()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 5));
        var enemy = MakeEntity(2, EnemyPlayerId, 11, 10);
        var strategy = new ReflectTankStrategy(bailTickThreshold: 8);

        var decision = strategy.Decide(self, MakeContext(self, enemy));

        var move = Assert.IsType<MoveDecision>(decision);
        var (nx, ny) = DirectionExtensions.GetDestinationCoords(self.X, self.Y, move.Direction);
        Assert.True(Math.Abs(nx - enemy.X) + Math.Abs(ny - enemy.Y) > 1);
    }

    [Fact]
    public void ReflectTank_WithoutShield_HuntsReadyReflectShield()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, health: 100);
        var enemy = MakeEntity(2, EnemyPlayerId, 10, 20);
        var shield = new PowerUpSnapshot(1, PowerUpType.ReflectShield, 15, 10, TicksRemaining: 100);
        var strategy = new ReflectTankStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [shield]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Right, move.Direction);
    }

    [Fact]
    public void ReflectTank_HoldingShield_AvoidsOverwritingWithWhirlwindOrLance()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.ReflectShield, 40));
        var enemy = MakeEntity(2, EnemyPlayerId, 15, 10);
        var blockingLance = new PowerUpSnapshot(1, PowerUpType.PiercingLance, 11, 10, TicksRemaining: 100);
        var strategy = new ReflectTankStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [blockingLance]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.NotEqual(Direction.Right, move.Direction);
    }

    // -------------------------------------------------------------------------
    // Wave 2: PowerUpDenierStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void PowerUpDenier_DenyOverSelfBuffTrue_ChasesRepairKitAtFullHpAndCompetingBuff()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, health: 100, buff: new ActiveBuff(PowerUpType.PiercingLance, 80));
        var kit = new PowerUpSnapshot(1, PowerUpType.RepairKit, 13, 10, TicksRemaining: 100);
        var blade = new PowerUpSnapshot(2, PowerUpType.WhirlwindBlade, 10, 15, TicksRemaining: 100);
        var strategy = new PowerUpDenierStrategy(denyOverSelfBuff: true);

        var d1 = strategy.Decide(self, MakeContext(self, [], powerUps: [kit]));
        Assert.Equal(Direction.Right, Assert.IsType<MoveDecision>(d1).Direction);

        var d2 = strategy.Decide(self, MakeContext(self, [], powerUps: [blade]));
        Assert.Equal(Direction.Down, Assert.IsType<MoveDecision>(d2).Direction);
    }

    [Fact]
    public void PowerUpDenier_DenyOverSelfBuffFalse_IgnoresCompetingTimedBuff()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 80));
        var blade = new PowerUpSnapshot(1, PowerUpType.WhirlwindBlade, 12, 10, TicksRemaining: 100);
        var kit = new PowerUpSnapshot(2, PowerUpType.RepairKit, 10, 15, TicksRemaining: 100);
        var strategy = new PowerUpDenierStrategy(denyOverSelfBuff: false);

        var decision = strategy.Decide(self, MakeContext(self, [], powerUps: [blade, kit]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Down, move.Direction);
    }

    [Fact]
    public void PowerUpDenier_AdjacentToReadyPickup_StepsOntoPickupOverFighting()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var enemy = MakeEntity(2, EnemyPlayerId, 9, 10);
        var shield = new PowerUpSnapshot(1, PowerUpType.ReflectShield, 11, 10, TicksRemaining: 100);
        var strategy = new PowerUpDenierStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [shield]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Right, move.Direction);
    }

    [Fact]
    public void PowerUpDenier_AdjacentToArmingShockwaveCore_WaitsInsteadOfSteppingEarly()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var core = new PowerUpSnapshot(1, PowerUpType.ShockwaveCore, 11, 10, TicksRemaining: 200, ArmingTicksRemaining: 10);
        var strategy = new PowerUpDenierStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [], powerUps: [core]));

        Assert.IsType<SkipDecision>(decision);
    }

    // -------------------------------------------------------------------------
    // Wave 2: RailSniperStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void RailSniper_WithPiercingLance_ShootsThroughAlliesAtMostEnemies()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 60));
        var ally = MakeEntity(2, LocalPlayerId, 11, 10);
        var enemyRight1 = MakeEntity(3, EnemyPlayerId, 15, 10);
        var enemyRight2 = MakeEntity(4, EnemyPlayerId, 25, 10);
        var enemyDown = MakeEntity(5, EnemyPlayerId, 10, 12);
        var strategy = new RailSniperStrategy();

        var decision = strategy.Decide(self, MakeContext(self, ally, enemyRight1, enemyRight2, enemyDown));

        var attack = Assert.IsType<AttackDecision>(decision);
        Assert.Equal(Direction.Right, attack.Direction);
    }

    [Fact]
    public void RailSniper_WithPiercingLance_AvoidsOverwritingWithOtherTimedBuffs()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 60));
        var enemy = MakeEntity(2, EnemyPlayerId, 15, 12); // aligning Right to (15,10) or Down to (10,12)
        var shield = new PowerUpSnapshot(1, PowerUpType.ReflectShield, 10, 11, TicksRemaining: 100);
        var blade = new PowerUpSnapshot(2, PowerUpType.WhirlwindBlade, 11, 10, TicksRemaining: 100);
        var strategy = new RailSniperStrategy(preferAllyShield: false);

        var decision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [shield, blade]));

        var skipOrMove = decision;
        if (skipOrMove is MoveDecision move)
        {
            Assert.NotEqual(Direction.Down, move.Direction);
            Assert.NotEqual(Direction.Right, move.Direction);
        }
        else
        {
            Assert.IsType<SkipDecision>(skipOrMove);
        }
    }

    [Fact]
    public void RailSniper_WithoutLance_HuntsReadyPiercingLance()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, health: 100);
        var lance = new PowerUpSnapshot(1, PowerUpType.PiercingLance, 10, 14, TicksRemaining: 100);
        var blade = new PowerUpSnapshot(2, PowerUpType.WhirlwindBlade, 11, 10, TicksRemaining: 100);
        var strategy = new RailSniperStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [], powerUps: [lance, blade]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Down, move.Direction);
    }

    [Fact]
    public void RailSniper_WithoutLanceOrPowerUps_PositionsBehindHealthiestAlly()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var ally = MakeEntity(2, LocalPlayerId, 12, 10, health: 90);
        var enemy = MakeEntity(3, EnemyPlayerId, 20, 10);
        var strategy = new RailSniperStrategy(preferAllyShield: true);

        // Ideal tile behind ally (12,10) relative to enemy (20,10) is (11,10).
        var decision = strategy.Decide(self, MakeContext(self, ally, enemy));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.Equal(Direction.Right, move.Direction);
    }

    // -------------------------------------------------------------------------
    // Wave 2: SmartLooterStrategy
    // -------------------------------------------------------------------------

    [Fact]
    public void SmartLooter_DoesNotOverwriteSuperiorActiveBuff_AndPathsAroundIt()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10, health: 50, buff: new ActiveBuff(PowerUpType.PiercingLance, 60));
        var forbiddenBlade = new PowerUpSnapshot(1, PowerUpType.WhirlwindBlade, 11, 10, TicksRemaining: 100);
        var repairKit = new PowerUpSnapshot(2, PowerUpType.RepairKit, 13, 10, TicksRemaining: 100);
        var strategy = new SmartLooterStrategy();

        var decision = strategy.Decide(self, MakeContext(self, [], powerUps: [forbiddenBlade, repairKit]));

        var move = Assert.IsType<MoveDecision>(decision);
        Assert.NotEqual(Direction.Right, move.Direction);
    }

    [Fact]
    public void SmartLooter_GrabsInstantRepairKitWhileBuffed_AndIgnoresAtFullHp()
    {
        var wounded = MakeEntity(1, LocalPlayerId, 10, 10, health: 40, buff: new ActiveBuff(PowerUpType.PiercingLance, 60));
        var fullHp = MakeEntity(1, LocalPlayerId, 10, 10, health: 100);
        var kit = new PowerUpSnapshot(1, PowerUpType.RepairKit, 12, 10, TicksRemaining: 100);
        var strategy = new SmartLooterStrategy();

        var woundedDecision = strategy.Decide(wounded, MakeContext(wounded, [], powerUps: [kit]));
        Assert.Equal(Direction.Right, Assert.IsType<MoveDecision>(woundedDecision).Direction);

        var fullHpDecision = strategy.Decide(fullHp, MakeContext(fullHp, [], powerUps: [kit]));
        Assert.IsType<SkipDecision>(fullHpDecision);
    }

    [Fact]
    public void SmartLooter_ArmingShockwaveCore_HoldsUntilOneTickThenStepsOn()
    {
        var self = MakeEntity(1, LocalPlayerId, 10, 10);
        var enemy = MakeEntity(2, EnemyPlayerId, 12, 10);
        var strategy = new SmartLooterStrategy();

        var arming = new PowerUpSnapshot(1, PowerUpType.ShockwaveCore, 11, 10, TicksRemaining: 200, ArmingTicksRemaining: 5);
        var holdDecision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [arming]));
        Assert.IsType<SkipDecision>(holdDecision);

        var readyNextTick = new PowerUpSnapshot(1, PowerUpType.ShockwaveCore, 11, 10, TicksRemaining: 200, ArmingTicksRemaining: 1);
        var grabDecision = strategy.Decide(self, MakeContext(self, [enemy], powerUps: [readyNextTick]));
        Assert.Equal(Direction.Right, Assert.IsType<MoveDecision>(grabDecision).Direction);
    }

    [Fact]
    public void SmartLooter_ActivePiercingLanceAndWhirlwind_ExecutesBuffAttacks()
    {
        var lanceSelf = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.PiercingLance, 50));
        var farEnemy = MakeEntity(2, EnemyPlayerId, 18, 10);
        var strategy = new SmartLooterStrategy();

        var lanceDecision = strategy.Decide(lanceSelf, MakeContext(lanceSelf, farEnemy));
        Assert.Equal(Direction.Right, Assert.IsType<AttackDecision>(lanceDecision).Direction);

        var bladeSelf = MakeEntity(1, LocalPlayerId, 10, 10, buff: new ActiveBuff(PowerUpType.WhirlwindBlade, 50));
        var diagEnemy = MakeEntity(2, EnemyPlayerId, 11, 11);

        var bladeDecision = strategy.Decide(bladeSelf, MakeContext(bladeSelf, diagEnemy));
        Assert.IsType<AttackDecision>(bladeDecision);
    }
}
