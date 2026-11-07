using Arena.Contracts;

namespace Arena.Bot.Core;

public interface IEntityStrategy
{
    // returns a decision given some context
    BotDecision Decide(EntitySnapshot entity, EntityContext context);
}