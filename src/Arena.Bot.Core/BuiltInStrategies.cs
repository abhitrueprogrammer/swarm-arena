namespace Arena.Bot.Core;

public sealed record StrategyDefinition(
    string Id,
    string DisplayName,
    string Description,
    Func<IEntityStrategy> Create);

public static class BuiltInStrategies
{
    public static IReadOnlyList<StrategyDefinition> All { get; } =
    [
        new(
            "hunter",
            "Hunter",
            "Chases the nearest enemy (X before Y) and attacks when adjacent.",
            () => new HunterStrategy()),
        new(
            "random-walker",
            "Random Walker",
            "Moves randomly and attacks adjacent enemies.",
            () => new RandomWalkerStrategy()),
    ];
}