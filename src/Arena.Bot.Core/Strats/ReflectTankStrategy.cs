using Arena.Bot.Core;
using Arena.Contracts;

public sealed class ReflectTankStrategy : IEntityStrategy
{
    private const int LowHealthThreshold = 60;
    private const int EmergencyRepairKitDistance = 2;
    private const int ClusterRadius = 2;
    private const int DisengageRange = 4;
    private const int KiteRange = 5;

    private static readonly Direction[] AllDirections =
    [
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    ];

    private readonly int _bailTickThreshold;

    public ReflectTankStrategy(int bailTickThreshold = 8)
    {
        _bailTickThreshold = bailTickThreshold;
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var snapshot = context.Snapshot;
        if (!entity.IsAlive || snapshot.Width <= 0 || snapshot.Height <= 0)
        {
            return new SkipDecision(entity.Id);
        }

        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        var hasReflectShield = entity.Buff is { Type: PowerUpType.ReflectShield };
        var reflectTicks = hasReflectShield ? entity.Buff!.Value.TicksRemaining : 0;

        // Mode 1 — Armored Dive
        if (hasReflectShield && reflectTicks >= _bailTickThreshold)
        {
            return DecideArmoredDive(entity, snapshot, livingEnemies);
        }

        // Mode 2 — Disengage / Hunt Shield
        return DecideDisengageOrHuntShield(entity, snapshot, livingEnemies, preserveExpiringShield: hasReflectShield);
    }

    private static BotDecision DecideArmoredDive(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies)
    {
        if (entity.Health <= LowHealthThreshold)
        {
            var closeRepairKit = snapshot.PowerUps
                .Where(p => p.Type == PowerUpType.RepairKit &&
                            p.ArmingTicksRemaining == 0 &&
                            ManhattanDistance(entity.X, entity.Y, p.X, p.Y) is > 0 and <= EmergencyRepairKitDistance)
                .OrderBy(p => ManhattanDistance(entity.X, entity.Y, p.X, p.Y))
                .ThenByDescending(p => p.TicksRemaining)
                .ThenBy(p => p.Id)
                .FirstOrDefault();

            if (closeRepairKit is not null &&
                TryMoveTowards(entity, snapshot, closeRepairKit.X, closeRepairKit.Y, avoidOverwritingBuff: true) is { } kitDirection)
            {
                return new MoveDecision(entity.Id, kitDirection);
            }
        }

        if (livingEnemies.Count == 0)
        {
            return new SkipDecision(entity.Id);
        }

        var adjacentEnemy = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (adjacentEnemy is not null)
        {
            var attackDirection = DirectionExtensions.GetDirectionTowards(
                new Position(entity.X, entity.Y),
                new Position(adjacentEnemy.X, adjacentEnemy.Y));
            return new AttackDecision(entity.Id, attackDirection);
        }

        var clusterTarget = livingEnemies
            .OrderByDescending(candidate => livingEnemies.Count(other =>
                ManhattanDistance(candidate.X, candidate.Y, other.X, other.Y) <= ClusterRadius))
            .ThenBy(candidate => ManhattanDistance(entity.X, entity.Y, candidate.X, candidate.Y))
            .ThenBy(candidate => candidate.Health)
            .ThenBy(candidate => candidate.Id)
            .First();

        if (TryMoveTowards(entity, snapshot, clusterTarget.X, clusterTarget.Y, avoidOverwritingBuff: true) is { } diveDirection)
        {
            return new MoveDecision(entity.Id, diveDirection);
        }

        return new SkipDecision(entity.Id);
    }

    private static BotDecision DecideDisengageOrHuntShield(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        bool preserveExpiringShield)
    {
        // Priority A: Disengage from nearby enemies when ReflectShield is about to expire.
        if (preserveExpiringShield &&
            livingEnemies.Any(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) <= DisengageRange))
        {
            if (TryDisengage(entity, snapshot, livingEnemies, preserveExpiringShield) is { } disengageDirection)
            {
                return new MoveDecision(entity.Id, disengageDirection);
            }

            return TryAttackFallback(entity, livingEnemies);
        }

        // Priority B: Seek nearest ready RepairKit when low on health.
        if (entity.Health <= LowHealthThreshold)
        {
            var nearestRepairKit = FindNearestReadyPowerUp(entity, snapshot, PowerUpType.RepairKit);
            if (nearestRepairKit is not null &&
                TryMoveTowards(entity, snapshot, nearestRepairKit.X, nearestRepairKit.Y, preserveExpiringShield) is { } kitDirection)
            {
                return new MoveDecision(entity.Id, kitDirection);
            }
        }

        // Priority C: Seek nearest ready ReflectShield.
        var nearestShield = FindNearestReadyPowerUp(entity, snapshot, PowerUpType.ReflectShield);
        if (nearestShield is not null &&
            TryMoveTowards(entity, snapshot, nearestShield.X, nearestShield.Y, preserveExpiringShield) is { } shieldDirection)
        {
            return new MoveDecision(entity.Id, shieldDirection);
        }

        // Priority D: Opportunistic kill, defensive kiting, or patrol toward central zone.
        var adjacentEnemies = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .ToList();

        var killableAdjacent = adjacentEnemies
            .Where(e => e.Health <= entity.AttackPower && e.Buff?.Type != PowerUpType.ReflectShield)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (killableAdjacent is not null)
        {
            var attackDirection = DirectionExtensions.GetDirectionTowards(
                new Position(entity.X, entity.Y),
                new Position(killableAdjacent.X, killableAdjacent.Y));
            return new AttackDecision(entity.Id, attackDirection);
        }

        if ((entity.Health <= LowHealthThreshold &&
             livingEnemies.Any(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) <= KiteRange)) ||
            adjacentEnemies.Count > 0)
        {
            if (TryDisengage(entity, snapshot, livingEnemies, preserveExpiringShield) is { } kiteDirection)
            {
                return new MoveDecision(entity.Id, kiteDirection);
            }

            if (adjacentEnemies.Count > 0)
            {
                return TryAttackFallback(entity, adjacentEnemies);
            }
        }

        if (TryPatrolCentralZone(entity, snapshot, livingEnemies, preserveExpiringShield) is { } patrolDirection)
        {
            return new MoveDecision(entity.Id, patrolDirection);
        }

        return new SkipDecision(entity.Id);
    }

    private static PowerUpSnapshot? FindNearestReadyPowerUp(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        PowerUpType type)
    {
        return snapshot.PowerUps
            .Where(p => p.Type == type &&
                        p.ArmingTicksRemaining == 0 &&
                        (p.X != entity.X || p.Y != entity.Y))
            .OrderBy(p => ManhattanDistance(entity.X, entity.Y, p.X, p.Y))
            .ThenByDescending(p => p.TicksRemaining)
            .ThenBy(p => p.Id)
            .FirstOrDefault();
    }

    private static BotDecision TryAttackFallback(
        EntitySnapshot entity,
        List<EntitySnapshot> livingEnemies)
    {
        var adjacentTarget = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .OrderBy(e => e.Buff?.Type == PowerUpType.ReflectShield ? 1 : 0)
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (adjacentTarget is null)
        {
            return new SkipDecision(entity.Id);
        }

        var attackDirection = DirectionExtensions.GetDirectionTowards(
            new Position(entity.X, entity.Y),
            new Position(adjacentTarget.X, adjacentTarget.Y));
        return new AttackDecision(entity.Id, attackDirection);
    }

    private static Direction? TryMoveTowards(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        int targetX,
        int targetY,
        bool avoidOverwritingBuff)
    {
        if (entity.X == targetX && entity.Y == targetY)
        {
            return null;
        }

        var currentDist = ManhattanDistance(entity.X, entity.Y, targetX, targetY);
        Direction? bestDirection = null;
        var bestDist = int.MaxValue;
        var bestDistSq = int.MaxValue;

        foreach (var direction in AllDirections)
        {
            var (nextX, nextY) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (!IsWalkable(nextX, nextY, snapshot, avoidOverwritingBuff))
            {
                continue;
            }

            var nextDist = ManhattanDistance(nextX, nextY, targetX, targetY);
            var dx = nextX - targetX;
            var dy = nextY - targetY;
            var nextDistSq = (dx * dx) + (dy * dy);

            if (nextDist < bestDist || (nextDist == bestDist && nextDistSq < bestDistSq))
            {
                bestDist = nextDist;
                bestDistSq = nextDistSq;
                bestDirection = direction;
            }
        }

        // Only move if we don't step unnecessarily far back; allow a +1 detour to navigate around obstacles or forbidden buffs.
        if (bestDirection is not null && bestDist <= currentDist + 1)
        {
            return bestDirection;
        }

        return null;
    }

    private static Direction? TryDisengage(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        bool avoidOverwritingBuff)
    {
        if (livingEnemies.Count == 0)
        {
            return null;
        }

        var currentScore = ScoreDisengagePosition(entity.X, entity.Y, snapshot, livingEnemies);
        Direction? bestDirection = null;
        var bestScore = currentScore;

        foreach (var direction in AllDirections)
        {
            var (nextX, nextY) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (!IsWalkable(nextX, nextY, snapshot, avoidOverwritingBuff))
            {
                continue;
            }

            var candidateScore = ScoreDisengagePosition(nextX, nextY, snapshot, livingEnemies);
            if (CompareScores(candidateScore, bestScore) > 0)
            {
                bestScore = candidateScore;
                bestDirection = direction;
            }
        }

        return bestDirection;
    }

    private static Direction? TryPatrolCentralZone(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        bool avoidOverwritingBuff)
    {
        var minX = Math.Clamp(GameRules.CentralZoneMin, 0, snapshot.Width - 1);
        var maxX = Math.Clamp(GameRules.CentralZoneMax, minX, snapshot.Width - 1);
        var minY = Math.Clamp(GameRules.CentralZoneMin, 0, snapshot.Height - 1);
        var maxY = Math.Clamp(GameRules.CentralZoneMax, minY, snapshot.Height - 1);

        var centerX = (minX + maxX) / 2;
        var centerY = (minY + maxY) / 2;

        var currentZoneDist = DistanceToRect(entity.X, entity.Y, minX, maxX, minY, maxY);
        var currentCenterDistSq = SquaredDistance(entity.X, entity.Y, centerX, centerY);

        Direction? bestDirection = null;
        var bestZoneDist = int.MaxValue;
        var bestCenterDistSq = int.MaxValue;
        var bestMinEnemyDist = -1;

        foreach (var direction in AllDirections)
        {
            var (nextX, nextY) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (!IsWalkable(nextX, nextY, snapshot, avoidOverwritingBuff))
            {
                continue;
            }

            var minEnemyDist = livingEnemies.Count == 0
                ? int.MaxValue
                : livingEnemies.Min(e => ManhattanDistance(nextX, nextY, e.X, e.Y));

            // Stay out of adjacent range of enemies while patrolling.
            if (minEnemyDist <= 1)
            {
                continue;
            }

            var zoneDist = DistanceToRect(nextX, nextY, minX, maxX, minY, maxY);
            var centerDistSq = SquaredDistance(nextX, nextY, centerX, centerY);

            // If already inside the central zone, only move if it doesn't leave the zone and gets closer to center.
            if (currentZoneDist == 0 && (zoneDist > 0 || centerDistSq >= currentCenterDistSq))
            {
                continue;
            }

            if (zoneDist < bestZoneDist ||
                (zoneDist == bestZoneDist && centerDistSq < bestCenterDistSq) ||
                (zoneDist == bestZoneDist && centerDistSq == bestCenterDistSq && minEnemyDist > bestMinEnemyDist))
            {
                bestZoneDist = zoneDist;
                bestCenterDistSq = centerDistSq;
                bestMinEnemyDist = minEnemyDist;
                bestDirection = direction;
            }
        }

        return bestDirection;
    }

    private static (int MinEnemyDist, int WallClearance, int ClampedSumDist) ScoreDisengagePosition(
        int x,
        int y,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies)
    {
        var minEnemyDist = int.MaxValue;
        var clampedSumDist = 0;

        foreach (var enemy in livingEnemies)
        {
            var dist = ManhattanDistance(x, y, enemy.X, enemy.Y);
            if (dist < minEnemyDist)
            {
                minEnemyDist = dist;
            }

            clampedSumDist += Math.Min(dist, 6);
        }

        var wallClearance = Math.Min(
            Math.Min(x, snapshot.Width - 1 - x),
            Math.Min(y, snapshot.Height - 1 - y));

        return (minEnemyDist, wallClearance, clampedSumDist);
    }

    private static int CompareScores(
        (int MinEnemyDist, int WallClearance, int ClampedSumDist) left,
        (int MinEnemyDist, int WallClearance, int ClampedSumDist) right)
    {
        var cmp = left.MinEnemyDist.CompareTo(right.MinEnemyDist);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = left.WallClearance.CompareTo(right.WallClearance);
        if (cmp != 0)
        {
            return cmp;
        }

        return left.ClampedSumDist.CompareTo(right.ClampedSumDist);
    }

    private static bool IsWalkable(int x, int y, GridSnapshot snapshot, bool avoidOverwritingBuff)
    {
        if (x < 0 || x >= snapshot.Width || y < 0 || y >= snapshot.Height)
        {
            return false;
        }

        if (snapshot.Entities.Any(e => e.IsAlive && e.X == x && e.Y == y))
        {
            return false;
        }

        if (avoidOverwritingBuff && snapshot.PowerUps.Any(p =>
                p.X == x &&
                p.Y == y &&
                p.Type is PowerUpType.WhirlwindBlade or PowerUpType.PiercingLance))
        {
            return false;
        }

        return true;
    }

    private static int DistanceToRect(int x, int y, int minX, int maxX, int minY, int maxY)
    {
        var dx = x < minX ? minX - x : x > maxX ? x - maxX : 0;
        var dy = y < minY ? minY - y : y > maxY ? y - maxY : 0;
        return dx + dy;
    }

    private static int SquaredDistance(int x1, int y1, int x2, int y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return (dx * dx) + (dy * dy);
    }

    private static int ManhattanDistance(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) + Math.Abs(y1 - y2);
}
