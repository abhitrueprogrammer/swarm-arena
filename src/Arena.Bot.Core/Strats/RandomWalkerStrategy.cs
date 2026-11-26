using Arena.Bot.Core;
using Arena.Contracts;

public class RandomWalkerStrategy : IEntityStrategy
{
    private static readonly Random _random = new();

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var entityPosition = new Position(entity.X, entity.Y);
        // if entity is up, down, left or right attack in that direction
        var adjacentEnemy = context.EnemyEntities
            .Where(e => e.IsAlive)
            .FirstOrDefault(e => Math.Abs(e.X - entity.X) +
                Math.Abs(e.Y - entity.Y) == 1);

        if (adjacentEnemy is not null)
        {
            var attackDirection = DirectionExtensions.GetDirectionTowards(
                entityPosition,
                new Position(adjacentEnemy.X, adjacentEnemy.Y));
            return new AttackDecision(entity.Id, attackDirection);
        }

        var direction = (Direction)_random.Next(0, 4); // Randomly choose a direction

        return new MoveDecision(entity.Id, direction);
    }
}