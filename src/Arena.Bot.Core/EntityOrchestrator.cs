using System.Collections.Concurrent;
using Arena.Bot.Core;
using Arena.Contracts;

public sealed class EntityOrchestrator(int playerId,  Action<int, Exception>? onStrategyError = null)
{
    private readonly ConcurrentDictionary<int, IEntityStrategy> _strategies = new();

    public void AssignStrategy(int entityId, IEntityStrategy strategy)
    {
        _strategies[entityId] = strategy;
    }
    public bool RemoveStrategy(int entityId)
    {
        return _strategies.Remove(entityId, out _);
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
                onStrategyError?.Invoke(entity.Id, new InvalidOperationException("No strategy found for entity"));
                //figure out how to log this once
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

            try
            {
                var decision = strategy.Decide(entity, context);
                if (decision is not null)
                {
                    decisions.Add(decision);
                }
            }
            catch (Exception ex)
            {
                onStrategyError?.Invoke(entity.Id, ex);
                continue;
            }


        }

        return decisions;
    }
}