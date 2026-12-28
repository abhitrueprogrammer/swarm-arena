using Arena.Contracts;

namespace Arena.Core;

public partial class ArenaObject
{
    private void Mark0HealthEntitiesAsDead()
    {
        var dyingEntities = _entities.Values.Where(e => e.Health <= 0 && e.IsAlive).ToList();
        if (dyingEntities.Count == 0)
            return;

        var hitsByVictim = _tickEvents.OfType<EntityHitEvent>().ToLookup(h => h.VictimId);

        // Pass 1: credit kills before MarkDead so mutual kills don't throw on dead attackers
        foreach (var entity in dyingEntities)
        {
            List<int> killerIds = new List<int>();
            List<int> killerPlayerIds = new List<int>();
            HashSet<int> creditedPlayerIds = new HashSet<int>();

            foreach (var hit in hitsByVictim[entity.Id])
            {
                if (hit.AttackerPlayerId == entity.PlayerId)
                    continue;

                if (!creditedPlayerIds.Add(hit.AttackerPlayerId))
                    continue;

                if (_entities.TryGetValue(hit.AttackerId, out var attacker) && attacker.IsAlive)
                {
                    attacker.RecordKill();
                    killerIds.Add(hit.AttackerId);
                    killerPlayerIds.Add(hit.AttackerPlayerId);
                }
            }

            Emit(new EntityDeathEvent(tick, entity.Id, killerIds.ToArray(), entity.PlayerId, killerPlayerIds.ToArray()));
        }

        // Pass 2: remove from grid, remove buffs and mark dead
        foreach (var entity in dyingEntities)
        {
            _grid.Remove(entity);
            entity.MarkDead(tick);
            entity.ClearBuff();

        }
    }

    private void ApplyHit(Entity attacker, Entity target, int rawDamage, DamageSource source)
    {
        if (!target.IsAlive)
        {
            return;
        }

        var triggersReflectShield = target.Buff?.Type == PowerUpType.ReflectShield
            && target.PlayerId != attacker.PlayerId
            && source != DamageSource.Reflect;

        var taken = triggersReflectShield ? (rawDamage + 1) / 2 : rawDamage;
        target.TakeDamage(taken);
        Emit(new EntityHitEvent(tick, attacker.Id, target.Id, taken, attacker.PlayerId, target.PlayerId, source));

        if (triggersReflectShield && source != DamageSource.Shockwave)
        {
            attacker.TakeDamage(rawDamage);
            Emit(new EntityHitEvent(tick, target.Id, attacker.Id, rawDamage, target.PlayerId, attacker.PlayerId, DamageSource.Reflect));
        }
    }

    private void ResolveAttack(Entity entity, Direction direction)
    {
        switch (entity.Buff?.Type)
        {
            case PowerUpType.WhirlwindBlade:
                ResolveWhirlwind(entity);
                break;
            case PowerUpType.PiercingLance:
                ResolvePiercingLance(entity, direction);
                break;
            default:
                ResolveMelee(entity, direction);
                break;
        }
    }

    private void ResolveWhirlwind(Entity entity)
    {
        Emit(new WhirlwindSwung(tick, entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y));

        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0)
                {
                    continue;
                }

                var target = _grid.GetEntityAt(entity.Position.X + dx, entity.Position.Y + dy);
                if (target is { IsAlive: true } && target.PlayerId != entity.PlayerId)
                {
                    ApplyHit(entity, target, entity.AttackPower, DamageSource.Whirlwind);
                }
            }
        }
    }

    private void ResolvePiercingLance(Entity entity, Direction direction)
    {
        var (endX, endY) = (entity.Position.X, entity.Position.Y);
        while (true)
        {
            var (nx, ny) = DirectionExtensions.GetDestinationCoords(endX, endY, direction);
            if (!_grid.InBounds(nx, ny))
            {
                break;
            }

            (endX, endY) = (nx, ny);
        }

        if (endX == entity.Position.X && endY == entity.Position.Y)
        {
            return;
        }

        Emit(new PiercingLanceFired(tick, entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y, endX, endY));

        var (cx, cy) = (entity.Position.X, entity.Position.Y);
        while (cx != endX || cy != endY)
        {
            (cx, cy) = DirectionExtensions.GetDestinationCoords(cx, cy, direction);
            var target = _grid.GetEntityAt(cx, cy);
            if (target is { IsAlive: true } && target.PlayerId != entity.PlayerId)
            {
                ApplyHit(entity, target, entity.AttackPower, DamageSource.PiercingLance);
            }
        }
    }

    private void ResolveMelee(Entity entity, Direction direction)
    {
        var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(
            entity.Position.X, entity.Position.Y, direction);

        var target = _grid.GetEntityAt(targetX, targetY);
        if (target == null)
        {
            Emit(new ActionCancelled(tick, entity.Id, nameof(AttackCommand), "No target entity at the specified direction."));
            return;
        }

        ApplyHit(entity, target, entity.AttackPower, DamageSource.Melee);
    }
}
