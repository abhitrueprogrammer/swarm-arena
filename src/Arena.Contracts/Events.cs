

public record Event
{
    public int Tick { get; init; }
}

public record EntityDeathEvent : Event
{
    public int VictimID { get; init; }
    public int[]? KillerIDs { get; init; }


    public EntityDeathEvent(int tick, int victimId, int[]? killerIds)
    {
        Tick = tick;
        VictimID = victimId;
        KillerIDs = killerIds;
    }
}

public record MatchStarted : Event
{
    public string MatchId { get; init; } = string.Empty;
    public int Seed { get; init; }

    public MatchStarted(int seed)
    {
        Seed = seed;
    }
}

public record EntityJoined : Event
{
    public int EntityId { get; init; } 
    public int PlayerId { get; init; } 
    public float X { get; init; }
    public float Y { get; init; }

    public EntityJoined(int tick, int entityId, int playerId, float x, float y)
    {
        Tick = tick;
        EntityId = entityId;
        PlayerId = playerId;
        X = x;
        Y = y;
    }
}

public record EntityRemoved : Event
{
    public int EntityId { get; init; }

    public EntityRemoved(int tick, int entityId)
    {
        Tick = tick;
        EntityId = entityId;
    }
}

public record ActionCancelled : Event
{
    public int EntityId { get; init; }
    public string CommandType { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;

    public ActionCancelled(int tick, int entityId, string commandType, string reason)
    {
        Tick = tick;
        EntityId = entityId;
        CommandType = commandType;
        Reason = reason;
    }
}

public record PowerUpPicked : Event
{
    public string EntityId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
}

public record Kill : Event
{
    public string VictimId { get; init; } = string.Empty;
    public List<string> KillerIds { get; init; } = new();
}

public record Respawn : Event
{
    public string EntityId { get; init; } = string.Empty;
    public float X { get; init; }
    public float Y { get; init; }
}

public record PowerUpSpawned : Event
{
    public string Type { get; init; } = string.Empty;
    public float X { get; init; }
    public float Y { get; init; }
}

public record MatchEnded : Event
{
    public string MatchId { get; init; } = string.Empty;
    public string Result { get; init; } = string.Empty;
}

public record EntityRespawned : Event
{
    public int EntityId { get; init; }
    public float X { get; init; }
    public float Y { get; init; }

    public EntityRespawned(int tick, int entityId, float x, float y)
    {
        Tick = tick;
        EntityId = entityId;
        X = x;
        Y = y;
    }
}

public record WinnerDeclared: Event
{
    public int EntityId { get; init; }

    public WinnerDeclared(int tick, int entityId)
    {
        Tick = tick;
        EntityId = entityId;
    }

}
public record EntityHitEvent : Event
{
    public int AttackerId { get; init; }
    public int VictimId { get; init; }
    public int Damage { get; init; }

    public EntityHitEvent(int tick, int attackerId, int victimId, int damage)
    {
        Tick = tick;
        AttackerId = attackerId;
        VictimId = victimId;
        Damage = damage;
    }
}