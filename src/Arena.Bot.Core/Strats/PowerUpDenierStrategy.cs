using Arena.Bot.Core;
using Arena.Contracts;

public sealed class PowerUpDenierStrategy : IEntityStrategy
{
    private readonly bool _denyOverSelfBuff;

    public PowerUpDenierStrategy(bool denyOverSelfBuff = true)
    {
        _denyOverSelfBuff = denyOverSelfBuff;
    }

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        var snapshot = context.Snapshot;
        var target = SelectTargetPickup(entity, snapshot);

        if (target is not null)
        {
            var distToPickup = Manhattan(entity.X, entity.Y, target.X, target.Y);

            // Prioritize stepping onto a ready (or arming-on-arrival) pickup over fighting.
            if (distToPickup == 1 && target.ArmingTicksRemaining <= 1)
            {
                if (!IsOccupiedByLiving(snapshot, target.X, target.Y))
                {
                    var pickupDirection = DirectionExtensions.GetDirectionTowards(
                        new Position(entity.X, entity.Y),
                        new Position(target.X, target.Y));
                    return new MoveDecision(entity.Id, pickupDirection);
                }
            }

            // Hold position next to an arming pickup while waiting for it to arm; take drive-by attacks if available.
            if (distToPickup == 1 && target.ArmingTicksRemaining > 1)
            {
                return TryDriveByAttack(entity, context) ?? new SkipDecision(entity.Id);
            }

            // Take a drive-by attack on an adjacent living enemy when not immediately stepping onto a ready pickup.
            var driveBy = TryDriveByAttack(entity, context);
            if (driveBy is not null)
            {
                return driveBy;
            }

            if (distToPickup == 0)
            {
                return new SkipDecision(entity.Id);
            }

            var moveTowardPickup = TryChooseMoveTowards(entity, snapshot, target.X, target.Y);
            return moveTowardPickup is not null
                ? new MoveDecision(entity.Id, moveTowardPickup.Value)
                : new SkipDecision(entity.Id);
        }

        // No eligible pickups: still take drive-by attacks when adjacent to an enemy.
        var adjacentAttack = TryDriveByAttack(entity, context);
        if (adjacentAttack is not null)
        {
            return adjacentAttack;
        }

        // Idle patrol in the central 16×16 zone where high-tier buffs spawn.
        var patrolMove = ChooseCentralZonePatrolMove(entity, snapshot);
        return patrolMove is not null
            ? new MoveDecision(entity.Id, patrolMove.Value)
            : new SkipDecision(entity.Id);
    }

    private PowerUpSnapshot? SelectTargetPickup(EntitySnapshot entity, GridSnapshot snapshot)
    {
        var eligible = snapshot.PowerUps
            .Where(p => IsEligiblePickup(entity, p))
            .ToList();

        if (eligible.Count == 0)
        {
            return null;
        }

        // Prefer ready pickups or arming pickups that will be ready by the time we arrive.
        var readyOrArrivable = eligible
            .Where(p => p.ArmingTicksRemaining == 0 ||
                        Manhattan(entity.X, entity.Y, p.X, p.Y) >= p.ArmingTicksRemaining)
            .OrderBy(p => Manhattan(entity.X, entity.Y, p.X, p.Y))
            .ThenBy(p => p.TicksRemaining)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

        if (readyOrArrivable is not null)
        {
            return readyOrArrivable;
        }

        // Fall back to the closest arming pickup so we can position beside it and wait.
        return eligible
            .OrderBy(p => Manhattan(entity.X, entity.Y, p.X, p.Y))
            .ThenBy(p => p.ArmingTicksRemaining)
            .ThenBy(p => p.TicksRemaining)
            .ThenBy(p => p.Id)
            .First();
    }

    private bool IsEligiblePickup(EntitySnapshot entity, PowerUpSnapshot powerUp)
    {
        if (!_denyOverSelfBuff && entity.Buff is { } activeBuff)
        {
            if (powerUp.Type.IsTimedBuff() && powerUp.Type != activeBuff.Type)
            {
                return false;
            }
        }

        return true;
    }

    private BotDecision? TryDriveByAttack(EntitySnapshot entity, EntityContext context)
    {
        var isCriticallyLow = entity.Health <= entity.AttackPower;

        var adjacentEnemy = context.EnemyEntities
            .Where(e => e.IsAlive && Manhattan(entity.X, entity.Y, e.X, e.Y) == 1)
            .Where(e => !isCriticallyLow || e.Buff?.Type != PowerUpType.ReflectShield)
            .OrderBy(e => e.Health)
            .ThenBy(e => e.Id)
            .FirstOrDefault();

        if (adjacentEnemy is null)
        {
            return null;
        }

        var attackDirection = DirectionExtensions.GetDirectionTowards(
            new Position(entity.X, entity.Y),
            new Position(adjacentEnemy.X, adjacentEnemy.Y));

        return new AttackDecision(entity.Id, attackDirection);
    }

    private Direction? TryChooseMoveTowards(
        EntitySnapshot entity,
        GridSnapshot snapshot,
        int targetX,
        int targetY)
    {
        var dx = targetX - entity.X;
        var dy = targetY - entity.Y;

        if (dx == 0 && dy == 0)
        {
            return null;
        }

        Direction? horizontal = dx > 0 ? Direction.Right : dx < 0 ? Direction.Left : null;
        Direction? vertical = dy > 0 ? Direction.Down : dy < 0 ? Direction.Up : null;

        var candidates = new List<Direction>(4);

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            if (horizontal is not null) candidates.Add(horizontal.Value);
            if (vertical is not null) candidates.Add(vertical.Value);
        }
        else
        {
            if (vertical is not null) candidates.Add(vertical.Value);
            if (horizontal is not null) candidates.Add(horizontal.Value);
        }

        // Add remaining directions as obstacle detours only if direct axes are blocked.
        AddIfMissing(candidates, Direction.Up);
        AddIfMissing(candidates, Direction.Down);
        AddIfMissing(candidates, Direction.Left);
        AddIfMissing(candidates, Direction.Right);

        foreach (var direction in candidates)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (CanStepOnto(entity, snapshot, nx, ny))
            {
                return direction;
            }
        }

        return null;
    }

    private Direction? ChooseCentralZonePatrolMove(EntitySnapshot entity, GridSnapshot snapshot)
    {
        if (snapshot.Width <= 0 || snapshot.Height <= 0)
        {
            return null;
        }

        var minX = Math.Clamp(GameRules.CentralZoneMin, 0, snapshot.Width - 1);
        var maxX = Math.Clamp(GameRules.CentralZoneMax, minX, snapshot.Width - 1);
        var minY = Math.Clamp(GameRules.CentralZoneMin, 0, snapshot.Height - 1);
        var maxY = Math.Clamp(GameRules.CentralZoneMax, minY, snapshot.Height - 1);

        var isInsideCentralZone =
            entity.X >= minX && entity.X <= maxX &&
            entity.Y >= minY && entity.Y <= maxY;

        if (!isInsideCentralZone)
        {
            var centerX = (minX + maxX) / 2;
            var centerY = (minY + maxY) / 2;
            return TryChooseMoveTowards(entity, snapshot, centerX, centerY);
        }

        var preferred = GetClockwisePatrolDirection(entity.X, entity.Y, minX, maxX, minY, maxY);
        var rotation = GetClockwiseOrder(preferred);

        // First prefer moves that keep us inside the central zone.
        foreach (var direction in rotation)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (nx >= minX && nx <= maxX && ny >= minY && ny <= maxY &&
                CanStepOnto(entity, snapshot, nx, ny))
            {
                return direction;
            }
        }

        foreach (var direction in rotation)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, direction);
            if (CanStepOnto(entity, snapshot, nx, ny))
            {
                return direction;
            }
        }

        return null;
    }

    private static Direction GetClockwisePatrolDirection(
        int x,
        int y,
        int minX,
        int maxX,
        int minY,
        int maxY)
    {
        var dLeft = x - minX;
        var dRight = maxX - x;
        var dTop = y - minY;
        var dBottom = maxY - y;
        var ring = Math.Min(Math.Min(dLeft, dRight), Math.Min(dTop, dBottom));

        if (dTop == ring && dRight > ring)
        {
            return Direction.Right;
        }

        if (dRight == ring && dBottom > ring)
        {
            return Direction.Down;
        }

        if (dBottom == ring && dLeft > ring)
        {
            return Direction.Left;
        }

        if (dLeft == ring && dTop > ring)
        {
            return Direction.Up;
        }

        return Direction.Right;
    }

    private static Direction[] GetClockwiseOrder(Direction start) => start switch
    {
        Direction.Up => [Direction.Up, Direction.Right, Direction.Down, Direction.Left],
        Direction.Right => [Direction.Right, Direction.Down, Direction.Left, Direction.Up],
        Direction.Down => [Direction.Down, Direction.Left, Direction.Up, Direction.Right],
        Direction.Left => [Direction.Left, Direction.Up, Direction.Right, Direction.Down],
        _ => [Direction.Right, Direction.Down, Direction.Left, Direction.Up]
    };

    private bool CanStepOnto(EntitySnapshot entity, GridSnapshot snapshot, int x, int y)
    {
        if (x < 0 || x >= snapshot.Width || y < 0 || y >= snapshot.Height)
        {
            return false;
        }

        if (IsOccupiedByLiving(snapshot, x, y))
        {
            return false;
        }

        if (!_denyOverSelfBuff && entity.Buff is { } activeBuff)
        {
            var hasUnwantedBuff = snapshot.PowerUps.Any(p =>
                p.X == x &&
                p.Y == y &&
                p.Type.IsTimedBuff() &&
                p.Type != activeBuff.Type);

            if (hasUnwantedBuff)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsOccupiedByLiving(GridSnapshot snapshot, int x, int y) =>
        snapshot.Entities.Any(e => e.IsAlive && e.X == x && e.Y == y);

    private static int Manhattan(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) + Math.Abs(y1 - y2);

    private static void AddIfMissing(List<Direction> list, Direction direction)
    {
        if (!list.Contains(direction))
        {
            list.Add(direction);
        }
    }
}
