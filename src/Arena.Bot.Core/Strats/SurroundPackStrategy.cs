using Arena.Bot.Core;
using Arena.Contracts;

public sealed class SurroundPackStrategy : IEntityStrategy
{
    private const int EnemyDistanceWeight = 8;
    private const int ShockwaveStealRadius = 3;

    private static readonly Direction[] CardinalOrder =
    [
        Direction.Up,
        Direction.Down,
        Direction.Left,
        Direction.Right
    ];

    private static readonly (int Dx, int Dy)[] DistanceTwoOffsets =
    [
        (0, -2),
        (-1, -1),
        (1, -1),
        (-2, 0),
        (2, 0),
        (-1, 1),
        (1, 1),
        (0, 2)
    ];

    private readonly int _maxBotsPerTarget;

    public SurroundPackStrategy(int maxBotsPerTarget = 4)
    {
        _maxBotsPerTarget = Math.Max(1, maxBotsPerTarget);
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var livingEnemies = context.EnemyEntities
            .Where(e => e.IsAlive)
            .ToList();

        if (!entity.IsAlive || livingEnemies.Count == 0)
        {
            return new SkipDecision(entity.Id);
        }

        var packBots = context.OwnedEntities
            .Where(e => e.IsAlive)
            .OrderBy(e => e.Id)
            .ToList();

        if (packBots.All(b => b.Id != entity.Id))
        {
            packBots.Add(entity);
            packBots.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        var occupiedTiles = context.Snapshot.Entities
            .Where(e => e.IsAlive)
            .Select(e => (e.X, e.Y))
            .ToHashSet();

        // Score every living enemy deterministically and rank ascending by (score, enemy.Id).
        var rankedEnemies = livingEnemies
            .Select(enemy => new
            {
                Enemy = enemy,
                Score = enemy.Health + EnemyDistanceWeight * packBots.Min(b => Manhattan(b.X, b.Y, enemy.X, enemy.Y))
            })
            .OrderBy(x => x.Score)
            .ThenBy(x => x.Enemy.Id)
            .Select(x => x.Enemy)
            .ToList();

        // Deterministically assign pack bots (ascending Id) to targets, up to _maxBotsPerTarget per target.
        var groups = new Dictionary<int, List<EntitySnapshot>>();
        var botTarget = new Dictionary<int, EntitySnapshot>(packBots.Count);

        for (int i = 0; i < packBots.Count; i++)
        {
            var bot = packBots[i];
            var assignedEnemy = rankedEnemies[(i / _maxBotsPerTarget) % rankedEnemies.Count];
            botTarget[bot.Id] = assignedEnemy;

            if (!groups.TryGetValue(assignedEnemy.Id, out var group))
            {
                group = [];
                groups[assignedEnemy.Id] = group;
            }

            group.Add(bot);
        }

        var target = botTarget[entity.Id];
        var targetGroup = groups[target.Id];
        var assignedSlot = AssignSlotsForGroup(target, targetGroup, context.Snapshot, occupiedTiles)[entity.Id];

        var entityPosition = new Position(entity.X, entity.Y);

        // 1. If adjacent to assigned target enemy, attack immediately.
        if (Manhattan(entity.X, entity.Y, target.X, target.Y) == 1)
        {
            return new AttackDecision(
                entity.Id,
                DirectionExtensions.GetDirectionTowards(entityPosition, new Position(target.X, target.Y)));
        }

        bool atAssignedSlot = entity.X == assignedSlot.X && entity.Y == assignedSlot.Y;
        Direction? moveTowardSlot = atAssignedSlot
            ? null
            : TryChooseMoveDirection(entity.X, entity.Y, assignedSlot.X, assignedSlot.Y, context.Snapshot, occupiedTiles);

        // 2. If adjacent to another living enemy AND (blocked from reaching our slot OR holding WhirlwindBlade), attack it.
        var adjacentOtherEnemy = livingEnemies
            .Where(e => e.Id != target.Id && Manhattan(entity.X, entity.Y, e.X, e.Y) == 1)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        bool holdsWhirlwind = entity.Buff is { Type: PowerUpType.WhirlwindBlade, TicksRemaining: > 0 };
        bool blockedFromSlot = !atAssignedSlot && moveTowardSlot is null;

        if (adjacentOtherEnemy is not null && (blockedFromSlot || holdsWhirlwind))
        {
            return new AttackDecision(
                entity.Id,
                DirectionExtensions.GetDirectionTowards(entityPosition, new Position(adjacentOtherEnemy.X, adjacentOtherEnemy.Y)));
        }

        // 3. Power-up hook (Phase 6.1): steal a ready ShockwaveCore within Manhattan dist <= 3.
        var shockwaveMove = TryGetShockwaveStealMove(entity, packBots, context.Snapshot, occupiedTiles);
        if (shockwaveMove is not null)
        {
            return new MoveDecision(entity.Id, shockwaveMove.Value);
        }

        // 4. Move toward assigned cardinal slot, or skip if already on slot / fully blocked.
        if (moveTowardSlot is not null)
        {
            return new MoveDecision(entity.Id, moveTowardSlot.Value);
        }

        return new SkipDecision(entity.Id);
    }

    private static Dictionary<int, (int X, int Y)> AssignSlotsForGroup(
        EntitySnapshot target,
        List<EntitySnapshot> group,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupiedTiles)
    {
        var cardinalSlots = new List<(int X, int Y)>(CardinalOrder.Length);
        foreach (var direction in CardinalOrder)
        {
            var coords = DirectionExtensions.GetDestinationCoords(target.X, target.Y, direction);
            if (IsInBounds(coords.X, coords.Y, snapshot))
            {
                cardinalSlots.Add(coords);
            }
        }

        var assignedCoords = new HashSet<(int X, int Y)>();
        var result = new Dictionary<int, (int X, int Y)>(group.Count);

        // Group is already sorted in ascending bot.Id order.
        foreach (var bot in group)
        {
            (int X, int Y)? chosen = null;
            int bestDistance = int.MaxValue;

            // Prefer closest unassigned valid cardinal slot, tie-breaking by fixed CardinalOrder.
            foreach (var slot in cardinalSlots)
            {
                if (assignedCoords.Contains(slot))
                {
                    continue;
                }

                int dist = Manhattan(bot.X, bot.Y, slot.X, slot.Y);
                if (dist < bestDistance)
                {
                    bestDistance = dist;
                    chosen = slot;
                }
            }

            // Overflow fallback (e.g. corner target or > 4 bots): closest unassigned open distance-2 slot.
            if (chosen is null)
            {
                foreach (var (dx, dy) in DistanceTwoOffsets)
                {
                    int nx = target.X + dx;
                    int ny = target.Y + dy;
                    var candidate = (nx, ny);

                    if (!IsInBounds(nx, ny, snapshot) || assignedCoords.Contains(candidate))
                    {
                        continue;
                    }

                    bool isOpenOrSelf = !occupiedTiles.Contains(candidate) || (nx == bot.X && ny == bot.Y);
                    if (!isOpenOrSelf)
                    {
                        continue;
                    }

                    int dist = Manhattan(bot.X, bot.Y, nx, ny);
                    if (dist < bestDistance)
                    {
                        bestDistance = dist;
                        chosen = candidate;
                    }
                }
            }

            var finalSlot = chosen ?? (target.X, target.Y);
            assignedCoords.Add(finalSlot);
            result[bot.Id] = finalSlot;
        }

        return result;
    }

    private static Direction? TryGetShockwaveStealMove(
        EntitySnapshot entity,
        List<EntitySnapshot> packBots,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupiedTiles)
    {
        var readyCores = snapshot.PowerUps
            .Where(p => p.Type == PowerUpType.ShockwaveCore && p.ArmingTicksRemaining == 0)
            .Where(p => IsInBounds(p.X, p.Y, snapshot))
            .Select(p => new { PowerUp = p, Dist = Manhattan(entity.X, entity.Y, p.X, p.Y) })
            .Where(x => x.Dist > 0 && x.Dist <= ShockwaveStealRadius)
            .OrderBy(x => x.Dist)
            .ThenBy(x => x.PowerUp.Id);

        foreach (var candidate in readyCores)
        {
            var powerUp = candidate.PowerUp;

            // Deterministically send only the closest pack bot (tie-break by lowest Id) for each core.
            bool isDesignatedStealer = packBots.All(other =>
            {
                if (other.Id == entity.Id)
                {
                    return true;
                }

                int otherDist = Manhattan(other.X, other.Y, powerUp.X, powerUp.Y);
                return otherDist > candidate.Dist || (otherDist == candidate.Dist && other.Id > entity.Id);
            });

            if (!isDesignatedStealer)
            {
                continue;
            }

            var move = TryChooseMoveDirection(entity.X, entity.Y, powerUp.X, powerUp.Y, snapshot, occupiedTiles);
            if (move is not null)
            {
                return move;
            }
        }

        return null;
    }

    private static Direction? TryChooseMoveDirection(
        int fromX,
        int fromY,
        int toX,
        int toY,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupiedTiles)
    {
        int dx = toX - fromX;
        int dy = toY - fromY;

        if (dx == 0 && dy == 0)
        {
            return null;
        }

        Direction? horizontal = dx > 0 ? Direction.Right : dx < 0 ? Direction.Left : null;
        Direction? vertical = dy > 0 ? Direction.Down : dy < 0 ? Direction.Up : null;

        // Try primary axis first (larger delta, X wins ties), then alternate axis.
        Direction? first;
        Direction? second;
        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            first = horizontal;
            second = vertical;
        }
        else
        {
            first = vertical;
            second = horizontal;
        }

        if (first is not null && IsWalkable(fromX, fromY, first.Value, snapshot, occupiedTiles))
        {
            return first.Value;
        }

        if (second is not null && IsWalkable(fromX, fromY, second.Value, snapshot, occupiedTiles))
        {
            return second.Value;
        }

        return null;
    }

    private static bool IsWalkable(
        int fromX,
        int fromY,
        Direction direction,
        GridSnapshot snapshot,
        HashSet<(int X, int Y)> occupiedTiles)
    {
        var (nx, ny) = DirectionExtensions.GetDestinationCoords(fromX, fromY, direction);
        return IsInBounds(nx, ny, snapshot) && !occupiedTiles.Contains((nx, ny));
    }

    private static bool IsInBounds(int x, int y, GridSnapshot snapshot) =>
        x >= 0 && x < snapshot.Width && y >= 0 && y < snapshot.Height;

    private static int Manhattan(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) + Math.Abs(y1 - y2);
}
