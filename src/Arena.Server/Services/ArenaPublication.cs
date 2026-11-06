using Arena.Contracts;

public sealed record ArenaPublication(
    GridSnapshot Grid,
    IReadOnlyList<Event> Events);