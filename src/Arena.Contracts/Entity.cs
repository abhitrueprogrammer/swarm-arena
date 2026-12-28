namespace Arena.Contracts;

public class Entity
{
    public const int BaseAttackPower = GameRules.BaseAttackPower;
    public const int MaxHealth = GameRules.MaxHealth;
    public int Id { get; }
    public Position Position { get; internal set; }

    public int PlayerId { get; }

    public bool IsAlive { get; private set; } = true;
    public int Deaths { get; private set; }

    public int Kills { get; private set; }

    public int Health { get; private set; } = MaxHealth;

    public int AttackPower { get; private set; } = BaseAttackPower;

    public int DiedAtTick { get; private set; } = -1;

    public ActiveBuff? Buff { get; private set; }

    public bool CheckPlayerOwnership(int playerId)
    {
        if (playerId != PlayerId)
        {
            return false;
        }
        return true;
    }
    public Entity(int id, int x, int y, int playerId)
        : this(id, new Position(x, y), playerId)
    {
    }

    public Entity(int id, Position position, int playerId)
    {
        if (id < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (playerId < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(playerId));
        }

        Id = id;
        Position = position;
        PlayerId = playerId;
    }

    public void TakeDamage(int damage)
    {
        if (damage < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(damage));
        }

        if (!IsAlive)
        {
            return;
        }

        Health = Math.Max(0, Health - damage);
    }

    public void MarkDead(int currentTick)
    {
        if (!IsAlive)
        {
            return;
        }

        IsAlive = false;
        Deaths++;
        DiedAtTick = currentTick;
    }

    public bool CanRespawn(int currentTick, int respawnDelay)
    {
        if (respawnDelay < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(respawnDelay));
        }

        return !IsAlive && currentTick - DiedAtTick >= respawnDelay;
    }

    public void Respawn()
    {
        if (IsAlive)
        {
            throw new InvalidOperationException("A living entity cannot respawn.");
        }

        Health = MaxHealth;
        IsAlive = true;
        DiedAtTick = -1;
        ClearBuff();
    }

    public void RecordKill()
    {
        if (!IsAlive)
        {
            throw new InvalidOperationException("A dead entity cannot record a kill.");
        }

        Kills++;
    }

    public void ResetEntityStats()
    {
        ClearBuff();
        Health = MaxHealth;
        IsAlive = true;
        DiedAtTick = -1;
        Deaths = 0;
        Kills = 0;
    }
    public void Heal(int amount)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount));
        }

        if (!IsAlive)
        {
            return;
        }

        Health = Math.Min(MaxHealth, Health + amount);
    }
    public PowerUpType ApplyBuff(PowerUpType type, int durationTicks)
    {
        if (durationTicks <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationTicks));
        }

        if (!type.IsTimedBuff())
        {
            throw new ArgumentOutOfRangeException(nameof(type), $"Not a timed buff: {type}");
        }

        if (!IsAlive)
        {
            return PowerUpType.None;
        }

        var previous = Buff?.Type ?? PowerUpType.None;
        Buff = new ActiveBuff(type, durationTicks);
        return previous;
    }
    public PowerUpType? TickBuff()
    {
        if (Buff is not { } buff)
        {
            return null;
        }

        if (buff.TicksRemaining <= 1)
        {
            Buff = null;
            return buff.Type;
        }

        Buff = buff with { TicksRemaining = buff.TicksRemaining - 1 };
        return null;
    }
    public PowerUpType ClearBuff()
    {
        var previous = Buff?.Type ?? PowerUpType.None;
        Buff = null;
        return previous;
    }
}