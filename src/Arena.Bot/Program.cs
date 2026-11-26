using Arena.Bot.Core;
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

var playerId = args.Length > 0
    ? int.Parse(args[0])
    : 1;

var connection = new HubConnectionBuilder()
                .WithUrl($"http://localhost:5030/ArenaHub?playerId={playerId}")
                .WithAutomaticReconnect()
                .Build();

connection.On<string>("ReceiveMessage", message =>
{
    Console.WriteLine($"[server] {message}");
});
var monotonicCounter = 0;
EntityOrchestrator orchestrator = new EntityOrchestrator(playerId);
connection.On<GridSnapshot, IReadOnlyList<Event>>(
    "OnTick",
    async (grid, events) =>
    {
        foreach (var joined in events
            .OfType<EntityJoined>()
            .Where(joined => joined.PlayerId == playerId))
        {
            IEntityStrategy strategy = CreateStrategy(monotonicCounter++);

            orchestrator.AssignStrategy(
                joined.EntityId,
                strategy);

            Console.WriteLine(
                $"Assigned strategy to entity {joined.EntityId}");
        }

        var decisions = orchestrator.NextDecisions(grid, events);

        foreach (var decision in decisions)
        {
            switch (decision)
            {
                case MoveDecision move:
                    await connection.InvokeAsync(
                        "Move",
                        move.EntityId,
                        move.Direction);
                    break;

                case AttackDecision attack:
                    await connection.InvokeAsync(
                        "Attack",
                        attack.EntityId,
                        attack.Direction);
                    break;

                case SkipDecision skip:
                    await connection.InvokeAsync(
                        "Skip",
                        skip.EntityId);
                    break;
            }
        }
    });
// First, we need to start the connection
await connection.StartAsync();

// Then we need to spawn 10 entities along with their strategies
for (int i = 0; i < 10; i++)
{
    await connection.InvokeAsync("SpawnEntity");
    // Assign strategies here if needed
}

IEntityStrategy CreateStrategy(int counter)
{
    if (counter % 2 == 0)
    {
        Console.WriteLine($"Creating HunterStrategy for entity {counter}");
        return new HunterStrategy();
    }
    else
    {
        Console.WriteLine($"Creating RandomWalkerStrategy for entity {counter}");
        return new RandomWalkerStrategy();
    }
}