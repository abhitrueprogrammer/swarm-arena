using Arena.Contracts;

public sealed class TickCommands
{
    public int Tick { get; }
    public IReadOnlyList<LifecycleCommand> Lifecycle { get; }
    public IReadOnlyDictionary<int, ActionCommand> Actions { get; }   // one per entity

    private TickCommands(int tick, List<LifecycleCommand> lifecycle, Dictionary<int, ActionCommand> actions)
    {
        Tick = tick;
        Lifecycle = lifecycle;
        Actions = actions;
    }

    public static TickCommands Collapse(int tick, IEnumerable<Command> drained)
    {
        var lifecycle = new List<LifecycleCommand>();
        var actions = new Dictionary<int, ActionCommand>();

        foreach (var c in drained)   // assumes queue order = arrival order
        {
            switch (c)
            {
                case LifecycleCommand l:
                    lifecycle.Add(l);
                    break;

                case ActionCommand a:
                    actions[a.EntityId] = a;   // rule: last action wins
                    break;
            }
        }

        return new TickCommands(tick, lifecycle, actions);
    }
}