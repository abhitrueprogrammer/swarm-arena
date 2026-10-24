using Arena.Contracts;

public sealed class TickCommands
{
    public int Tick { get; }
    public IReadOnlyList<Command> Lifecycle { get; }                // Join, Disconnect
    public IReadOnlyDictionary<int, Command> Actions { get; }       // one per entity

    private TickCommands(int tick, List<Command> lifecycle, Dictionary<int, Command> actions)
    {
        Tick = tick;
        Lifecycle = lifecycle;
        Actions = actions;
    }

    // The ONLY place collapsing happens. Also a factory way of creating data
    public static TickCommands Collapse(int tick, IEnumerable<Command> drained)
    {
        var lifecycle = new List<Command>();
        var actions = new Dictionary<int, Command>();

        foreach (var c in drained)   // assumes queue order = arrival order
        {
            if (c.Type is CommandType.Join or CommandType.Disconnect)
                lifecycle.Add(c);
            else
                actions[c.EntityId] = c;    // rule: last action wins
        }

        return new TickCommands(tick, lifecycle, actions);
    }
}