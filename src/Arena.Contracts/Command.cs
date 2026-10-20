namespace Arena.Contracts;

public enum CommandType
{
    Move,
    Attack,
    Join,
    Disconnect
}
public class Command
{
    public int EntityId { get; }
    public CommandType Type { get; }

    public Command(int entityId, CommandType type)
    {
        EntityId = entityId;
        Type = type;
    }
}

public class AttackCommand : Command
{
    public Direction Direction { get; }
    public AttackCommand(int entityId, Direction direction)
        : base(entityId, CommandType.Attack)
    {
        Direction = direction;
    }
}
public class MoveCommand : Command
{
    public Direction Direction { get; }
    public MoveCommand(int entityId, Direction direction)
        : base(entityId, CommandType.Move)
    {
        Direction = direction;
    }
}

public class JoinCommand : Command
{
    public JoinCommand(int entityId)
        : base(entityId, CommandType.Join)
    {
    }
}
public class DisconnectCommand : Command
{
    public DisconnectCommand(int entityId)
        : base(entityId, CommandType.Disconnect)
    {
    }
}