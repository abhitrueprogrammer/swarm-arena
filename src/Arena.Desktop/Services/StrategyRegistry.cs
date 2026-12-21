using System.Diagnostics.CodeAnalysis;
using Arena.Bot.Core;
using Arena.Desktop.Models;

namespace Arena.Desktop.Services;

public sealed class StrategyRegistry
{
    private readonly IReadOnlyList<StrategyDescriptor> _strategies;
    private readonly Dictionary<string, StrategyDescriptor> _byId;

    public StrategyRegistry(IEnumerable<StrategyDescriptor> strategies)
    {
        ArgumentNullException.ThrowIfNull(strategies);

        var list = strategies.ToList();
        _byId = new Dictionary<string, StrategyDescriptor>(list.Count, StringComparer.Ordinal);

        foreach (var strategy in list)
        {
            ArgumentNullException.ThrowIfNull(strategy);
            if (!_byId.TryAdd(strategy.Id, strategy))
            {
                throw new ArgumentException($"Duplicate strategy ID '{strategy.Id}'.", nameof(strategies));
            }
        }

        _strategies = list.AsReadOnly();
    }

    public IReadOnlyList<StrategyDescriptor> Strategies => _strategies;

    public bool TryGet(string id, [NotNullWhen(true)] out StrategyDescriptor? descriptor) =>
        _byId.TryGetValue(id, out descriptor);

    public IEntityStrategy CreateInstance(string id)
    {
        if (!_byId.TryGetValue(id, out var descriptor))
        {
            throw new ArgumentException($"No strategy with ID '{id}' is registered.", nameof(id));
        }

        return descriptor.Create();
    }
}
