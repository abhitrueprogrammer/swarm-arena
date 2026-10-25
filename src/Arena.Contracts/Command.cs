namespace Arena.Contracts;

// ----- Actions: something an existing entity does -----

public abstract class ActionCommand
{
    public int EntityId { get; }
    public Direction Direction { get; }

    protected ActionCommand(int entityId, Direction direction)
    {
        EntityId = entityId;
        Direction = direction;
    }
}

public sealed class MoveCommand : ActionCommand
{
    public MoveCommand(int entityId, Direction direction)
        : base(entityId, direction) { }
}

public sealed class AttackCommand : ActionCommand
{
    public AttackCommand(int entityId, Direction direction)
        : base(entityId, direction) { }
}

// ----- Lifecycle: a player entering or leaving -----

public abstract class LifecycleCommand
{
    public int PlayerId { get; }

    protected LifecycleCommand(int playerId)
    {
        PlayerId = playerId;
    }
}

public sealed class JoinCommand : LifecycleCommand
{
    public JoinCommand(int playerId) : base(playerId) { }
}

public sealed class DisconnectCommand : LifecycleCommand
{
    public DisconnectCommand(int playerId) : base(playerId) { }
}