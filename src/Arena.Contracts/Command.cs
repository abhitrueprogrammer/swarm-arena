namespace Arena.Contracts;

public enum CommandType
{
    Move,
    Attack,
}
public class Command
{
    public int EntityId { get; }
    public CommandType Type { get; }
    public int TargetX { get; }
    public int TargetY { get; }

    public Command(int entityId, CommandType type, int targetX, int targetY)
    {
        EntityId = entityId;
        Type = type;
        TargetX = targetX;
        TargetY = targetY;
    }
}

