using Arena.Bot.Core;
using Arena.Contracts;

public sealed class EntityOrchestrator(int playerId)
{
    private readonly Dictionary<int, IEntityStrategy> _strategies = new();

    public void AssignStrategy(int entityId, IEntityStrategy strategy)
    {
        _strategies[entityId] = strategy;
    }
    public void RemoveStrategy(int entityId, IEntityStrategy strategy)
    {
        _strategies.Remove(entityId);
    }
    public IReadOnlyList<BotDecision> NextDecisions(
        GridSnapshot snapshot,
        IReadOnlyList<Event> events)
    {
        var decisions = new List<BotDecision>();

        foreach (var entity in snapshot.Entities
                     .Where(entity => entity.PlayerId == playerId)
                     .OrderBy(entity => entity.Id))
        {
            if (!entity.IsAlive)
            {
                continue;
            }

            if (!_strategies.TryGetValue(entity.Id, out var strategy))
            {
                Console.WriteLine($"No strategy assigned for entity {entity.Id}");
                continue;
            }

            var context = new EntityContext(
                playerId,
                entity.Id,
                snapshot,
                events,
                snapshot.Entities.Where(e => e.PlayerId == playerId).ToList(),
                snapshot.Entities.Where(e => e.PlayerId != playerId).ToList()
            );

            var decision = strategy.Decide(entity, context);

            if (decision is not null)
            {
                decisions.Add(decision);
            }
        }

        return decisions;
    }
}