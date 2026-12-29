using Arena.Bot.Core;
using Arena.Contracts;

public sealed class VendettaChaserStrategy : IEntityStrategy
{
    private const int PowerUpDetourRange = 3;
    private const int ChainLockRange = 6;

    private static readonly Direction[] AllDirections =
    [
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    ];

    private readonly int _ignoreHealBelowHp;
    private int? _vendettaTargetId;
    private int _lastTick = -1;
    private int _lastMatchId = -1;

    public VendettaChaserStrategy(int ignoreHealBelowHp = 50)
    {
        _ignoreHealBelowHp = ignoreHealBelowHp;
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var snapshot = context.Snapshot;
        var events = context.Events;

        bool hasMatchEnded = false;
        bool hasMatchStarted = false;
        foreach (var ev in events)
        {
            if (ev is MatchEnded)
            {
                hasMatchEnded = true;
            }
            else if (ev is MatchStarted)
            {
                hasMatchStarted = true;
            }
        }

        if (hasMatchEnded ||
            hasMatchStarted ||
            snapshot.MatchId != _lastMatchId ||
            snapshot.Tick < _lastTick)
        {
            _vendettaTargetId = null;
        }

        _lastTick = snapshot.Tick;
        _lastMatchId = snapshot.MatchId;

        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        if (livingEnemies.Count == 0)
        {
            _vendettaTargetId = null;
            return new SkipDecision(entity.Id);
        }

        var livingEnemyIds = new HashSet<int>(livingEnemies.Count);
        foreach (var enemy in livingEnemies)
        {
            livingEnemyIds.Add(enemy.Id);
        }

        // Update vendetta lock from the most recent hit by a living enemy (tie-break: last in list).
        if (!(hasMatchEnded && !hasMatchStarted))
        {
            int? latestAttackerId = null;
            int latestHitTick = int.MinValue;

            foreach (var hit in events.OfType<EntityHitEvent>())
            {
                if (hit.VictimId != entity.Id || hit.AttackerPlayerId == entity.PlayerId)
                {
                    continue;
                }

                if (!livingEnemyIds.Contains(hit.AttackerId))
                {
                    continue;
                }

                if (hit.Tick >= latestHitTick)
                {
                    latestHitTick = hit.Tick;
                    latestAttackerId = hit.AttackerId;
                }
            }

            if (latestAttackerId.HasValue)
            {
                _vendettaTargetId = latestAttackerId.Value;
            }
        }

        // Verify locked target is still alive; otherwise clear and chain-lock nearest within range.
        EntitySnapshot? lockedTarget = null;
        if (_vendettaTargetId.HasValue)
        {
            lockedTarget = livingEnemies.FirstOrDefault(e => e.Id == _vendettaTargetId.Value);
            if (lockedTarget is null)
            {
                _vendettaTargetId = null;
                var chainTarget = FindNearest(entity, livingEnemies, ChainLockRange);
                if (chainTarget is not null)
                {
                    _vendettaTargetId = chainTarget.Id;
                    lockedTarget = chainTarget;
                }
            }
        }

        var target = lockedTarget ?? FindNearest(entity, livingEnemies)!;
        var entityPos = new Position(entity.X, entity.Y);
        var targetPos = new Position(target.X, target.Y);
        var targetDist = ManhattanDistance(entity.X, entity.Y, target.X, target.Y);

        var occupied = BuildOccupiedTiles(snapshot);

        // Phase 6.1 power-up detour hook.
        var detourDecision = TryPowerUpDetour(entity, snapshot, occupied, targetDist);
        if (detourDecision is not null)
        {
            return detourDecision;
        }

        // Adjacent to our primary target: always strike.
        if (targetDist == 1)
        {
            return new AttackDecision(entity.Id, DirectionExtensions.GetDirectionTowards(entityPos, targetPos));
        }

        // Holding WhirlwindBlade and an enemy is adjacent: swing immediately.
        if (entity.Buff?.Type == PowerUpType.WhirlwindBlade)
        {
            var adjacentWhirlwindTarget = FindFirstAdjacentEnemy(entity, livingEnemies);
            if (adjacentWhirlwindTarget is not null)
            {
                return new AttackDecision(
                    entity.Id,
                    DirectionExtensions.GetDirectionTowards(entityPos, new Position(adjacentWhirlwindTarget.X, adjacentWhirlwindTarget.Y)));
            }
        }

        // Try stepping strictly closer to target on an empty in-bounds tile (primary then secondary axis).
        var preferredDirections = GetPreferredDirectionsTowards(entity.X, entity.Y, target.X, target.Y);
        foreach (var dir in preferredDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
            if (IsEmptyInBounds(nx, ny, snapshot, occupied))
            {
                return new MoveDecision(entity.Id, dir);
            }
        }

        // No empty step brings us closer: attack a blocking or adjacent living enemy instead of retreating.
        var blocker = FindBlockingEnemy(entity, preferredDirections, livingEnemies)
            ?? FindFirstAdjacentEnemy(entity, livingEnemies);
        if (blocker is not null)
        {
            return new AttackDecision(
                entity.Id,
                DirectionExtensions.GetDirectionTowards(entityPos, new Position(blocker.X, blocker.Y)));
        }

        // Completely blocked by teammates or map edges with no adjacent enemy: flank via best empty tile.
        var flankDirection = FindBestEmptyDirection(entity, target.X, target.Y, snapshot, occupied);
        if (flankDirection.HasValue)
        {
            return new MoveDecision(entity.Id, flankDirection.Value);
        }

        // Surrounded with no empty tiles and no adjacent enemies: push toward target.
        return new MoveDecision(entity.Id, DirectionExtensions.GetDirectionTowards(entityPos, targetPos));
    }

    private BotDecision? TryPowerUpDetour(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupied,
        int targetDist)
    {
        var currentBuff = entity.Buff?.Type ?? PowerUpType.None;
        PowerUpSnapshot? bestBuff = null;
        int bestBuffDist = int.MaxValue;
        PowerUpSnapshot? adjacentRepairKit = null;

        foreach (var powerUp in snapshot.PowerUps)
        {
            if (powerUp.ArmingTicksRemaining != 0)
            {
                continue;
            }

            var dist = ManhattanDistance(entity.X, entity.Y, powerUp.X, powerUp.Y);
            if (dist == 0)
            {
                continue;
            }

            if (powerUp.Type is PowerUpType.WhirlwindBlade or PowerUpType.ReflectShield)
            {
                if (dist <= PowerUpDetourRange && currentBuff != powerUp.Type)
                {
                    if (bestBuff is null ||
                        dist < bestBuffDist ||
                        (dist == bestBuffDist && powerUp.Type == PowerUpType.WhirlwindBlade && bestBuff.Type != PowerUpType.WhirlwindBlade) ||
                        (dist == bestBuffDist && powerUp.Type == bestBuff.Type && powerUp.Id < bestBuff.Id))
                    {
                        bestBuff = powerUp;
                        bestBuffDist = dist;
                    }
                }
            }
            else if (powerUp.Type == PowerUpType.RepairKit &&
                     dist == 1 &&
                     (entity.Health <= _ignoreHealBelowHp || (entity.Health < GameRules.MaxHealth && targetDist > 1)) &&
                     IsEmptyInBounds(powerUp.X, powerUp.Y, snapshot, occupied))
            {
                if (adjacentRepairKit is null || powerUp.Id < adjacentRepairKit.Id)
                {
                    adjacentRepairKit = powerUp;
                }
            }
        }

        if (bestBuff is not null)
        {
            var preferredDirections = GetPreferredDirectionsTowards(entity.X, entity.Y, bestBuff.X, bestBuff.Y);
            foreach (var dir in preferredDirections)
            {
                var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
                if (IsEmptyInBounds(nx, ny, snapshot, occupied))
                {
                    return new MoveDecision(entity.Id, dir);
                }
            }
        }

        if (adjacentRepairKit is not null)
        {
            return new MoveDecision(
                entity.Id,
                DirectionExtensions.GetDirectionTowards(
                    new Position(entity.X, entity.Y),
                    new Position(adjacentRepairKit.X, adjacentRepairKit.Y)));
        }

        return null;
    }

    private static HashSet<(int X, int Y)> BuildOccupiedTiles(GridSnapshot snapshot)
    {
        var occupied = new HashSet<(int X, int Y)>();
        foreach (var e in snapshot.Entities)
        {
            if (e.IsAlive)
            {
                occupied.Add((e.X, e.Y));
            }
        }

        return occupied;
    }

    private static bool IsEmptyInBounds(
        int x,
        int y,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupied)
    {
        return x >= 0 &&
               x < snapshot.Width &&
               y >= 0 &&
               y < snapshot.Height &&
               !occupied.Contains((x, y));
    }

    private static int ManhattanDistance(int x1, int y1, int x2, int y2)
        => Math.Abs(x1 - x2) + Math.Abs(y1 - y2);

    private static EntitySnapshot? FindNearest(
        EntitySnapshot origin,
        IReadOnlyList<EntitySnapshot> candidates,
        int? maxDistance = null)
    {
        EntitySnapshot? best = null;
        int bestDist = int.MaxValue;

        foreach (var candidate in candidates)
        {
            var dist = ManhattanDistance(origin.X, origin.Y, candidate.X, candidate.Y);
            if (maxDistance.HasValue && dist > maxDistance.Value)
            {
                continue;
            }

            if (best is null || dist < bestDist || (dist == bestDist && candidate.Id < best.Id))
            {
                best = candidate;
                bestDist = dist;
            }
        }

        return best;
    }

    private static List<Direction> GetPreferredDirectionsTowards(int fromX, int fromY, int toX, int toY)
    {
        var dx = toX - fromX;
        var dy = toY - fromY;
        var directions = new List<Direction>(2);

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            if (dx != 0)
            {
                directions.Add(dx > 0 ? Direction.Right : Direction.Left);
            }

            if (dy != 0)
            {
                directions.Add(dy > 0 ? Direction.Down : Direction.Up);
            }
        }
        else
        {
            if (dy != 0)
            {
                directions.Add(dy > 0 ? Direction.Down : Direction.Up);
            }

            if (dx != 0)
            {
                directions.Add(dx > 0 ? Direction.Right : Direction.Left);
            }
        }

        return directions;
    }

    private static EntitySnapshot? FindBlockingEnemy(
        EntitySnapshot entity,
        IReadOnlyList<Direction> preferredDirections,
        IReadOnlyList<EntitySnapshot> livingEnemies)
    {
        foreach (var dir in preferredDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
            var blocker = livingEnemies.FirstOrDefault(e => e.X == nx && e.Y == ny);
            if (blocker is not null)
            {
                return blocker;
            }
        }

        return null;
    }

    private static EntitySnapshot? FindFirstAdjacentEnemy(
        EntitySnapshot entity,
        IReadOnlyList<EntitySnapshot> livingEnemies)
    {
        EntitySnapshot? best = null;
        foreach (var enemy in livingEnemies)
        {
            if (ManhattanDistance(entity.X, entity.Y, enemy.X, enemy.Y) != 1)
            {
                continue;
            }

            if (best is null || enemy.Id < best.Id)
            {
                best = enemy;
            }
        }

        return best;
    }

    private static Direction? FindBestEmptyDirection(
        EntitySnapshot entity,
        int targetX,
        int targetY,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupied)
    {
        Direction? bestDir = null;
        int bestDist = int.MaxValue;

        foreach (var dir in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
            if (!IsEmptyInBounds(nx, ny, snapshot, occupied))
            {
                continue;
            }

            var dist = ManhattanDistance(nx, ny, targetX, targetY);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestDir = dir;
            }
        }

        return bestDir;
    }
}
