using Arena.Bot.Core;
using Arena.Contracts;

public sealed class EvenStepEvaderStrategy : IEntityStrategy
{
    private static readonly Direction[] AllDirections =
    {
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    };

    private readonly int _diveThresholdHp;

    public EvenStepEvaderStrategy(int diveThresholdHp = 20)
    {
        _diveThresholdHp = diveThresholdHp;
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        if (livingEnemies.Count == 0)
        {
            return new SkipDecision(entity.Id);
        }

        var snapshot = context.Snapshot;
        var entityPosition = new Position(entity.X, entity.Y);

        var nearestEnemy = livingEnemies
            .OrderBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
            .ThenBy(e => e.Buff?.Type == PowerUpType.ReflectShield ? 1 : 0)
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .First();

        var dist = ManhattanDistance(entity.X, entity.Y, nearestEnemy.X, nearestEnemy.Y);

        // Dive knob: finish off an adjacent low-HP enemy without ReflectShield.
        if (dist == 1 &&
            nearestEnemy.Health <= _diveThresholdHp &&
            nearestEnemy.Buff?.Type != PowerUpType.ReflectShield)
        {
            var attackDirection = DirectionExtensions.GetDirectionTowards(
                entityPosition,
                new Position(nearestEnemy.X, nearestEnemy.Y));
            return new AttackDecision(entity.Id, attackDirection);
        }

        var occupied = new HashSet<(int X, int Y)>();
        foreach (var other in snapshot.Entities)
        {
            if (other.IsAlive)
            {
                occupied.Add((other.X, other.Y));
            }
        }

        // If any living enemy is adjacent and we are not diving, step off cleanly.
        if (dist == 1)
        {
            var escapeMove = FindBestEscapeMove(entity, snapshot, livingEnemies, occupied);
            if (escapeMove is not null)
            {
                return new MoveDecision(entity.Id, escapeMove.Value);
            }

            // Completely boxed in: strike the lowest-HP adjacent non-reflect enemy if available.
            var fallbackTarget = livingEnemies
                .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1 &&
                            e.Buff?.Type != PowerUpType.ReflectShield)
                .OrderBy(e => e.Health)
                .ThenBy(e => e.Id)
                .FirstOrDefault();

            if (fallbackTarget is not null)
            {
                var attackDirection = DirectionExtensions.GetDirectionTowards(
                    entityPosition,
                    new Position(fallbackTarget.X, fallbackTarget.Y));
                return new AttackDecision(entity.Id, attackDirection);
            }

            return new SkipDecision(entity.Id);
        }

        // Phase 6.1 power-up hook: safely snipe down a cardinal ray with Piercing Lance.
        if (entity.Buff?.Type == PowerUpType.PiercingLance)
        {
            var lanceDirection = FindBestPiercingLanceDirection(entity, snapshot, livingEnemies);
            if (lanceDirection is not null)
            {
                return new AttackDecision(entity.Id, lanceDirection.Value);
            }
        }

        // Odd parity at safe range (e.g. enemy paused/cancelled): skip to re-sync to even parity.
        if (dist >= 3 && dist % 2 == 1)
        {
            return new SkipDecision(entity.Id);
        }

        // Even parity (dist >= 2): kite to a safe empty tile to stay out of reach and away from corners.
        var kiteMove = FindBestKiteMove(entity, dist, snapshot, livingEnemies, occupied);
        if (kiteMove is not null)
        {
            return new MoveDecision(entity.Id, kiteMove.Value);
        }

        return new SkipDecision(entity.Id);
    }

    private static Direction? FindBestEscapeMove(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies,
        HashSet<(int X, int Y)> occupied)
    {
        Direction? bestDirection = null;
        (int MinDist, int EvenParity, int EdgeClearance, int CornerClearance, int Mobility) bestScore = default;

        foreach (var direction in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (!IsEmptyInBounds(nx, ny, snapshot, occupied))
            {
                continue;
            }

            var minDist = GetMinEnemyDistance(nx, ny, livingEnemies);
            var evenParity = minDist % 2 == 0 ? 1 : 0;
            var edgeClearance = GetEdgeClearance(nx, ny, snapshot);
            var cornerClearance = GetCornerClearance(nx, ny, snapshot);
            var mobility = CountEscapeMobility(nx, ny, entity.X, entity.Y, snapshot, occupied);

            var score = (minDist, evenParity, edgeClearance, cornerClearance, mobility);
            if (bestDirection is null || score.CompareTo(bestScore) > 0)
            {
                bestDirection = direction;
                bestScore = score;
            }
        }

        return bestDirection;
    }

    private static Direction? FindBestKiteMove(
        EntitySnapshot entity,
        int currentNearestDist,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies,
        HashSet<(int X, int Y)> occupied)
    {
        Direction? bestDirection = null;
        (int NotOnBorder, int Mobility, int CornerClearance, int NotReversing, int CappedMinDist, int EdgeClearance, int MinDist) bestScore = default;

        foreach (var direction in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (!IsEmptyInBounds(nx, ny, snapshot, occupied))
            {
                continue;
            }

            var minDist = GetMinEnemyDistance(nx, ny, livingEnemies);
            if (minDist < 2)
            {
                continue;
            }

            var edgeClearance = GetEdgeClearance(nx, ny, snapshot);
            var notOnBorder = edgeClearance > 0 ? 1 : 0;
            var mobility = CountEscapeMobility(nx, ny, entity.X, entity.Y, snapshot, occupied);
            var cornerClearance = GetCornerClearance(nx, ny, snapshot);
            var notReversing = minDist >= currentNearestDist ? 1 : 0;
            var cappedMinDist = Math.Min(minDist, 6);

            var score = (notOnBorder, mobility, cornerClearance, notReversing, cappedMinDist, edgeClearance, minDist);
            if (bestDirection is null || score.CompareTo(bestScore) > 0)
            {
                bestDirection = direction;
                bestScore = score;
            }
        }

        return bestDirection;
    }

    private static Direction? FindBestPiercingLanceDirection(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies)
    {
        var enemyMap = new Dictionary<(int X, int Y), EntitySnapshot>(livingEnemies.Count);
        foreach (var enemy in livingEnemies)
        {
            enemyMap[(enemy.X, enemy.Y)] = enemy;
        }

        Direction? bestDirection = null;
        var bestHitCount = 0;

        foreach (var direction in AllDirections)
        {
            var (cx, cy) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            var hits = 0;
            var hitsReflect = false;

            while (IsInBounds(cx, cy, snapshot))
            {
                if (enemyMap.TryGetValue((cx, cy), out var enemy))
                {
                    if (enemy.Buff?.Type == PowerUpType.ReflectShield)
                    {
                        hitsReflect = true;
                        break;
                    }

                    hits++;
                }

                (cx, cy) = DirectionExtensions.GetDestinationCoords(cx, cy, direction);
            }

            if (!hitsReflect && hits > bestHitCount)
            {
                bestHitCount = hits;
                bestDirection = direction;
            }
        }

        return bestDirection;
    }

    private static int GetMinEnemyDistance(int x, int y, IReadOnlyList<EntitySnapshot> livingEnemies)
    {
        var minDist = int.MaxValue;
        foreach (var enemy in livingEnemies)
        {
            var dist = ManhattanDistance(x, y, enemy.X, enemy.Y);
            if (dist < minDist)
            {
                minDist = dist;
            }
        }

        return minDist;
    }

    private static int CountEscapeMobility(
        int x,
        int y,
        int vacatingX,
        int vacatingY,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupied)
    {
        var count = 0;
        foreach (var direction in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(x, y, direction);
            if (!IsInBounds(nx, ny, snapshot))
            {
                continue;
            }

            if ((nx == vacatingX && ny == vacatingY) || !occupied.Contains((nx, ny)))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsEmptyInBounds(int x, int y, GridSnapshot snapshot, HashSet<(int X, int Y)> occupied)
        => IsInBounds(x, y, snapshot) && !occupied.Contains((x, y));

    private static bool IsInBounds(int x, int y, GridSnapshot snapshot)
        => x >= 0 && x < snapshot.Width && y >= 0 && y < snapshot.Height;

    private static int GetEdgeClearance(int x, int y, GridSnapshot snapshot)
        => Math.Min(Math.Min(x, snapshot.Width - 1 - x), Math.Min(y, snapshot.Height - 1 - y));

    private static int GetCornerClearance(int x, int y, GridSnapshot snapshot)
        => Math.Min(x, snapshot.Width - 1 - x) + Math.Min(y, snapshot.Height - 1 - y);

    private static int ManhattanDistance(int x1, int y1, int x2, int y2)
        => Math.Abs(x1 - x2) + Math.Abs(y1 - y2);
}
