using Arena.Bot.Core;
using Arena.Contracts;

public sealed class LowHpFinisherStrategy : IEntityStrategy
{
    private const int HealthyHpThreshold = 70;
    private const int MinFinishHp = 30;
    private const int ShockwaveSeekDistance = 3;
    private const int RecentHitWindowTicks = 20;

    private static readonly Direction[] AllDirections =
    [
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    ];

    private readonly int _maxHoverHp;

    private int? _lastMatchId;
    private int _lastTick = -1;
    private int? _lastHitEnemyId;
    private int _lastBrawlTick = -1;

    public LowHpFinisherStrategy(int maxHoverHp = 40)
    {
        _maxHoverHp = maxHoverHp;
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var snapshot = context.Snapshot;
        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        UpdateState(snapshot, context.Events, livingEnemies);

        if (livingEnemies.Count == 0)
        {
            return new SkipDecision(entity.Id);
        }

        var entityPosition = new Position(entity.X, entity.Y);
        var finishHp = Math.Max(entity.AttackPower, MinFinishHp);
        var occupiedTiles = BuildOccupiedTiles(snapshot);

        // Priority 1: Ready ShockwaveCore hook to finish weakened brawls.
        var shockwaveDecision = TrySeekShockwaveCore(entity, snapshot, livingEnemies, occupiedTiles, finishHp);
        if (shockwaveDecision is not null)
        {
            return shockwaveDecision;
        }

        // Priority 2: Execute adjacent low-HP non-reflect target.
        var executeDecision = TryExecuteLowHpTarget(entity, entityPosition, livingEnemies, finishHp);
        if (executeDecision is not null)
        {
            return executeDecision;
        }

        // Priority 3: Avoid healthy / above-threshold adjacent enemies.
        var hasAboveFinishNeighbor = livingEnemies.Any(e =>
            ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1 && e.Health > finishHp);
        if (hasAboveFinishNeighbor)
        {
            var escapeDir = FindBestEscapeDirection(entity, snapshot, livingEnemies, occupiedTiles, finishHp);
            return escapeDir.HasValue
                ? new MoveDecision(entity.Id, escapeDir.Value)
                : new SkipDecision(entity.Id);
        }

        // Priority 4: Hover near damaged enemies or recent active fights.
        var target = SelectTarget(entity, snapshot, livingEnemies);
        if (target is null)
        {
            return new SkipDecision(entity.Id);
        }

        var dist = ManhattanDistance(entity.X, entity.Y, target.X, target.Y);

        if (dist >= 2 && dist <= 3)
        {
            if (dist == 2 &&
                target.Health <= _maxHoverHp &&
                target.Health <= entity.AttackPower &&
                !IsReflectShielded(target))
            {
                var stepInDir = FindSafeStepTowards(entity, target.X, target.Y, snapshot, livingEnemies, occupiedTiles, requireSafeFromHealthy: true);
                if (stepInDir.HasValue)
                {
                    return new MoveDecision(entity.Id, stepInDir.Value);
                }
            }

            return new SkipDecision(entity.Id);
        }

        if (dist > 3)
        {
            var approachDir = FindSafeStepTowards(entity, target.X, target.Y, snapshot, livingEnemies, occupiedTiles, requireSafeFromHealthy: false);
            return approachDir.HasValue
                ? new MoveDecision(entity.Id, approachDir.Value)
                : new SkipDecision(entity.Id);
        }

        // dist == 1 (e.g., reflect-shielded enemy within finish threshold).
        var retreatDir = FindStepBackToDistanceTwo(entity, target, snapshot, livingEnemies, occupiedTiles);
        return retreatDir.HasValue
            ? new MoveDecision(entity.Id, retreatDir.Value)
            : new SkipDecision(entity.Id);
    }

    private void UpdateState(
        GridSnapshot snapshot,
        IReadOnlyList<Event> events,
        IReadOnlyList<EntitySnapshot> livingEnemies)
    {
        var lastResetIndex = -1;
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i] is MatchStarted or MatchEnded)
            {
                lastResetIndex = i;
            }
        }

        if (lastResetIndex >= 0 ||
            (_lastMatchId.HasValue && _lastMatchId.Value != snapshot.MatchId) ||
            snapshot.Tick < _lastTick)
        {
            _lastHitEnemyId = null;
            _lastBrawlTick = -1;
        }

        _lastMatchId = snapshot.MatchId;
        _lastTick = snapshot.Tick;

        if (_lastBrawlTick >= 0 && snapshot.Tick - _lastBrawlTick > RecentHitWindowTicks)
        {
            _lastHitEnemyId = null;
            _lastBrawlTick = -1;
        }

        var livingById = new Dictionary<int, EntitySnapshot>(livingEnemies.Count);
        foreach (var enemy in livingEnemies)
        {
            livingById[enemy.Id] = enemy;
        }

        for (var i = lastResetIndex + 1; i < events.Count; i++)
        {
            if (events[i] is not EntityHitEvent hit)
            {
                continue;
            }

            if (!livingById.TryGetValue(hit.VictimId, out var victim))
            {
                continue;
            }

            if (snapshot.Tick - hit.Tick > RecentHitWindowTicks)
            {
                continue;
            }

            if (hit.Tick >= _lastBrawlTick)
            {
                _lastHitEnemyId = victim.Id;
                _lastBrawlTick = hit.Tick;
            }
        }

        if (_lastHitEnemyId.HasValue && !livingById.ContainsKey(_lastHitEnemyId.Value))
        {
            _lastHitEnemyId = null;
            _lastBrawlTick = -1;
        }
    }

    private BotDecision? TrySeekShockwaveCore(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies,
        HashSet<(int X, int Y)> occupiedTiles,
        int finishHp)
    {
        var weakenedThreshold = Math.Max(finishHp, Math.Max(_maxHoverHp, GameRules.ShockwaveDamage));

        PowerUpSnapshot? bestCore = null;
        var bestKillableCount = 0;
        var bestWeakenedCount = 0;
        var bestCloseWeakenedCount = 0;
        var bestDistance = int.MaxValue;

        foreach (var powerUp in snapshot.PowerUps)
        {
            if (powerUp.Type != PowerUpType.ShockwaveCore || powerUp.ArmingTicksRemaining != 0)
            {
                continue;
            }

            var dist = ManhattanDistance(entity.X, entity.Y, powerUp.X, powerUp.Y);
            if (dist == 0 || dist > ShockwaveSeekDistance)
            {
                continue;
            }

            var killableCount = 0;
            var weakenedCount = 0;
            var closeWeakenedCount = 0;

            foreach (var enemy in livingEnemies)
            {
                var chebyshev = ChebyshevDistance(enemy.X, enemy.Y, powerUp.X, powerUp.Y);
                if (chebyshev <= GameRules.ShockwaveRadius)
                {
                    if (enemy.Health <= GameRules.ShockwaveDamage)
                    {
                        killableCount++;
                    }

                    if (enemy.Health <= weakenedThreshold)
                    {
                        weakenedCount++;
                    }
                }

                if (chebyshev <= 1 && enemy.Health < GameRules.MaxHealth)
                {
                    closeWeakenedCount++;
                }
            }

            if (weakenedCount == 0 && closeWeakenedCount == 0)
            {
                continue;
            }

            var isBetter =
                killableCount > bestKillableCount ||
                (killableCount == bestKillableCount && weakenedCount > bestWeakenedCount) ||
                (killableCount == bestKillableCount && weakenedCount == bestWeakenedCount && closeWeakenedCount > bestCloseWeakenedCount) ||
                (killableCount == bestKillableCount && weakenedCount == bestWeakenedCount && closeWeakenedCount == bestCloseWeakenedCount && dist < bestDistance);

            if (isBetter)
            {
                bestCore = powerUp;
                bestKillableCount = killableCount;
                bestWeakenedCount = weakenedCount;
                bestCloseWeakenedCount = closeWeakenedCount;
                bestDistance = dist;
            }
        }

        if (bestCore is null)
        {
            return null;
        }

        var moveDir = FindSafeStepTowards(
            entity,
            bestCore.X,
            bestCore.Y,
            snapshot,
            livingEnemies,
            occupiedTiles,
            requireSafeFromHealthy: false);

        return moveDir.HasValue ? new MoveDecision(entity.Id, moveDir.Value) : null;
    }

    private static BotDecision? TryExecuteLowHpTarget(
        EntitySnapshot entity,
        Position entityPosition,
        IReadOnlyList<EntitySnapshot> livingEnemies,
        int finishHp)
    {
        if (entity.Buff?.Type == PowerUpType.WhirlwindBlade)
        {
            var whirlwindTarget = livingEnemies
                .Where(e =>
                    !IsReflectShielded(e) &&
                    e.Health <= finishHp &&
                    ChebyshevDistance(entity.X, entity.Y, e.X, e.Y) == 1)
                .OrderBy(e => e.Health)
                .ThenBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
                .ThenBy(e => e.Id)
                .FirstOrDefault();

            if (whirlwindTarget is not null)
            {
                var dir = GetSafeAttackDirection(entity, entityPosition, whirlwindTarget, livingEnemies);
                return new AttackDecision(entity.Id, dir);
            }
        }

        var adjacentTarget = livingEnemies
            .Where(e =>
                !IsReflectShielded(e) &&
                e.Health <= finishHp &&
                ManhattanDistance(entity.X, entity.Y, e.X, e.Y) == 1)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (adjacentTarget is null)
        {
            return null;
        }

        var attackDir = DirectionExtensions.GetDirectionTowards(
            entityPosition,
            new Position(adjacentTarget.X, adjacentTarget.Y));
        return new AttackDecision(entity.Id, attackDir);
    }

    private static Direction GetSafeAttackDirection(
        EntitySnapshot entity,
        Position entityPosition,
        EntitySnapshot target,
        IReadOnlyList<EntitySnapshot> livingEnemies)
    {
        var preferred = DirectionExtensions.GetDirectionTowards(
            entityPosition,
            new Position(target.X, target.Y));

        var (px, py) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, preferred);
        if (!livingEnemies.Any(e => IsReflectShielded(e) && e.X == px && e.Y == py))
        {
            return preferred;
        }

        foreach (var dir in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
            if (!livingEnemies.Any(e => IsReflectShielded(e) && e.X == nx && e.Y == ny))
            {
                return dir;
            }
        }

        return preferred;
    }

    private Direction? FindBestEscapeDirection(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies,
        HashSet<(int X, int Y)> occupiedTiles,
        int finishHp)
    {
        var healthyEnemies = livingEnemies.Where(e => e.Health >= HealthyHpThreshold).ToList();
        var aboveFinishEnemies = livingEnemies.Where(e => e.Health > finishHp).ToList();
        var damagedEnemies = livingEnemies.Where(e => e.Health <= _maxHoverHp).ToList();

        Direction? bestDir = null;
        var bestAdjHealthy = int.MaxValue;
        var bestAdjAboveFinish = int.MaxValue;
        var bestInHoverRange = false;
        var bestMinHealthyDist = int.MinValue;
        var bestHoverPenalty = int.MaxValue;
        var bestMinAboveFinishDist = int.MinValue;

        foreach (var dir in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
            if (!IsInBounds(nx, ny, snapshot) || occupiedTiles.Contains((nx, ny)))
            {
                continue;
            }

            var adjHealthy = healthyEnemies.Count(e => ManhattanDistance(nx, ny, e.X, e.Y) == 1);
            var adjAboveFinish = aboveFinishEnemies.Count(e => ManhattanDistance(nx, ny, e.X, e.Y) == 1);
            var minHealthyDist = healthyEnemies.Count > 0
                ? healthyEnemies.Min(e => ManhattanDistance(nx, ny, e.X, e.Y))
                : int.MaxValue;
            var minAboveFinishDist = aboveFinishEnemies.Count > 0
                ? aboveFinishEnemies.Min(e => ManhattanDistance(nx, ny, e.X, e.Y))
                : int.MaxValue;

            var inHoverRange = false;
            var hoverPenalty = int.MaxValue;
            if (damagedEnemies.Count > 0)
            {
                var minDamagedDist = damagedEnemies.Min(e => ManhattanDistance(nx, ny, e.X, e.Y));
                inHoverRange = minDamagedDist is >= 2 and <= 3;
                hoverPenalty = minDamagedDist < 2
                    ? 2 - minDamagedDist
                    : minDamagedDist > 3
                        ? minDamagedDist - 3
                        : 0;
            }

            var isBetter =
                bestDir is null ||
                adjHealthy < bestAdjHealthy ||
                (adjHealthy == bestAdjHealthy && adjAboveFinish < bestAdjAboveFinish) ||
                (adjHealthy == bestAdjHealthy && adjAboveFinish == bestAdjAboveFinish && inHoverRange && !bestInHoverRange) ||
                (adjHealthy == bestAdjHealthy && adjAboveFinish == bestAdjAboveFinish && inHoverRange == bestInHoverRange && minHealthyDist > bestMinHealthyDist) ||
                (adjHealthy == bestAdjHealthy && adjAboveFinish == bestAdjAboveFinish && inHoverRange == bestInHoverRange && minHealthyDist == bestMinHealthyDist && hoverPenalty < bestHoverPenalty) ||
                (adjHealthy == bestAdjHealthy && adjAboveFinish == bestAdjAboveFinish && inHoverRange == bestInHoverRange && minHealthyDist == bestMinHealthyDist && hoverPenalty == bestHoverPenalty && minAboveFinishDist > bestMinAboveFinishDist);

            if (isBetter)
            {
                bestDir = dir;
                bestAdjHealthy = adjHealthy;
                bestAdjAboveFinish = adjAboveFinish;
                bestInHoverRange = inHoverRange;
                bestMinHealthyDist = minHealthyDist;
                bestHoverPenalty = hoverPenalty;
                bestMinAboveFinishDist = minAboveFinishDist;
            }
        }

        return bestDir;
    }

    private EntitySnapshot? SelectTarget(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies)
    {
        var lowHpTarget = livingEnemies
            .Where(e => e.Health <= _maxHoverHp)
            .OrderBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (lowHpTarget is not null)
        {
            return lowHpTarget;
        }

        if (_lastHitEnemyId.HasValue && snapshot.Tick - _lastBrawlTick <= RecentHitWindowTicks)
        {
            var recentHitTarget = livingEnemies.FirstOrDefault(e => e.Id == _lastHitEnemyId.Value);
            if (recentHitTarget is not null)
            {
                return recentHitTarget;
            }
        }

        var damagedTarget = livingEnemies
            .Where(e => e.Health < GameRules.MaxHealth)
            .OrderBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (damagedTarget is not null)
        {
            return damagedTarget;
        }

        return livingEnemies
            .OrderBy(e => ManhattanDistance(entity.X, entity.Y, e.X, e.Y))
            .ThenBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();
    }

    private static Direction? FindSafeStepTowards(
        EntitySnapshot entity,
        int targetX,
        int targetY,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies,
        HashSet<(int X, int Y)> occupiedTiles,
        bool requireSafeFromHealthy)
    {
        var currentDist = ManhattanDistance(entity.X, entity.Y, targetX, targetY);

        Direction? bestDir = null;
        var bestAdjHealthy = int.MaxValue;
        var bestAdjReflect = int.MaxValue;
        var bestNewDist = int.MaxValue;

        foreach (var dir in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
            if (!IsInBounds(nx, ny, snapshot) || occupiedTiles.Contains((nx, ny)))
            {
                continue;
            }

            var newDist = ManhattanDistance(nx, ny, targetX, targetY);
            if (newDist >= currentDist)
            {
                continue;
            }

            var adjHealthy = livingEnemies.Count(e =>
                e.Health >= HealthyHpThreshold &&
                ManhattanDistance(nx, ny, e.X, e.Y) == 1);
            if (requireSafeFromHealthy && adjHealthy > 0)
            {
                continue;
            }

            var adjReflect = livingEnemies.Count(e =>
                IsReflectShielded(e) &&
                ManhattanDistance(nx, ny, e.X, e.Y) == 1);

            var isBetter =
                bestDir is null ||
                adjHealthy < bestAdjHealthy ||
                (adjHealthy == bestAdjHealthy && adjReflect < bestAdjReflect) ||
                (adjHealthy == bestAdjHealthy && adjReflect == bestAdjReflect && newDist < bestNewDist);

            if (isBetter)
            {
                bestDir = dir;
                bestAdjHealthy = adjHealthy;
                bestAdjReflect = adjReflect;
                bestNewDist = newDist;
            }
        }

        return bestDir;
    }

    private static Direction? FindStepBackToDistanceTwo(
        EntitySnapshot entity,
        EntitySnapshot target,
        GridSnapshot snapshot,
        IReadOnlyList<EntitySnapshot> livingEnemies,
        HashSet<(int X, int Y)> occupiedTiles)
    {
        Direction? bestDir = null;
        var bestIsDistTwo = false;
        var bestAdjHealthy = int.MaxValue;
        var bestAdjReflect = int.MaxValue;
        var bestMinHealthyDist = int.MinValue;

        foreach (var dir in AllDirections)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, dir);
            if (!IsInBounds(nx, ny, snapshot) || occupiedTiles.Contains((nx, ny)))
            {
                continue;
            }

            var newDist = ManhattanDistance(nx, ny, target.X, target.Y);
            if (newDist <= 1)
            {
                continue;
            }

            var isDistTwo = newDist == 2;
            var adjHealthy = livingEnemies.Count(e =>
                e.Health >= HealthyHpThreshold &&
                ManhattanDistance(nx, ny, e.X, e.Y) == 1);
            var adjReflect = livingEnemies.Count(e =>
                IsReflectShielded(e) &&
                ManhattanDistance(nx, ny, e.X, e.Y) == 1);
            var minHealthyDist = livingEnemies
                .Where(e => e.Health >= HealthyHpThreshold)
                .Select(e => ManhattanDistance(nx, ny, e.X, e.Y))
                .DefaultIfEmpty(int.MaxValue)
                .Min();

            var isBetter =
                bestDir is null ||
                (isDistTwo && !bestIsDistTwo) ||
                (isDistTwo == bestIsDistTwo && adjHealthy < bestAdjHealthy) ||
                (isDistTwo == bestIsDistTwo && adjHealthy == bestAdjHealthy && adjReflect < bestAdjReflect) ||
                (isDistTwo == bestIsDistTwo && adjHealthy == bestAdjHealthy && adjReflect == bestAdjReflect && minHealthyDist > bestMinHealthyDist);

            if (isBetter)
            {
                bestDir = dir;
                bestIsDistTwo = isDistTwo;
                bestAdjHealthy = adjHealthy;
                bestAdjReflect = adjReflect;
                bestMinHealthyDist = minHealthyDist;
            }
        }

        return bestDir;
    }

    private static HashSet<(int X, int Y)> BuildOccupiedTiles(GridSnapshot snapshot)
    {
        var occupied = new HashSet<(int X, int Y)>();
        foreach (var entity in snapshot.Entities)
        {
            if (entity.IsAlive)
            {
                occupied.Add((entity.X, entity.Y));
            }
        }

        return occupied;
    }

    private static bool IsReflectShielded(EntitySnapshot entity) =>
        entity.Buff?.Type == PowerUpType.ReflectShield;

    private static bool IsInBounds(int x, int y, GridSnapshot snapshot) =>
        x >= 0 && x < snapshot.Width && y >= 0 && y < snapshot.Height;

    private static int ManhattanDistance(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) + Math.Abs(y1 - y2);

    private static int ChebyshevDistance(int x1, int y1, int x2, int y2) =>
        Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));
}
