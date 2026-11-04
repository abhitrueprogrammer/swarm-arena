using Arena.Contracts;

public sealed class ArenaStateStore
{
    private readonly Lock _lock = new();

    private (GridSnapshot Grid, IReadOnlyList<Event> Events)? _latest;

    public void Set((GridSnapshot Grid, IReadOnlyList<Event> Events) result)
    {
        lock (_lock)
        {
            _latest = result;
        }
    }

    public (GridSnapshot Grid, IReadOnlyList<Event> Events)? Get()
    {
        lock (_lock)
        {
            return _latest;
        }
    }
}