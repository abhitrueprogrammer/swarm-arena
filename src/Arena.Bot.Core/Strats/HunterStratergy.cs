
using Arena.Bot.Core;
using Arena.Contracts;

class HunterStrategy : IEntityStrategy
{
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
            var attackDirection = GetDirectionTowards(
                entityPosition,
                new Position(adjacentEnemy.X, adjacentEnemy.Y));
            return new AttackDecision(entity.Id, attackDirection);
        }


        var closestEnemy = context.EnemyEntities
            .Where(e => e.IsAlive)
            .OrderBy(e => Math.Abs(e.X - entity.X) +
                Math.Abs(e.Y - entity.Y))
            .FirstOrDefault();

        if (closestEnemy is null)
        {
            return new SkipDecision(entity.Id);
        }

        var direction = GetDirectionTowards(
            entityPosition,
            new Position(closestEnemy.X, closestEnemy.Y));

        return new MoveDecision(entity.Id, direction);
    }


    private Direction GetDirectionTowards(Position from, Position to)
    {
        if (from.X < to.X) return Direction.Right;
        if (from.X > to.X) return Direction.Left;
        if (from.Y < to.Y) return Direction.Down;
        if (from.Y > to.Y) return Direction.Up;

        return Direction.Up;
    }
}