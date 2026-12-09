using Arena.Bot.Core;
using Arena.Contracts;

namespace Arena.Desktop.Tests;

public sealed class StrategyTests
{
    private const int LocalPlayerId = 1;
    private const int EnemyPlayerId = 2;

    private static EntitySnapshot MakeEntity(int id, int playerId, int x, int y, bool isAlive = true) =>
        new(id, playerId, x, y, isAlive, Deaths: 0, Kills: 0, Health: isAlive ? 100 : 0, AttackPower: 10);

    private static EntityContext MakeContext(EntitySnapshot self, params EntitySnapshot[] others)
    {
        var all = new List<EntitySnapshot> { self };
        all.AddRange(others);
        var snapshot = new GridSnapshot(32, 32, all);
        return new EntityContext(
            LocalPlayerId,
            self.Id,
            snapshot,
            [],
            all.Where(e => e.PlayerId == LocalPlayerId).ToList(),
            all.Where(e => e.PlayerId != LocalPlayerId).ToList());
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
}
