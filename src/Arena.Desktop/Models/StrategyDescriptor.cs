using Arena.Bot.Core;

namespace Arena.Desktop.Models;

public sealed record StrategyDescriptor(
    string Id,
    string DisplayName,
    string Source,
    Func<IEntityStrategy> Create,
    string Description = "");
