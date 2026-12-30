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

            Emit(new EntityDeathEvent(_tick, entity.Id, killerIds.ToArray(), entity.PlayerId, killerPlayerIds.ToArray(), entity.Position.X, entity.Position.Y));
        }

        // Pass 2: remove from grid, remove buffs and mark dead
        foreach (var entity in dyingEntities)
        {
            _grid.Remove(entity);
            entity.MarkDead(_tick);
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

        var damageTaken = triggersReflectShield ? (rawDamage + 1) / 2 : rawDamage;
        target.TakeDamage(damageTaken);
        Emit(new EntityHitEvent(_tick, attacker.Id, target.Id, damageTaken, attacker.PlayerId, target.PlayerId, source, target.Position.X, target.Position.Y, attacker.Position.X, attacker.Position.Y));

        if (triggersReflectShield && source != DamageSource.Shockwave)
        {
            attacker.TakeDamage(rawDamage);
            Emit(new EntityHitEvent(_tick, target.Id, attacker.Id, rawDamage, target.PlayerId, attacker.PlayerId, DamageSource.Reflect, attacker.Position.X, attacker.Position.Y, target.Position.X, target.Position.Y));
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
        Emit(new WhirlwindSwung(_tick, entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y));

        for (var offsetX = -1; offsetX <= 1; offsetX++)
        {
            for (var offsetY = -1; offsetY <= 1; offsetY++)
            {
                if (offsetX == 0 && offsetY == 0)
                {
                    continue;
                }

                var target = _grid.GetEntityAt(entity.Position.X + offsetX, entity.Position.Y + offsetY);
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
            var (nextX, nextY) = DirectionExtensions.GetDestinationCoords(endX, endY, direction);
            if (!_grid.InBounds(nextX, nextY))
            {
                break;
            }

            (endX, endY) = (nextX, nextY);
        }

        if (endX == entity.Position.X && endY == entity.Position.Y)
        {
            return;
        }

        Emit(new PiercingLanceFired(_tick, entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y, endX, endY));

        var (currentX, currentY) = (entity.Position.X, entity.Position.Y);
        while (currentX != endX || currentY != endY)
        {
            (currentX, currentY) = DirectionExtensions.GetDestinationCoords(currentX, currentY, direction);
            var target = _grid.GetEntityAt(currentX, currentY);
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
            Emit(new ActionCancelled(_tick, entity.Id, entity.PlayerId, nameof(AttackCommand), "No target entity at the specified direction."));
            return;
        }

        ApplyHit(entity, target, entity.AttackPower, DamageSource.Melee);
    }
}
