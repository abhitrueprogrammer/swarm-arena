using Arena.Contracts;

/// <param name="Events">
/// Buffered events delivered with this snapshot; because ticks may be coalesced,
/// events can span multiple ticks (<c>e.Tick</c> may precede <c>Snapshot.Tick</c>).
/// </param>
public sealed record EntityContext(
    int PlayerId,
    int EntityId,
    GridSnapshot Snapshot,
    IReadOnlyList<Event> Events,
    IReadOnlyList<EntitySnapshot> OwnedEntities,
    IReadOnlyList<EntitySnapshot> EnemyEntities);