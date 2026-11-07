using Arena.Contracts;

public sealed record EntityContext(
    int PlayerId,
    int EntityId,
    GridSnapshot Snapshot,
    IReadOnlyList<Event> Events,
    IReadOnlyList<EntitySnapshot> OwnedEntities,
    IReadOnlyList<EntitySnapshot> EnemyEntities);