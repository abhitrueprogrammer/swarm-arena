using Arena.Contracts;

public sealed class ArenaStateStore
{
    private readonly Lock _lock = new();

    private ArenaPublication? _latest;

    public void Set(ArenaPublication result)
    {
        lock (_lock)
        {
            _latest = result;
        }
    }

    public ArenaPublication? Get()
    {
        lock (_lock)
        {
            return _latest;
        }
    }
}