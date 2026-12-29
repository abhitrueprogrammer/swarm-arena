using Arena.Bot.Core;
using Arena.Contracts;

public sealed class PreFireKiterStrategy : IEntityStrategy
{
    private static readonly Direction[] CardinalDirections =
    [
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    ];

    private readonly double _greedRatio;

    public PreFireKiterStrategy(double greedRatio = 0.0)
    {
        _greedRatio = double.IsNaN(greedRatio)
            ? 0.0
            : Math.Clamp(greedRatio, 0.0, 1.0);
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var snapshot = context.Snapshot;
        var entityPosition = new Position(entity.X, entity.Y);

        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        if (livingEnemies.Count == 0)
        {
            return new SkipDecision(entity.Id);
        }

        // Phase 6.1 power-up hooks.
        if (entity.Buff?.Type == PowerUpType.WhirlwindBlade)
        {
            var whirlwindTarget = livingEnemies
                .Where(e => Math.Abs(e.X - entity.X) <= 1 && Math.Abs(e.Y - entity.Y) <= 1)
                .OrderBy(e => e.Health)
                .ThenBy(e => e.Id)
                .FirstOrDefault();

            if (whirlwindTarget is not null)
            {
                var whirlwindDir = DirectionExtensions.GetDirectionTowards(
                    entityPosition,
                    new Position(whirlwindTarget.X, whirlwindTarget.Y));
                return new AttackDecision(entity.Id, whirlwindDir);
            }
        }
        else if (entity.Buff?.Type == PowerUpType.PiercingLance)
        {
            var lanceDirection = FindBestPiercingLanceDirection(entity, snapshot, livingEnemies);
            if (lanceDirection is Direction bestLanceDir)
            {
                return new AttackDecision(entity.Id, bestLanceDir);
            }
        }

        var occupied = snapshot.Entities
            .Where(e => e.IsAlive)
            .Select(e => (e.X, e.Y))
            .ToHashSet();

        // Adjacent kiting: take safe kills / greed attacks, otherwise kite away safely.
        var adjacentEnemies = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .ToList();

        if (adjacentEnemies.Count > 0)
        {
            return DecideWhenAdjacent(entity, entityPosition, snapshot, livingEnemies, adjacentEnemies, occupied);
        }

        // Pre-fire: predict a Hunter (X-before-Y) step from any dist-2 living enemy.
        var preFireDirection = FindPreFireDirection(entity, entityPosition, snapshot, livingEnemies, occupied);
        if (preFireDirection is Direction fireDir)
        {
            return new AttackDecision(entity.Id, fireDir);
        }

        // Otherwise move toward the nearest living enemy to enter pre-fire dist-2 range.
        var closestEnemy = livingEnemies
            .OrderBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .First();

        var moveDirection = ChooseApproachDirection(entity, closestEnemy, snapshot, occupied);
        return moveDirection is Direction dir
            ? new MoveDecision(entity.Id, dir)
            : new SkipDecision(entity.Id);
    }

    private BotDecision DecideWhenAdjacent(
        EntitySnapshot entity,
        Position entityPosition,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        List<EntitySnapshot> adjacentEnemies,
        HashSet<(int X, int Y)> occupied)
    {
        var safeKill = adjacentEnemies
            .Where(e => e.Health <= entity.AttackPower && e.Buff?.Type != PowerUpType.ReflectShield)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (safeKill is not null)
        {
            var killDir = DirectionExtensions.GetDirectionTowards(
                entityPosition,
                new Position(safeKill.X, safeKill.Y));
            return new AttackDecision(entity.Id, killDir);
        }

        var lowestHpAdjacent = adjacentEnemies
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .First();

        if (_greedRatio > 0.0 && Random.Shared.NextDouble() < _greedRatio)
        {
            var greedDir = DirectionExtensions.GetDirectionTowards(
                entityPosition,
                new Position(lowestHpAdjacent.X, lowestHpAdjacent.Y));
            return new AttackDecision(entity.Id, greedDir);
        }

        var kiteDir = ChooseKiteDirection(entity, snapshot, livingEnemies, adjacentEnemies, occupied);
        if (kiteDir is Direction retreatDir)
        {
            return new MoveDecision(entity.Id, retreatDir);
        }

        // Completely boxed in: swing at the lowest-HP adjacent enemy rather than wasting the tick.
        var fallbackDir = DirectionExtensions.GetDirectionTowards(
            entityPosition,
            new Position(lowestHpAdjacent.X, lowestHpAdjacent.Y));
        return new AttackDecision(entity.Id, fallbackDir);
    }

    private static Direction? FindBestPiercingLanceDirection(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies)
    {
        var enemyPositions = livingEnemies
            .Select(e => (e.X, e.Y))
            .ToHashSet();

        Direction? bestDirection = null;
        int bestCount = 0;

        foreach (var direction in CardinalDirections)
        {
            int count = 0;
            var (x, y) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);

            while (IsInBounds(x, y, snapshot))
            {
                if (enemyPositions.Contains((x, y)))
                {
                    count++;
                }

                (x, y) = DirectionExtensions.GetDestinationCoords(x, y, direction);
            }

            if (count > bestCount)
            {
                bestCount = count;
                bestDirection = direction;
            }
        }

        return bestDirection;
    }

    private static Direction? FindPreFireDirection(
        EntitySnapshot entity,
        Position entityPosition,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        HashSet<(int X, int Y)> occupied)
    {
        var candidates = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 2)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id);

        foreach (var enemy in candidates)
        {
            var enemyPosition = new Position(enemy.X, enemy.Y);
            var predictedStep = DirectionExtensions.GetDirectionTowards(enemyPosition, entityPosition);
            var (predX, predY) = DirectionExtensions.GetDestinationCoords(enemy.X, enemy.Y, predictedStep);

            if (!IsInBounds(predX, predY, snapshot))
            {
                continue;
            }

            if (ManhattanDistance(entity.X, entity.Y, predX, predY) != 1)
            {
                continue;
            }

            if (occupied.Contains((predX, predY)))
            {
                continue;
            }

            return DirectionExtensions.GetDirectionTowards(entityPosition, new Position(predX, predY));
        }

        return null;
    }

    private static Direction? ChooseKiteDirection(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        List<EntitySnapshot> adjacentEnemies,
        HashSet<(int X, int Y)> occupied)
    {
        bool nearWall =
            entity.X <= 2 ||
            entity.X >= snapshot.Width - 3 ||
            entity.Y <= 2 ||
            entity.Y >= snapshot.Height - 3;

        int currentMinWallDist = MinWallDistance(entity.X, entity.Y, snapshot);

        Direction? bestDirection = null;
        int bestScore = int.MinValue;

        foreach (var direction in CardinalDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (!IsInBounds(nx, ny, snapshot) || occupied.Contains((nx, ny)))
            {
                continue;
            }

            int nearestEnemyDist = int.MaxValue;
            foreach (var enemy in livingEnemies)
            {
                int dist = ManhattanDistance(nx, ny, enemy.X, enemy.Y);
                if (dist < nearestEnemyDist)
                {
                    nearestEnemyDist = dist;
                }
            }

            int score = 0;

            // Strongly prefer tiles at distance >= 2 from every living enemy.
            score += nearestEnemyDist >= 2 ? 100 : -100;
            score += Math.Min(nearestEnemyDist, 4) * 10;

            int tileDistX = Math.Min(nx, snapshot.Width - 1 - nx);
            int tileDistY = Math.Min(ny, snapshot.Height - 1 - ny);
            int tileMinWallDist = Math.Min(tileDistX, tileDistY);
            int tileWallSum = tileDistX + tileDistY;
            int wallDelta = tileMinWallDist - currentMinWallDist;

            score += nearWall ? wallDelta * 25 : wallDelta * 5;
            if (nearWall)
            {
                score += Math.Min(tileWallSum, 8) * 3;
            }

            if (tileMinWallDist == 0)
            {
                score -= 30;
            }

            // Near a wall/corner, favor L-turning perpendicularly to the adjacent threat axis.
            if (nearWall)
            {
                int moveDx = nx - entity.X;
                int moveDy = ny - entity.Y;
                bool perpendicularToAll = adjacentEnemies.All(e =>
                    moveDx * (e.X - entity.X) + moveDy * (e.Y - entity.Y) == 0);

                if (perpendicularToAll)
                {
                    score += 20;
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestDirection = direction;
            }
        }

        return bestDirection;
    }

    private static Direction? ChooseApproachDirection(
        EntitySnapshot entity,
        EntitySnapshot target,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupied)
    {
        int dx = target.X - entity.X;
        int dy = target.Y - entity.Y;

        var preferred = new List<Direction>(4);

        if (dx != 0)
        {
            preferred.Add(dx > 0 ? Direction.Right : Direction.Left);
        }

        if (dy != 0)
        {
            preferred.Add(dy > 0 ? Direction.Down : Direction.Up);
        }

        foreach (var direction in preferred)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (IsInBounds(nx, ny, snapshot) && !occupied.Contains((nx, ny)))
            {
                return direction;
            }
        }

        // If direct axis steps are blocked, try any empty in-bounds tile minimizing distance to target.
        Direction? fallback = null;
        int bestDist = int.MaxValue;

        foreach (var direction in CardinalDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (!IsInBounds(nx, ny, snapshot) || occupied.Contains((nx, ny)))
            {
                continue;
            }

            int dist = ManhattanDistance(nx, ny, target.X, target.Y);
            if (dist < bestDist)
            {
                bestDist = dist;
                fallback = direction;
            }
        }

        return fallback;
    }

    private static bool IsInBounds(int x, int y, GridSnapshot snapshot) =>
        x >= 0 && x < snapshot.Width && y >= 0 && y < snapshot.Height;

    private static int MinWallDistance(int x, int y, GridSnapshot snapshot) =>
        Math.Min(Math.Min(x, snapshot.Width - 1 - x), Math.Min(y, snapshot.Height - 1 - y));

    private static int ManhattanDistance(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) + Math.Abs(y1 - y2);
}
