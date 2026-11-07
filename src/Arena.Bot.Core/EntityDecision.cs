using Arena.Contracts;

namespace Arena.Bot.Core;

public abstract record BotDecision;

public sealed record MoveDecision(
    int EntityId,
    Direction Direction) : BotDecision;

public sealed record AttackDecision(
    int EntityId,
    Direction Direction) : BotDecision;

public sealed record SkipDecision(
    int EntityId) : BotDecision;