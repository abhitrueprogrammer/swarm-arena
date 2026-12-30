using Arena.Bot.Core;
using Arena.Contracts;

namespace SampleBotPlugin;

public sealed class SampleStrategy : IEntityStrategy
{
    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {
        // Replace this with your bot logic.
        // Return MoveDecision, AttackDecision, or SkipDecision.
        return new MoveDecision(entity.Id, Direction.Right);
    }
}
