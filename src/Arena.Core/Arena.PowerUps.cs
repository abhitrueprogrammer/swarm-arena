using Arena.Contracts;

namespace Arena.Core;

public partial class ArenaObject
{
    private readonly record struct PendingShockwave(int EntityId, int PlayerId, int X, int Y);

    private readonly List<PowerUpSnapshot> _powerUps = new();
    private int _nextPowerUpId;

    private bool HasPowerUpAt(int x, int y) => _powerUps.Any(p => p.X == x && p.Y == y);

    private static bool IsCentralOnly(PowerUpType type) => type is PowerUpType.PiercingLance or PowerUpType.ReflectShield or PowerUpType.ShockwaveCore;

    private PowerUpType RollPowerUpType() => _random.Next(100) switch
    {
        < 30 => PowerUpType.RepairKit,
        < 50 => PowerUpType.WhirlwindBlade,
        < 70 => PowerUpType.PiercingLance,
        < 90 => PowerUpType.ReflectShield,
        _ => PowerUpType.ShockwaveCore
    };
    private static bool IsInCentralZone(int x, int y) =>
        x is >= GameRules.CentralZoneMin and <= GameRules.CentralZoneMax
        && y is >= GameRules.CentralZoneMin and <= GameRules.CentralZoneMax;

    private bool TryGetRandomFreeCellExcludingPowerUps(out int x, out int y, bool centralOnly = false)
    {
        bool IsAllowed(int cx, int cy)
        {
            if (HasPowerUpAt(cx, cy))
            {
                return false;
            }

            return !centralOnly || IsInCentralZone(cx, cy);
        }

        return _grid.TryGetRandomFreeCell(_random, IsAllowed, out x, out y);
    }
    private List<PendingShockwave>? CollectPowerUps()
    {
        List<PendingShockwave>? shockwaves = null;

        for (var i = _powerUps.Count - 1; i >= 0; i--)
        {
            var pickup = _powerUps[i];
            if (pickup.ArmingTicksRemaining > 0)
            {
                continue;
            }

            var entity = _grid.GetEntityAt(pickup.X, pickup.Y);
            if (entity is { IsAlive: true } && TryPickupPowerUp(pickup, entity) is { } shockwave)
            {
                if (shockwaves is null)
                {
                    shockwaves = new List<PendingShockwave>();
                }
                shockwaves.Add(shockwave);
            }
        }

        return shockwaves;
    }
    private PendingShockwave? TryPickupPowerUp(PowerUpSnapshot pickup, Entity entity)
    {
        if (pickup.ArmingTicksRemaining > 0 || !entity.IsAlive)
        {
            return null;
        }

        _powerUps.Remove(pickup);

        PendingShockwave? shockwave = null;
        var replaced = PowerUpType.None;
        switch (pickup.Type)
        {
            case PowerUpType.RepairKit:
                entity.Heal(GameRules.RepairKitHealAmount);
                break;
            case PowerUpType.ReflectShield:
            case PowerUpType.WhirlwindBlade:
            case PowerUpType.PiercingLance:
                replaced = entity.ApplyBuff(pickup.Type, GameRules.TimedBuffDurationTicks);
                break;
            case PowerUpType.ShockwaveCore:
                shockwave = new PendingShockwave(entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(pickup), $"Unknown power-up type: {pickup.Type}");
        }

        Emit(new PowerUpPicked(tick, pickup.Id, pickup.Type, entity.Id, entity.PlayerId, pickup.X, pickup.Y, replaced));
        return shockwave;
    }
    private void ResolvePendingShockwaves(List<PendingShockwave>? shockwaves)
    {
        if (shockwaves is null)
        {
            return;
        }

        foreach (var blast in shockwaves)
        {
            Emit(new ShockwaveDetonated(tick, blast.EntityId, blast.PlayerId, blast.X, blast.Y, GameRules.ShockwaveRadius));

            if (!_entities.TryGetValue(blast.EntityId, out var owner))
            {
                continue;
            }

            for (var dx = -GameRules.ShockwaveRadius; dx <= GameRules.ShockwaveRadius; dx++)
            {
                for (var dy = -GameRules.ShockwaveRadius; dy <= GameRules.ShockwaveRadius; dy++)
                {
                    var target = _grid.GetEntityAt(blast.X + dx, blast.Y + dy);
                    if (target is { IsAlive: true } && target.PlayerId != blast.PlayerId)
                    {
                        ApplyHit(owner, target, GameRules.ShockwaveDamage, DamageSource.Shockwave);
                    }
                }
            }
        }
    }
    private void UpdatePowerUps()
    {
        // Arm & expire pickups (before spawning)
        for (var i = _powerUps.Count - 1; i >= 0; i--)
        {
            var pickup = _powerUps[i];
            if (pickup.ArmingTicksRemaining > 0)
            {
                _powerUps[i] = pickup with { ArmingTicksRemaining = pickup.ArmingTicksRemaining - 1 };
                continue;
            }

            var remaining = pickup.TicksRemaining - 1;
            if (remaining <= 0)
            {
                _powerUps.RemoveAt(i);
                Emit(new PowerUpExpired(tick, pickup.Id, pickup.Type, pickup.X, pickup.Y));
            }
            else
            {
                _powerUps[i] = pickup with { TicksRemaining = remaining };
            }
        }

        // Spawn pickup
        if (tick % GameRules.PowerUpSpawnIntervalTicks == 0
            && _powerUps.Count < GameRules.MaxActivePowerUps)
        {
            var type = RollPowerUpType();
            if (TryGetRandomFreeCellExcludingPowerUps(out var px, out var py, centralOnly: IsCentralOnly(type)))
            {
                var armingTicks = type == PowerUpType.ShockwaveCore ? GameRules.ShockwaveArmingTicks : 0;
                var pickup = new PowerUpSnapshot(_nextPowerUpId++, type, px, py, GameRules.PowerUpTtlTicks, armingTicks);
                _powerUps.Add(pickup);
                Emit(new PowerUpSpawned(tick, pickup.Id, pickup.Type, px, py, armingTicks));
            }
        }
    }

    private void ResetPowerUps()
    {
        _powerUps.Clear();
        _nextPowerUpId = 0;
    }
}
