namespace Arena.Contracts;

public abstract class Command
{

}
public abstract class ActionCommand : Command
{
    public int EntityId { get; }
    public int PlayerId { get; }
    public Direction Direction { get; }

    protected ActionCommand(int playerId, int entityId, Direction direction)
    {
        PlayerId = playerId;
        EntityId = entityId;
        Direction = direction;
    }
}

public sealed class MoveCommand : ActionCommand
{
    public MoveCommand(int playerId, int entityId, Direction direction)
        : base(playerId, entityId, direction) { }
}

public sealed class AttackCommand : ActionCommand
{
    public AttackCommand(int playerId, int entityId, Direction direction)
        : base(playerId, entityId, direction) { }
}

// ----- Lifecycle: a player entering or leaving -----

public abstract class LifecycleCommand : Command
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
    public int EntityId { get; }

    public DisconnectCommand(int playerId, int entityId) : base(playerId)
    {
        EntityId = entityId;
    }
}
public sealed class DisconnectPlayerCommand : LifecycleCommand
{
    public DisconnectPlayerCommand(int playerId) : base(playerId) { }
}