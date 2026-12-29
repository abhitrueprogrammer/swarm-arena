using Arena.Bot.Core;
using Arena.Contracts;

public sealed class MoveBlockerStrategy : IEntityStrategy
{
    private const int LowHealthThreshold = 40;
    private const int PowerUpRunnerMaxDistance = 6;
    private const int EdgeMargin = 3;

    private readonly int _holdPatienceTicks;
    private int? _lastMatchId;
    private int _lastTick = -1;
    private int? _lastTargetId;
    private Position? _lastBlockTile;
    private int _consecutiveHoldTicks;

    public MoveBlockerStrategy(int holdPatienceTicks = 4)
    {
        _holdPatienceTicks = Math.Max(1, holdPatienceTicks);
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var snapshot = context.Snapshot;
        ResetIfNeeded(snapshot, context.Events);

        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        if (livingEnemies.Count == 0)
        {
            ResetHoldCounter();
            return new SkipDecision(entity.Id);
        }

        var livingOwned = context.OwnedEntities
            .Where(e => e.IsAlive)
            .ToList();

        if (livingOwned.Count == 0)
        {
            livingOwned.Add(entity);
        }

        var livingEntities = snapshot.Entities
            .Where(e => e.IsAlive)
            .ToList();

        var readyPowerUps = snapshot.PowerUps
            .Where(p => p.ArmingTicksRemaining == 0 && IsInBounds(p.X, p.Y, snapshot))
            .ToList();

        var entityPos = new Position(entity.X, entity.Y);
        var (target, predictedTile) = SelectTargetAndPrediction(
            entity,
            livingEnemies,
            livingOwned,
            livingEntities,
            readyPowerUps,
            snapshot);

        var adjacentEnemy = FindPreferredAdjacentEnemy(entity, target, livingEnemies);

        // Collision-block: step directly onto the target's predicted next empty tile.
        if (predictedTile is { } blockTile
            && ManhattanDistance(entity.X, entity.Y, blockTile.X, blockTile.Y) == 1
            && IsEmptyInBounds(blockTile.X, blockTile.Y, snapshot, livingEntities))
        {
            if (_consecutiveHoldTicks >= _holdPatienceTicks && adjacentEnemy is not null)
            {
                ResetHoldCounter();
                return new AttackDecision(
                    entity.Id,
                    DirectionExtensions.GetDirectionTowards(entityPos, new Position(adjacentEnemy.X, adjacentEnemy.Y)));
            }

            UpdateHoldCounter(target.Id, blockTile);
            return new MoveDecision(
                entity.Id,
                DirectionExtensions.GetDirectionTowards(entityPos, blockTile));
        }

        // Already adjacent to the target: punish with reflect, finish/break stalemate, or pin.
        if (ManhattanDistance(entity.X, entity.Y, target.X, target.Y) == 1)
        {
            var targetPos = new Position(target.X, target.Y);
            var targetHasReflect = HasReflectShield(target);

            if (HasReflectShield(entity))
            {
                if (!targetHasReflect)
                {
                    ResetHoldCounter();
                    return new AttackDecision(
                        entity.Id,
                        DirectionExtensions.GetDirectionTowards(entityPos, targetPos));
                }

                UpdateHoldCounter(target.Id, entityPos);
                return new SkipDecision(entity.Id);
            }

            var canFinishTarget = target.Health <= entity.AttackPower;
            if (!targetHasReflect && (_consecutiveHoldTicks >= _holdPatienceTicks || canFinishTarget))
            {
                ResetHoldCounter();
                return new AttackDecision(
                    entity.Id,
                    DirectionExtensions.GetDirectionTowards(entityPos, targetPos));
            }

            if (predictedTile is { } escapeTile
                && IsEmptyInBounds(escapeTile.X, escapeTile.Y, snapshot, livingEntities))
            {
                var moveToEscape = TryFindMoveTowards(entityPos, escapeTile, snapshot, livingEntities);
                if (moveToEscape is { } escapeDir)
                {
                    var dest = DirectionExtensions.GetDestination(entityPos, escapeDir);
                    UpdateHoldCounter(target.Id, dest);
                    return new MoveDecision(entity.Id, escapeDir);
                }
            }

            UpdateHoldCounter(target.Id, entityPos);
            return new SkipDecision(entity.Id);
        }

        // Approach the predicted block tile (or target position if no empty prediction exists).
        ResetHoldCounter();
        var goal = predictedTile ?? new Position(target.X, target.Y);
        var approachDirection = TryFindMoveTowards(entityPos, goal, snapshot, livingEntities);
        if (approachDirection is { } moveDir)
        {
            return new MoveDecision(entity.Id, moveDir);
        }

        return new SkipDecision(entity.Id);
    }

    private void ResetIfNeeded(GridSnapshot snapshot, IReadOnlyList<Event>? events)
    {
        var hasLifecycleEvent = false;
        if (events is not null)
        {
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i] is MatchStarted or MatchEnded)
                {
                    hasLifecycleEvent = true;
                    break;
                }
            }
        }

        if (hasLifecycleEvent
            || (_lastMatchId.HasValue && _lastMatchId.Value != snapshot.MatchId)
            || snapshot.Tick < _lastTick)
        {
            ResetHoldCounter();
        }

        _lastMatchId = snapshot.MatchId;
        _lastTick = snapshot.Tick;
    }

    private void UpdateHoldCounter(int targetId, Position blockTile)
    {
        if (_lastTargetId == targetId && _lastBlockTile == blockTile)
        {
            _consecutiveHoldTicks++;
        }
        else
        {
            _lastTargetId = targetId;
            _lastBlockTile = blockTile;
            _consecutiveHoldTicks = 1;
        }
    }

    private void ResetHoldCounter()
    {
        _lastTargetId = null;
        _lastBlockTile = null;
        _consecutiveHoldTicks = 0;
    }

    private static (EntitySnapshot Target, Position? PredictedTile) SelectTargetAndPrediction(
        EntitySnapshot self,
        List<EntitySnapshot> livingEnemies,
        List<EntitySnapshot> livingOwned,
        List<EntitySnapshot> livingEntities,
        List<PowerUpSnapshot> readyPowerUps,
        GridSnapshot snapshot)
    {
        // 1. Fleeing low-HP living enemy (Health <= 40).
        var readyRepairKits = readyPowerUps
            .Where(p => p.Type == PowerUpType.RepairKit)
            .ToList();

        var lowHpTarget = livingEnemies
            .Where(e => e.Health <= LowHealthThreshold)
            .OrderBy(e => ManhattanDistance(self.X, self.Y, e.X, e.Y))
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (lowHpTarget is not null)
        {
            var predicted = PredictFleeingStep(
                lowHpTarget,
                readyRepairKits,
                livingOwned,
                livingEntities,
                snapshot);
            return (lowHpTarget, predicted);
        }

        // 2. Power-up runner (nearest ready power-up within distance <= 6 or closer than us).
        if (readyPowerUps.Count > 0)
        {
            EntitySnapshot? runnerTarget = null;
            PowerUpSnapshot? runnerPowerUp = null;
            var bestEnemyPuDist = int.MaxValue;
            var bestSelfDist = int.MaxValue;

            foreach (var enemy in livingEnemies)
            {
                var nearestPu = readyPowerUps
                    .Where(p => p.X != enemy.X || p.Y != enemy.Y)
                    .OrderBy(p => ManhattanDistance(enemy.X, enemy.Y, p.X, p.Y))
                    .ThenBy(p => p.Id)
                    .FirstOrDefault();

                if (nearestPu is null)
                {
                    continue;
                }

                var enemyDist = ManhattanDistance(enemy.X, enemy.Y, nearestPu.X, nearestPu.Y);
                var selfToPuDist = ManhattanDistance(self.X, self.Y, nearestPu.X, nearestPu.Y);

                if (enemyDist > PowerUpRunnerMaxDistance && enemyDist >= selfToPuDist)
                {
                    continue;
                }

                var selfToEnemyDist = ManhattanDistance(self.X, self.Y, enemy.X, enemy.Y);
                var isBetter = enemyDist < bestEnemyPuDist
                    || (enemyDist == bestEnemyPuDist && selfToEnemyDist < bestSelfDist)
                    || (enemyDist == bestEnemyPuDist && selfToEnemyDist == bestSelfDist && runnerTarget is not null && enemy.Id < runnerTarget.Id);

                if (isBetter)
                {
                    runnerTarget = enemy;
                    runnerPowerUp = nearestPu;
                    bestEnemyPuDist = enemyDist;
                    bestSelfDist = selfToEnemyDist;
                }
            }

            if (runnerTarget is not null && runnerPowerUp is not null)
            {
                var predicted = PredictStepTowards(
                    runnerTarget,
                    new Position(runnerPowerUp.X, runnerPowerUp.Y),
                    snapshot,
                    livingEntities);
                return (runnerTarget, predicted);
            }
        }

        // 3. Edge-pinnable enemy.
        var edgeTarget = livingEnemies
            .Where(e => IsNearEdge(e, snapshot))
            .OrderBy(e => ManhattanDistance(self.X, self.Y, e.X, e.Y))
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (edgeTarget is not null)
        {
            var nearestAlly = FindNearestEntity(edgeTarget, livingOwned);
            var predicted = PredictStepTowards(
                edgeTarget,
                new Position(nearestAlly.X, nearestAlly.Y),
                snapshot,
                livingEntities);

            if (predicted is null)
            {
                var center = new Position(snapshot.Width / 2, snapshot.Height / 2);
                predicted = PredictStepTowards(edgeTarget, center, snapshot, livingEntities);
            }

            return (edgeTarget, predicted);
        }

        // 4. Fallback: nearest living enemy moving toward its nearest living opponent (our ally).
        var fallbackTarget = livingEnemies
            .OrderBy(e => ManhattanDistance(self.X, self.Y, e.X, e.Y))
            .ThenBy(e => e.Id)
            .First();

        var closestOpponent = FindNearestEntity(fallbackTarget, livingOwned);
        var fallbackPredicted = PredictStepTowards(
            fallbackTarget,
            new Position(closestOpponent.X, closestOpponent.Y),
            snapshot,
            livingEntities);

        return (fallbackTarget, fallbackPredicted);
    }

    private static Position? PredictFleeingStep(
        EntitySnapshot target,
        List<PowerUpSnapshot> readyRepairKits,
        List<EntitySnapshot> livingOwned,
        List<EntitySnapshot> livingEntities,
        GridSnapshot snapshot)
    {
        var nearestKit = readyRepairKits
            .Where(p => p.X != target.X || p.Y != target.Y)
            .OrderBy(p => ManhattanDistance(target.X, target.Y, p.X, p.Y))
            .ThenBy(p => p.Id)
            .FirstOrDefault();

        if (nearestKit is not null)
        {
            var kitStep = PredictStepTowards(
                target,
                new Position(nearestKit.X, nearestKit.Y),
                snapshot,
                livingEntities);
            if (kitStep is not null)
            {
                return kitStep;
            }
        }

        var nearestThreat = FindNearestEntity(target, livingOwned);
        return PredictStepAway(
            target,
            new Position(nearestThreat.X, nearestThreat.Y),
            snapshot,
            livingEntities);
    }

    private static Position? PredictStepTowards(
        EntitySnapshot target,
        Position destination,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEntities)
    {
        if (target.X == destination.X && target.Y == destination.Y)
        {
            return null;
        }

        var targetPos = new Position(target.X, target.Y);
        var dir = TryFindMoveTowards(targetPos, destination, snapshot, livingEntities);
        return dir is { } d ? DirectionExtensions.GetDestination(targetPos, d) : null;
    }

    private static Position? PredictStepAway(
        EntitySnapshot target,
        Position threat,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEntities)
    {
        var currentDist = ManhattanDistance(target.X, target.Y, threat.X, threat.Y);
        Position? bestPos = null;
        var bestDist = currentDist - 1;

        Direction[] candidates =
        [
            Direction.Left,
            Direction.Right,
            Direction.Up,
            Direction.Down
        ];

        foreach (var direction in candidates)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(target.X, target.Y, direction);
            if (!IsEmptyInBounds(nx, ny, snapshot, livingEntities))
            {
                continue;
            }

            var dist = ManhattanDistance(nx, ny, threat.X, threat.Y);
            if (dist > bestDist)
            {
                bestDist = dist;
                bestPos = new Position(nx, ny);
            }
        }

        return bestPos;
    }

    private static Direction? TryFindMoveTowards(
        Position from,
        Position to,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEntities)
    {
        if (from == to)
        {
            return null;
        }

        var primary = DirectionExtensions.GetDirectionTowards(from, to);
        var (px, py) = DirectionExtensions.GetDestinationCoords(from.X, from.Y, primary);
        if (IsEmptyInBounds(px, py, snapshot, livingEntities))
        {
            return primary;
        }

        Direction? alternate = null;
        if (primary is Direction.Left or Direction.Right)
        {
            if (from.Y < to.Y)
            {
                alternate = Direction.Down;
            }
            else if (from.Y > to.Y)
            {
                alternate = Direction.Up;
            }
        }
        else
        {
            if (from.X < to.X)
            {
                alternate = Direction.Right;
            }
            else if (from.X > to.X)
            {
                alternate = Direction.Left;
            }
        }

        if (alternate is { } alt)
        {
            var (ax, ay) = DirectionExtensions.GetDestinationCoords(from.X, from.Y, alt);
            if (IsEmptyInBounds(ax, ay, snapshot, livingEntities))
            {
                return alt;
            }
        }

        return null;
    }

    private static EntitySnapshot? FindPreferredAdjacentEnemy(
        EntitySnapshot self,
        EntitySnapshot target,
        List<EntitySnapshot> livingEnemies)
    {
        var adjacent = livingEnemies
            .Where(e => ManhattanDistance(self.X, self.Y, e.X, e.Y) == 1)
            .OrderBy(e => e.Id == target.Id ? 0 : 1)
            .ThenBy(e => HasReflectShield(e) ? 1 : 0)
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        return adjacent;
    }

    private static EntitySnapshot FindNearestEntity(
        EntitySnapshot from,
        List<EntitySnapshot> candidates)
    {
        return candidates
            .OrderBy(e => ManhattanDistance(from.X, from.Y, e.X, e.Y))
            .ThenBy(e => e.Id)
            .First();
    }

    private static bool IsNearEdge(EntitySnapshot entity, GridSnapshot snapshot)
    {
        return entity.X <= EdgeMargin
            || entity.X >= snapshot.Width - 4
            || entity.Y <= EdgeMargin
            || entity.Y >= snapshot.Height - 4;
    }

    private static bool HasReflectShield(EntitySnapshot entity)
    {
        return entity.Buff is { Type: PowerUpType.ReflectShield, TicksRemaining: > 0 };
    }

    private static bool IsEmptyInBounds(
        int x,
        int y,
        GridSnapshot snapshot,
        List<EntitySnapshot> livingEntities)
    {
        if (!IsInBounds(x, y, snapshot))
        {
            return false;
        }

        for (var i = 0; i < livingEntities.Count; i++)
        {
            if (livingEntities[i].X == x && livingEntities[i].Y == y)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsInBounds(int x, int y, GridSnapshot snapshot)
    {
        return x >= 0 && x < snapshot.Width && y >= 0 && y < snapshot.Height;
    }

    private static int ManhattanDistance(int x1, int y1, int x2, int y2)
    {
        return Math.Abs(x1 - x2) + Math.Abs(y1 - y2);
    }
}
