using Arena.Bot.Core;
using Arena.Contracts;

public sealed class RailSniperStrategy : IEntityStrategy
{
    private const int RepairKitHealthThreshold = 50;
    private const int NearbyAllyRange = 8;

    private static readonly Direction[] AllDirections =
    [
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    ];

    private readonly bool _preferAllyShield;

    public RailSniperStrategy(bool preferAllyShield = true)
    {
        _preferAllyShield = preferAllyShield;
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        if (!entity.IsAlive)
        {
            return new SkipDecision(entity.Id);
        }

        var snapshot = context.Snapshot;
        var livingEnemies = context.EnemyEntities.Where(e => e.IsAlive).ToList();
        var livingAllies = context.OwnedEntities.Where(e => e.IsAlive && e.Id != entity.Id).ToList();

        if (entity.Buff?.Type == PowerUpType.PiercingLance)
        {
            return DecideWithLance(entity, snapshot, livingEnemies, livingAllies);
        }

        return DecideWithoutLance(entity, snapshot, livingEnemies, livingAllies);
    }

    private BotDecision DecideWithLance(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        List<EntitySnapshot> livingAllies)
    {
        var bestShot = FindBestLanceShot(entity, snapshot, livingEnemies);
        if (bestShot is not null)
        {
            return new AttackDecision(entity.Id, bestShot.Value);
        }

        if (livingEnemies.Count == 0)
        {
            return new SkipDecision(entity.Id);
        }

        var nearestEnemy = FindNearestEnemy(entity, livingEnemies)!;

        // If preferring ally cover, try positioning directly behind the healthiest nearby living ally
        // relative to the nearest enemy (only when reasonably close so we don't waste lance duration).
        var dx = Math.Abs(entity.X - nearestEnemy.X);
        var dy = Math.Abs(entity.Y - nearestEnemy.Y);

        var primaryAlign = dx <= dy
            ? new Position(nearestEnemy.X, entity.Y)
            : new Position(entity.X, nearestEnemy.Y);
        var secondaryAlign = dx <= dy
            ? new Position(entity.X, nearestEnemy.Y)
            : new Position(nearestEnemy.X, entity.Y);

        if (_preferAllyShield && livingAllies.Count > 0)
        {
            var shieldTile = FindBestAllyShieldTile(entity, snapshot, nearestEnemy, livingAllies, requireNearby: true);
            if (shieldTile is not null)
            {
                var shieldDist = ManhattanDistance(entity.X, entity.Y, shieldTile.Value.X, shieldTile.Value.Y);
                var alignDist = ManhattanDistance(entity.X, entity.Y, primaryAlign.X, primaryAlign.Y);
                var isAlignedWithEnemy = shieldTile.Value.X == nearestEnemy.X || shieldTile.Value.Y == nearestEnemy.Y;

                if (shieldDist > 0 && (isAlignedWithEnemy || shieldDist <= alignDist + 2))
                {
                    var moveToShield = MoveToward(entity, snapshot, shieldTile.Value, avoidOverwritePowerUps: true);
                    if (moveToShield is MoveDecision)
                    {
                        return moveToShield;
                    }
                }
            }
        }

        // Move toward the nearest cardinal-alignment tile for the nearest living enemy (closer axis first).
        var alignMove = MoveToward(entity, snapshot, primaryAlign, avoidOverwritePowerUps: true);
        if (alignMove is MoveDecision)
        {
            return alignMove;
        }

        return MoveToward(entity, snapshot, secondaryAlign, avoidOverwritePowerUps: true);
    }

    private BotDecision DecideWithoutLance(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies,
        List<EntitySnapshot> livingAllies)
    {
        var readyPowerUps = snapshot.PowerUps
            .Where(p => p.ArmingTicksRemaining == 0)
            .ToList();

        var nearestLance = readyPowerUps
            .Where(p => p.Type == PowerUpType.PiercingLance)
            .OrderBy(p => ManhattanDistance(entity.X, entity.Y, p.X, p.Y))
            .ThenBy(p => p.TicksRemaining)
            .FirstOrDefault();

        var nearestRepair = entity.Health <= RepairKitHealthThreshold
            ? readyPowerUps
                .Where(p => p.Type == PowerUpType.RepairKit)
                .OrderBy(p => ManhattanDistance(entity.X, entity.Y, p.X, p.Y))
                .ThenBy(p => p.TicksRemaining)
                .FirstOrDefault()
            : null;

        // Priority B: Grab a ready RepairKit if low HP and strictly closer than any ready PiercingLance.
        if (nearestRepair is not null)
        {
            var repairDist = ManhattanDistance(entity.X, entity.Y, nearestRepair.X, nearestRepair.Y);
            var lanceDist = nearestLance is not null
                ? ManhattanDistance(entity.X, entity.Y, nearestLance.X, nearestLance.Y)
                : int.MaxValue;

            if (repairDist < lanceDist)
            {
                return MoveToward(
                    entity,
                    snapshot,
                    new Position(nearestRepair.X, nearestRepair.Y),
                    avoidOverwritePowerUps: true);
            }
        }

        // Priority A: Move straight toward the nearest ready PiercingLance, avoiding overwriting buffs.
        if (nearestLance is not null)
        {
            return MoveToward(
                entity,
                snapshot,
                new Position(nearestLance.X, nearestLance.Y),
                avoidOverwritePowerUps: true);
        }

        // Priority C: No PiercingLance on the map.
        // Attack defensively if adjacent to a living enemy that doesn't reflect (or if our hit is lethal).
        var defensiveTarget = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .Where(e => e.Buff?.Type != PowerUpType.ReflectShield || e.Health <= entity.AttackPower)
            .OrderBy(e => e.Health)
            .FirstOrDefault();

        if (defensiveTarget is not null)
        {
            var attackDir = DirectionExtensions.GetDirectionTowards(
                new Position(entity.X, entity.Y),
                new Position(defensiveTarget.X, defensiveTarget.Y));
            return new AttackDecision(entity.Id, attackDir);
        }

        if (_preferAllyShield && livingAllies.Count > 0 && livingEnemies.Count > 0)
        {
            var nearestEnemy = FindNearestEnemy(entity, livingEnemies)!;
            var shieldTile = FindBestAllyShieldTile(entity, snapshot, nearestEnemy, livingAllies);
            if (shieldTile is not null)
            {
                if (entity.X == shieldTile.Value.X && entity.Y == shieldTile.Value.Y)
                {
                    return new SkipDecision(entity.Id);
                }

                var shieldMove = MoveToward(entity, snapshot, shieldTile.Value, avoidOverwritePowerUps: true);
                if (shieldMove is MoveDecision)
                {
                    return shieldMove;
                }
            }
        }

        return PatrolCentralZone(entity, snapshot);
    }

    private static Direction? FindBestLanceShot(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEnemies)
    {
        Direction? bestDirection = null;
        var bestCount = 0;
        var bestMinHp = int.MaxValue;
        var bestClosestDist = int.MaxValue;

        foreach (var direction in AllDirections)
        {
            var count = 0;
            var minHp = int.MaxValue;
            var closestDist = int.MaxValue;

            var (cx, cy) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            var dist = 1;

            while (IsInBounds(snapshot, cx, cy))
            {
                // PiercingLance passes through empty tiles, allies, and enemies all the way to the edge.
                foreach (var enemy in livingEnemies)
                {
                    if (enemy.X == cx && enemy.Y == cy)
                    {
                        count++;
                        if (enemy.Health < minHp)
                        {
                            minHp = enemy.Health;
                        }

                        if (dist < closestDist)
                        {
                            closestDist = dist;
                        }
                    }
                }

                (cx, cy) = DirectionExtensions.GetDestinationCoords(cx, cy, direction);
                dist++;
            }

            if (count == 0)
            {
                continue;
            }

            var isBetter = count > bestCount
                || (count == bestCount && minHp < bestMinHp)
                || (count == bestCount && minHp == bestMinHp && closestDist < bestClosestDist);

            if (isBetter)
            {
                bestDirection = direction;
                bestCount = count;
                bestMinHp = minHp;
                bestClosestDist = closestDist;
            }
        }

        return bestDirection;
    }

    private static Position? FindBestAllyShieldTile(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        EntitySnapshot nearestEnemy,
        List<EntitySnapshot> livingAllies,
        bool requireNearby = false)
    {
        var candidateAllies = livingAllies
            .Where(a => !requireNearby || (ManhattanDistance(entity.X, entity.Y, a.X, a.Y) <= NearbyAllyRange && a.Health > 30))
            .OrderBy(a => ManhattanDistance(entity.X, entity.Y, a.X, a.Y) <= NearbyAllyRange ? 0 : 1)
            .ThenByDescending(a => a.Health)
            .ThenBy(a => ManhattanDistance(entity.X, entity.Y, a.X, a.Y));

        foreach (var ally in candidateAllies)
        {
            var dx = ally.X - nearestEnemy.X;
            var dy = ally.Y - nearestEnemy.Y;
            if (dx == 0 && dy == 0)
            {
                continue;
            }

            var shieldX = Math.Abs(dx) >= Math.Abs(dy) ? ally.X + Math.Sign(dx) : ally.X;
            var shieldY = Math.Abs(dx) >= Math.Abs(dy) ? ally.Y : ally.Y + Math.Sign(dy);

            if (!IsInBounds(snapshot, shieldX, shieldY) || HasOverwritePowerUp(snapshot, shieldX, shieldY))
            {
                continue;
            }

            var isSelfTile = shieldX == entity.X && shieldY == entity.Y;
            if (isSelfTile || !IsOccupiedByLivingEntity(snapshot, shieldX, shieldY))
            {
                return new Position(shieldX, shieldY);
            }
        }

        return null;
    }

    private static BotDecision PatrolCentralZone(EntitySnapshot entity, GridSnapshot snapshot)
    {
        var minX = Math.Clamp(GameRules.CentralZoneMin, 0, snapshot.Width - 1);
        var maxX = Math.Clamp(GameRules.CentralZoneMax, 0, snapshot.Width - 1);
        var minY = Math.Clamp(GameRules.CentralZoneMin, 0, snapshot.Height - 1);
        var maxY = Math.Clamp(GameRules.CentralZoneMax, 0, snapshot.Height - 1);

        var centerX = (minX + maxX) / 2;
        var centerY = (minY + maxY) / 2;

        if (entity.X < minX || entity.X > maxX || entity.Y < minY || entity.Y > maxY)
        {
            var targetX = Math.Clamp(entity.X, minX, maxX);
            var targetY = Math.Clamp(entity.Y, minY, maxY);
            return MoveToward(entity, snapshot, new Position(targetX, targetY), avoidOverwritePowerUps: true);
        }

        if (entity.X == centerX && entity.Y == centerY)
        {
            return new SkipDecision(entity.Id);
        }

        var moveToCenter = MoveToward(entity, snapshot, new Position(centerX, centerY), avoidOverwritePowerUps: true);
        return moveToCenter;
    }

    private static BotDecision MoveToward(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        Position target,
        bool avoidOverwritePowerUps)
    {
        if (entity.X == target.X && entity.Y == target.Y)
        {
            return new SkipDecision(entity.Id);
        }

        var currentDist = ManhattanDistance(entity.X, entity.Y, target.X, target.Y);
        var absDx = Math.Abs(target.X - entity.X);
        var absDy = Math.Abs(target.Y - entity.Y);

        var orderedDirections = AllDirections
            .Select(dir =>
            {
                var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
                var nextDist = ManhattanDistance(nx, ny, target.X, target.Y);
                var distDelta = nextDist - currentDist;
                var isPrimaryAxis = dir is Direction.Left or Direction.Right
                    ? absDx >= absDy
                    : absDy > absDx;

                return (Direction: dir, X: nx, Y: ny, DistDelta: distDelta, IsPrimaryAxis: isPrimaryAxis);
            })
            .Where(c => c.DistDelta <= 0)
            .OrderBy(c => c.DistDelta)
            .ThenByDescending(c => c.IsPrimaryAxis);

        foreach (var candidate in orderedDirections)
        {
            if (IsWalkable(snapshot, candidate.X, candidate.Y, avoidOverwritePowerUps))
            {
                return new MoveDecision(entity.Id, candidate.Direction);
            }
        }

        return new SkipDecision(entity.Id);
    }

    private static EntitySnapshot? FindNearestEnemy(EntitySnapshot entity, List<EntitySnapshot> livingEnemies) =>
        livingEnemies
            .OrderBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
            .ThenBy(e => e.Health)
            .FirstOrDefault();

    private static bool IsWalkable(GridSnapshot snapshot, int x, int y, bool avoidOverwritePowerUps) =>
        IsInBounds(snapshot, x, y)
        && !IsOccupiedByLivingEntity(snapshot, x, y)
        && (!avoidOverwritePowerUps || !HasOverwritePowerUp(snapshot, x, y));

    private static bool IsInBounds(GridSnapshot snapshot, int x, int y) =>
        x >= 0 && x < snapshot.Width && y >= 0 && y < snapshot.Height;

    private static bool IsOccupiedByLivingEntity(GridSnapshot snapshot, int x, int y) =>
        snapshot.Entities.Any(e => e.IsAlive && e.X == x && e.Y == y);

    private static bool HasOverwritePowerUp(GridSnapshot snapshot, int x, int y) =>
        snapshot.PowerUps.Any(p =>
            p.X == x
            && p.Y == y
            && p.Type is PowerUpType.WhirlwindBlade or PowerUpType.ReflectShield);

    private static int ManhattanDistance(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) + Math.Abs(y1 - y2);
}
