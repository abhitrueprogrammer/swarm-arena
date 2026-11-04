using Arena.Contracts;

public sealed record ArenaStateResponse(
    GridSnapshot Grid,
    IReadOnlyList<Event> Events);