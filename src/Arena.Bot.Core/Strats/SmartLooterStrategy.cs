using Arena.Bot.Core;
using Arena.Contracts;

public sealed class SmartLooterStrategy : IEntityStrategy
{
    private const int BuffRefreshThresholdTicks = 20;
    private const double UrgentPickupScoreThreshold = 30.0;
    private const int CentralZoneCenter = (GameRules.CentralZoneMin + GameRules.CentralZoneMax) / 2;

    private static readonly Direction[] AllDirections =
    [
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    ];

    private readonly double _aggressionNoise;

    public SmartLooterStrategy(double aggressionNoise = 0.0)
    {
        _aggressionNoise = Math.Clamp(aggressionNoise, 0.0, 1.0);
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        if (!entity.IsAlive)
        {
            return new SkipDecision(entity.Id);
        }

        var snapshot = context.Snapshot;
        var entityPos = new Position(entity.X, entity.Y);

        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        var livingAllies = context.OwnedEntities
            .Where(e => e.IsAlive && e.Id != entity.Id)
            .ToList();

        var occupiedTiles = new HashSet<(int X, int Y)>();
        var enemyByTile = new Dictionary<(int X, int Y), EntitySnapshot>();
        foreach (var other in snapshot.Entities)
        {
            if (!other.IsAlive || other.Id == entity.Id)
            {
                continue;
            }

            occupiedTiles.Add((other.X, other.Y));
            if (other.PlayerId != entity.PlayerId)
            {
                enemyByTile[(other.X, other.Y)] = other;
            }
        }

        var nearbyEnemiesAroundEntity = CountEnemiesWithinChebyshev(livingEnemies, entity.X, entity.Y, GameRules.ShockwaveRadius);
        var forbiddenTiles = new HashSet<(int X, int Y)>();

        PowerUpSnapshot? bestPickup = null;
        var bestScore = 0.0;
        var bestTravelDist = int.MaxValue;

        foreach (var pickup in snapshot.PowerUps)
        {
            var travelDist = ManhattanDistance(entity.X, entity.Y, pickup.X, pickup.Y);

            if (ShouldForbidTimedBuffOverwrite(pickup, entity, nearbyEnemiesAroundEntity, livingAllies.Count))
            {
                forbiddenTiles.Add((pickup.X, pickup.Y));
                continue;
            }

            // Expire check: skip pickups that will disappear before we can step onto them.
            if (pickup.ArmingTicksRemaining == 0 && travelDist >= pickup.TicksRemaining)
            {
                continue;
            }

            // No need to chase a fresh copy of the buff we already have active.
            if (entity.Buff is { } activeBuff
                && activeBuff.TicksRemaining > BuffRefreshThresholdTicks
                && pickup.Type == activeBuff.Type)
            {
                continue;
            }

            var baseValue = ComputePickupBaseValue(pickup, entity, livingEnemies, livingAllies, nearbyEnemiesAroundEntity);
            if (baseValue <= 0.0)
            {
                continue;
            }

            var effectiveDist = Math.Max(1, Math.Max(travelDist, pickup.ArmingTicksRemaining));
            var score = baseValue / effectiveDist;

            if (score > bestScore
                || (Math.Abs(score - bestScore) < 1e-9 && bestPickup is not null
                    && (travelDist < bestTravelDist || (travelDist == bestTravelDist && pickup.Id < bestPickup.Id))))
            {
                bestScore = score;
                bestPickup = pickup;
                bestTravelDist = travelDist;
            }
        }

        // Adjacent pickup handling, including ShockwaveCore arming contest.
        if (bestPickup is not null && bestTravelDist == 1)
        {
            if (bestPickup.Type == PowerUpType.ShockwaveCore && bestPickup.ArmingTicksRemaining > 1)
            {
                return DecideWhileHoldingPickup(entity, entityPos, snapshot, enemyByTile, livingEnemies);
            }

            var pickupDir = DirectionExtensions.GetDirectionTowards(entityPos, new Position(bestPickup.X, bestPickup.Y));
            if (!occupiedTiles.Contains((bestPickup.X, bestPickup.Y)))
            {
                return new MoveDecision(entity.Id, pickupDir);
            }

            if (enemyByTile.ContainsKey((bestPickup.X, bestPickup.Y)))
            {
                return new AttackDecision(entity.Id, pickupDir);
            }
        }

        // Execute active timed buff immediately when a good target is available.
        if (TryDecideActiveBuffAttack(entity, entityPos, snapshot, enemyByTile, livingEnemies) is { } buffAttack)
        {
            return buffAttack;
        }

        // Adjacent melee combat (respecting ReflectShield and urgent pickups).
        var adjacentEnemies = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .ToList();

        if (adjacentEnemies.Count > 0)
        {
            var lethalTarget = PickBestLethalAdjacentEnemy(entity, adjacentEnemies);
            if (lethalTarget is not null)
            {
                return new AttackDecision(
                    entity.Id,
                    DirectionExtensions.GetDirectionTowards(entityPos, new Position(lethalTarget.X, lethalTarget.Y)));
            }

            var hasUrgentPickup = bestPickup is not null
                && (bestScore >= UrgentPickupScoreThreshold
                    || (bestPickup.Type == PowerUpType.RepairKit && entity.Health <= 50));

            var shouldFight = !hasUrgentPickup
                || (_aggressionNoise > 0.0 && Random.Shared.NextDouble() < _aggressionNoise);

            if (shouldFight)
            {
                var meleeTarget = PickBestAdjacentMeleeTarget(entity, adjacentEnemies);
                if (meleeTarget is not null)
                {
                    return new AttackDecision(
                        entity.Id,
                        DirectionExtensions.GetDirectionTowards(entityPos, new Position(meleeTarget.X, meleeTarget.Y)));
                }
            }
        }

        // Move toward the highest-scoring pickup (avoiding forbidden timed buffs and occupied cells).
        if (bestPickup is not null)
        {
            if (bestTravelDist == 0)
            {
                return new SkipDecision(entity.Id);
            }

            var moveDir = FindBestStep(entityPos, new Position(bestPickup.X, bestPickup.Y), snapshot, occupiedTiles, forbiddenTiles);
            if (moveDir is { } pickupMoveDir)
            {
                return new MoveDecision(entity.Id, pickupMoveDir);
            }
        }

        // Fallback: pursue the best living enemy.
        if (livingEnemies.Count > 0)
        {
            var targetEnemy = livingEnemies
                .OrderBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
                .ThenBy(e => e.Buff?.Type == PowerUpType.ReflectShield ? 1 : 0)
                .ThenBy(e => e.Health)
                .ThenBy(e => e.Id)
                .First();

            var chaseDir = FindBestStep(entityPos, new Position(targetEnemy.X, targetEnemy.Y), snapshot, occupiedTiles, forbiddenTiles);
            return chaseDir is { } dir
                ? new MoveDecision(entity.Id, dir)
                : new SkipDecision(entity.Id);
        }

        // No living enemies and no pickups.
        if (snapshot.PowerUps.Count == 0)
        {
            return new SkipDecision(entity.Id);
        }

        // Patrol toward the central zone [8..23] when no enemies or desirable pickups exist.
        if (!IsInCentralZone(entity.X, entity.Y))
        {
            var patrolDir = FindBestStep(
                entityPos,
                new Position(CentralZoneCenter, CentralZoneCenter),
                snapshot,
                occupiedTiles,
                forbiddenTiles);

            if (patrolDir is { } dir)
            {
                return new MoveDecision(entity.Id, dir);
            }
        }

        return new SkipDecision(entity.Id);
    }

    private static BotDecision DecideWhileHoldingPickup(
        EntitySnapshot entity,
        Position entityPos,
        GridSnapshot snapshot,
        Dictionary<(int X, int Y), EntitySnapshot> enemyByTile,
        List<EntitySnapshot> livingEnemies)
    {
        if (TryDecideActiveBuffAttack(entity, entityPos, snapshot, enemyByTile, livingEnemies) is { } buffAttack)
        {
            return buffAttack;
        }

        var adjacentEnemies = livingEnemies
            .Where(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .ToList();

        var target = PickBestLethalAdjacentEnemy(entity, adjacentEnemies)
            ?? PickBestAdjacentMeleeTarget(entity, adjacentEnemies);

        if (target is not null)
        {
            return new AttackDecision(
                entity.Id,
                DirectionExtensions.GetDirectionTowards(entityPos, new Position(target.X, target.Y)));
        }

        return new SkipDecision(entity.Id);
    }

    private static BotDecision? TryDecideActiveBuffAttack(
        EntitySnapshot entity,
        Position entityPos,
        GridSnapshot snapshot,
        Dictionary<(int X, int Y), EntitySnapshot> enemyByTile,
        List<EntitySnapshot> livingEnemies)
    {
        if (entity.Buff is not { } activeBuff)
        {
            return null;
        }

        if (activeBuff.Type == PowerUpType.PiercingLance)
        {
            var bestDir = FindBestPiercingLanceDirection(entity, snapshot, enemyByTile);
            if (bestDir is { } dir)
            {
                return new AttackDecision(entity.Id, dir);
            }
        }
        else if (activeBuff.Type == PowerUpType.WhirlwindBlade)
        {
            var nearbyEnemy = livingEnemies
                .Where(e => ChebyshevDistance(entity.X, entity.Y, e.X, e.Y) == 1)
                .OrderBy(e => e.Buff?.Type == PowerUpType.ReflectShield ? 1 : 0)
                .ThenBy(e => e.Health)
                .FirstOrDefault();

            if (nearbyEnemy is not null)
            {
                return new AttackDecision(
                    entity.Id,
                    DirectionExtensions.GetDirectionTowards(entityPos, new Position(nearbyEnemy.X, nearbyEnemy.Y)));
            }
        }

        return null;
    }

    private static Direction? FindBestPiercingLanceDirection(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        Dictionary<(int X, int Y), EntitySnapshot> enemyByTile)
    {
        Direction? bestDirection = null;
        var bestRayScore = double.NegativeInfinity;
        var bestEnemyCount = 0;

        foreach (var direction in AllDirections)
        {
            var enemyCount = 0;
            var rayScore = 0.0;
            var incomingReflectDamage = 0;
            var (x, y) = (entity.X, entity.Y);

            while (true)
            {
                (x, y) = DirectionExtensions.GetDestinationCoords(x, y, direction);
                if (!InBounds(snapshot, x, y))
                {
                    break;
                }

                if (!enemyByTile.TryGetValue((x, y), out var enemy))
                {
                    continue;
                }

                enemyCount++;
                var isReflected = enemy.Buff?.Type == PowerUpType.ReflectShield;
                var damage = GetExpectedDamageToTarget(entity, enemy);
                rayScore += 10.0;
                if (enemy.Health <= damage)
                {
                    rayScore += 5.0;
                }

                if (isReflected)
                {
                    incomingReflectDamage += entity.AttackPower;
                    rayScore -= 6.0;
                }
            }

            if (enemyCount == 0)
            {
                continue;
            }

            if (incomingReflectDamage >= entity.Health && enemyCount == 1)
            {
                rayScore -= 20.0;
            }

            if (rayScore > bestRayScore || (Math.Abs(rayScore - bestRayScore) < 1e-9 && enemyCount > bestEnemyCount))
            {
                bestRayScore = rayScore;
                bestEnemyCount = enemyCount;
                bestDirection = direction;
            }
        }

        return bestDirection is not null && bestRayScore > 0.0 ? bestDirection : null;
    }

    private static double ComputePickupBaseValue(
        PowerUpSnapshot pickup,
        EntitySnapshot entity,
        List<EntitySnapshot> livingEnemies,
        List<EntitySnapshot> livingAllies,
        int nearbyEnemiesAroundEntity)
    {
        double value = pickup.Type switch
        {
            PowerUpType.RepairKit => ComputeRepairKitValue(entity),
            PowerUpType.ShockwaveCore => 40.0 + 35.0 * CountEnemiesWithinChebyshev(livingEnemies, pickup.X, pickup.Y, GameRules.ShockwaveRadius),
            PowerUpType.PiercingLance => ComputePiercingLanceValue(entity, livingEnemies, livingAllies),
            PowerUpType.ReflectShield => 70.0
                + nearbyEnemiesAroundEntity * 10.0
                + (entity.Health < 80 ? 20.0 : 0.0),
            PowerUpType.WhirlwindBlade => 65.0
                + 20.0 * CountEnemiesWithinChebyshev(livingEnemies, pickup.X, pickup.Y, GameRules.ShockwaveRadius),
            _ => 0.0
        };

        if (value > 0.0
            && entity.Buff is { } activeBuff
            && activeBuff.TicksRemaining <= BuffRefreshThresholdTicks
            && pickup.Type == activeBuff.Type)
        {
            value += 15.0;
        }

        return value;
    }

    private static double ComputeRepairKitValue(EntitySnapshot entity)
    {
        var missingHp = Math.Max(0, GameRules.MaxHealth - entity.Health);
        return missingHp == 0 ? 0.0 : missingHp * 2.0;
    }

    private static double ComputePiercingLanceValue(
        EntitySnapshot entity,
        List<EntitySnapshot> livingEnemies,
        List<EntitySnapshot> livingAllies)
    {
        var value = 75.0 + 5.0 * Math.Min(livingAllies.Count, 4);
        if (livingEnemies.Any(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y) >= 3))
        {
            value += 10.0;
        }

        return value;
    }

    private static bool ShouldForbidTimedBuffOverwrite(
        PowerUpSnapshot pickup,
        EntitySnapshot entity,
        int nearbyEnemies,
        int livingAllyCount)
    {
        if (!pickup.Type.IsTimedBuff())
        {
            return false;
        }

        if (entity.Buff is not { } activeBuff
            || !activeBuff.Type.IsTimedBuff()
            || activeBuff.TicksRemaining <= BuffRefreshThresholdTicks
            || pickup.Type == activeBuff.Type)
        {
            return false;
        }

        var currentTier = GetBuffTier(activeBuff.Type, nearbyEnemies, entity.Health, livingAllyCount);
        var candidateTier = GetBuffTier(pickup.Type, nearbyEnemies, entity.Health, livingAllyCount);

        return candidateTier <= currentTier;
    }

    private static int GetBuffTier(PowerUpType type, int nearbyEnemies, int health, int livingAllyCount) => type switch
    {
        PowerUpType.PiercingLance => livingAllyCount >= 2 ? 4 : 3,
        PowerUpType.WhirlwindBlade => nearbyEnemies >= 2 ? 3 : 2,
        PowerUpType.ReflectShield => health < 60 && nearbyEnemies >= 2 ? 3 : 2,
        _ => 0
    };

    private static EntitySnapshot? PickBestLethalAdjacentEnemy(
        EntitySnapshot entity,
        List<EntitySnapshot> adjacentEnemies)
    {
        return adjacentEnemies
            .Where(e => e.Health <= GetExpectedDamageToTarget(entity, e))
            .OrderBy(e => e.Buff?.Type == PowerUpType.ReflectShield ? 1 : 0)
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();
    }

    private static EntitySnapshot? PickBestAdjacentMeleeTarget(
        EntitySnapshot entity,
        List<EntitySnapshot> adjacentEnemies)
    {
        var nonReflect = adjacentEnemies
            .Where(e => e.Buff?.Type != PowerUpType.ReflectShield)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (nonReflect is not null)
        {
            return nonReflect;
        }

        return adjacentEnemies
            .Where(e => e.Health <= entity.AttackPower)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();
    }

    private static int GetExpectedDamageToTarget(EntitySnapshot attacker, EntitySnapshot target)
    {
        return target.Buff?.Type == PowerUpType.ReflectShield
            ? (attacker.AttackPower + 1) / 2
            : attacker.AttackPower;
    }

    private static Direction? FindBestStep(
        Position start,
        Position target,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupiedTiles,
        HashSet<(int X, int Y)> forbiddenTiles)
    {
        if (start == target)
        {
            return null;
        }

        var goal = (target.X, target.Y);
        var queue = new Queue<(int X, int Y, Direction FirstStep)>();
        var visited = new HashSet<(int X, int Y)> { (start.X, start.Y) };

        foreach (var direction in OrderDirectionsToward(start, target))
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(start.X, start.Y, direction);
            if (!InBounds(snapshot, nx, ny) || forbiddenTiles.Contains((nx, ny)) || occupiedTiles.Contains((nx, ny)))
            {
                continue;
            }

            if ((nx, ny) == goal)
            {
                return direction;
            }

            if (visited.Add((nx, ny)))
            {
                queue.Enqueue((nx, ny, direction));
            }
        }

        while (queue.Count > 0)
        {
            var (cx, cy, firstStep) = queue.Dequeue();
            foreach (var direction in AllDirections)
            {
                var (nx, ny) = DirectionExtensions.GetDestinationCoords(cx, cy, direction);
                if (!InBounds(snapshot, nx, ny) || forbiddenTiles.Contains((nx, ny)))
                {
                    continue;
                }

                if ((nx, ny) == goal)
                {
                    return firstStep;
                }

                if (occupiedTiles.Contains((nx, ny)) || !visited.Add((nx, ny)))
                {
                    continue;
                }

                queue.Enqueue((nx, ny, firstStep));
            }
        }

        // Greedy fallback when target is unreachable, still avoiding occupied and forbidden tiles.
        Direction? fallback = null;
        var bestDist = int.MaxValue;
        foreach (var direction in OrderDirectionsToward(start, target))
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(start.X, start.Y, direction);
            if (!InBounds(snapshot, nx, ny) || forbiddenTiles.Contains((nx, ny)) || occupiedTiles.Contains((nx, ny)))
            {
                continue;
            }

            var dist = ManhattanDistance(nx, ny, target.X, target.Y);
            if (dist < bestDist)
            {
                bestDist = dist;
                fallback = direction;
            }
        }

        return fallback;
    }

    private static IEnumerable<Direction> OrderDirectionsToward(Position from, Position to)
    {
        return AllDirections.OrderBy(d =>
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(from.X, from.Y, d);
            return ManhattanDistance(nx, ny, to.X, to.Y);
        });
    }

    private static int CountEnemiesWithinChebyshev(List<EntitySnapshot> livingEnemies, int x, int y, int radius)
    {
        var count = 0;
        foreach (var enemy in livingEnemies)
        {
            if (ChebyshevDistance(x, y, enemy.X, enemy.Y) <= radius)
            {
                count++;
            }
        }

        return count;
    }

    private static bool InBounds(GridSnapshot snapshot, int x, int y) =>
        x >= 0 && x < snapshot.Width && y >= 0 && y < snapshot.Height;

    private static bool IsInCentralZone(int x, int y) =>
        x is >= GameRules.CentralZoneMin and <= GameRules.CentralZoneMax
        && y is >= GameRules.CentralZoneMin and <= GameRules.CentralZoneMax;

    private static int ManhattanDistance(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) + Math.Abs(y1 - y2);

    private static int ChebyshevDistance(int x1, int y1, int x2, int y2) =>
        Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));
}
