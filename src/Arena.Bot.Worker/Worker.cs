using Arena.Bot.Core;
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace Arena.Bot.Worker;

public class Worker(
    ILogger<Worker> logger,
    IConfiguration config,
    IHostApplicationLifetime lifetime) : BackgroundService
{

    async Task StartAsync(HubConnection connection, int playerId, CancellationToken stoppingToken)
    {
        connection.On<LeaderboardEntry[]>("OnLeaderboard", top5 =>
        {
            var summary = string.Join(", ", top5.Select(e => $"P{e.PlayerId}:{e.Kills}"));
            Console.WriteLine($"[leaderboard] {summary}");
        });

        connection.On<string>("ReceiveMessage", message =>
        {
            Console.WriteLine($"[server] {message}");
        });
        var monotonicCounter = 0;
        EntityOrchestrator orchestrator = new EntityOrchestrator(playerId, (entityId, ex) =>
        {
            logger.LogError("Error in strategy for entity {EntityId}: {Message}", entityId, ex.Message);
        });
        // maybe we can also print the full grid if match ended state is there
        connection.On<GridSnapshot, IReadOnlyList<Event>>(
            "OnTick",
            async (grid, events) =>
            {
                foreach (var ended in events.OfType<MatchEnded>())
                {
                    Console.WriteLine($"[Match {ended.MatchId} ended at tick {ended.Tick}] Winner player: {ended.WinnerID}");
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
                    if (connection.State != HubConnectionState.Connected || stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }

                    switch (decision)
                    {
                        case MoveDecision move:
                            await connection.InvokeAsync(
                                "Move",
                                move.EntityId,
                                move.Direction,
                                stoppingToken);
                            break;

                        case AttackDecision attack:
                            await connection.InvokeAsync(
                                "Attack",
                                attack.EntityId,
                                attack.Direction,
                                stoppingToken);
                            break;

                        case SkipDecision skip:
                            await connection.InvokeAsync(
                                "Skip",
                                skip.EntityId,
                                stoppingToken);
                            break;
                    }
                }
            });

        // First, we need to start the connection
        await connection.StartAsync(stoppingToken);

        // Then we need to spawn 10 entities along with their strategies
        for (int i = 0; i < 10; i++)
        {
            await connection.InvokeAsync("SpawnEntity", stoppingToken);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string serverUrl = (config["ServerUrl"] ?? "http://localhost:5030").TrimEnd('/');
        string email = config["Auth:Email"] ?? "bot1@arena.local";
        string password = config["Auth:Password"] ?? "Passw0rd!";
        string hubUrl = $"{serverUrl}/ArenaHub";

        using var http = new HttpClient { BaseAddress = new Uri(serverUrl) };
        var auth = new BotAuth(http, email, password);
        int playerId = await auth.GetPlayerIdAsync(stoppingToken);

        var signalRLogLevel = config.GetValue("SignalRLogLevel", LogLevel.Warning);
        var connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, o => o.AccessTokenProvider = () => auth.GetTokenAsync(stoppingToken))
            .ConfigureLogging(logging =>
            {
                logging.AddConsole();
                logging.SetMinimumLevel(signalRLogLevel);
            })
            .WithAutomaticReconnect()
            .Build();

        connection.Closed += error =>
        {
            if (!stoppingToken.IsCancellationRequested)
            {
                if (error is not null)
                {
                    logger.LogWarning("Disconnected from Arena Server: {Message}", error.Message);
                }
                else
                {
                    logger.LogInformation("Connection to Arena Server closed. Exiting.");
                }
                lifetime.StopApplication();
            }
            return Task.CompletedTask;
        };

        try
        {
            await StartAsync(connection, playerId, stoppingToken);
            await Task.Delay(Timeout.Infinite, cancellationToken: stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Bot worker stopping.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(
                "Could not connect to Arena Server at {HubUrl}: {Message}. Is Arena.Server running?",
                hubUrl,
                ex.Message);
            Environment.ExitCode = 1;
            lifetime.StopApplication();
        }
        catch (Exception ex)
        {
            logger.LogError("Bot worker stopped due to an unexpected error: {Message}", ex.Message);
            Environment.ExitCode = 1;
            lifetime.StopApplication();
        }
        finally
        {
            if (connection.State != HubConnectionState.Disconnected)
            {
                try
                {
                    await connection.StopAsync(CancellationToken.None);
                }
                catch
                {
                    // Best-effort shutdown.
                }
            }
            await connection.DisposeAsync();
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


