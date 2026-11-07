using Arena.Bot.Core;
using Arena.Contracts;

class RandomWalkerStrategy : IEntityStrategy
{
    private static readonly Random _random = new();

    public BotDecision Decide(EntitySnapshot entity, EntityContext context)
    {

        var direction = (Direction)_random.Next(0, 4); // Randomly choose a direction

        return new MoveDecision(entity.Id, direction);
    }
}