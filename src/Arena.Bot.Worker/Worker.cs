using Arena.Bot.Core;
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace Arena.Bot.Worker;

public class Worker(ILogger<Worker> logger, IConfiguration config) : BackgroundService
{

    async Task start(HubConnection connection, int playerId = 1)
    {
        connection.On<string>("ReceiveMessage", message =>
        {
            Console.WriteLine($"[server] {message}");
        });
        var monotonicCounter = 0;
        EntityOrchestrator orchestrator = new EntityOrchestrator(playerId);
        // maybe we can also print the full grid if match ended state is there
        connection.On<GridSnapshot, IReadOnlyList<Event>>(
            "OnTick",
            async (grid, events) =>
            {
                foreach (var ended in events.OfType<MatchEnded>())
                {
                    Console.WriteLine($"[Match {ended.MatchId} ended at tick {ended.Tick}] Winner entity: {ended.WinnerID}");
                }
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
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int playerId = config.GetValue("PlayerId", 1);
        var connection = new HubConnectionBuilder()
                .WithUrl($"http://localhost:5030/ArenaHub?playerId={playerId}")
                .WithAutomaticReconnect()
                .Build();
        try
        {
            await start(connection, playerId);
            await Task.Delay(Timeout.Infinite, cancellationToken: stoppingToken);

        }
        finally
        {
            await connection.StopAsync();

        }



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
}


