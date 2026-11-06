namespace Arena.Contracts;

public class Entity
{
    public int Id { get; }
    public int X { get; internal set; }
    public int Y { get; internal set; }

    public int PlayerId { get; }

    public bool IsAlive { get; private set; } = true;
    public int Deaths { get; private set; }

    public int Kills { get; private set; }

    public int Health { get; private set; } = 100;

    public int AttackPower { get; private set; } = 10;

    public int DiedAtTick { get; private set; } = -1;

    public bool CheckPlayerOwnership(int playerId)
    {
        if (playerId != PlayerId)
        {
            return false;
        }
        return true;
    }
    public Entity(int id, int x, int y, int playerId)
    {
        if (id < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (playerId < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(playerId));
        }

        if (x < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        if (y < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }

        Id = id;
        X = x;
        Y = y;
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

        Health = 100;
        IsAlive = true;
        DiedAtTick = -1;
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
        Health = 100;
        IsAlive = true;
        DiedAtTick = -1;
        Deaths = 0;
        Kills = 0;
    }
}