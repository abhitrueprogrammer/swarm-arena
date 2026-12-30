using System.Net;
using System.Threading.Channels;
using Arena.Bot.Core;
using Arena.Contracts;

namespace Arena.Bot.Worker;

public class Worker(
    ILogger<Worker> logger,
    IConfiguration config,
    IHostApplicationLifetime lifetime,
    IArenaAuthService auth,
    IArenaConnectionService connection) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string serverUrl = (config["ServerUrl"] ?? "http://localhost:5030").TrimEnd('/');
        string email = config["Auth:Email"] ?? "bot1@arena.local";
        string password = config["Auth:Password"] ?? "Passw0rd!";
        string hubUrl = $"{serverUrl}/ArenaHub";

        var snapshotChannel = Channel.CreateBounded<GridSnapshot>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
        var eventChannel = Channel.CreateBounded<IReadOnlyList<Event>>(new BoundedChannelOptions(500)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });

        void OnLeaderboard(LeaderboardEntry[] top5)
        {
            var summary = string.Join(", ", top5.Select(e => $"P{e.PlayerId}:{e.Kills}"));
            Console.WriteLine($"[leaderboard] {summary}");
        }

        void OnMessage(string message)
        {
            Console.WriteLine($"[server] {message}");
        }

        void OnTick(GridSnapshot grid, IReadOnlyList<Event> events)
        {
            snapshotChannel.Writer.TryWrite(grid);
            eventChannel.Writer.TryWrite(events);
        }

        void OnClosed(Exception? error)
        {
            snapshotChannel.Writer.TryComplete();
            eventChannel.Writer.TryComplete();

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
        }

        bool subscribed = false;

        try
        {
            int playerId = await AuthenticateAsync(serverUrl, email, password, stoppingToken);

            connection.LeaderboardReceived += OnLeaderboard;
            connection.MessageReceived += OnMessage;
            connection.TickReceived += OnTick;
            connection.Closed += OnClosed;
            subscribed = true;

            await connection.ConnectAsync(serverUrl, stoppingToken);

            for (int i = 0; i < 10; i++)
            {
                await connection.SpawnAsync(stoppingToken);
            }

            await ProcessTicksAsync(snapshotChannel.Reader, eventChannel.Reader, playerId, stoppingToken);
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
            if (subscribed)
            {
                connection.LeaderboardReceived -= OnLeaderboard;
                connection.MessageReceived -= OnMessage;
                connection.TickReceived -= OnTick;
                connection.Closed -= OnClosed;
            }

            snapshotChannel.Writer.TryComplete();
            eventChannel.Writer.TryComplete();

            if (connection.State != ConnectionState.Disconnected)
            {
                try
                {
                    await connection.DisconnectAsync(CancellationToken.None);
                }
                catch
                {
                    // Best-effort shutdown.
                }
            }
        }
    }

    private async Task<int> AuthenticateAsync(
        string serverUrl, string email, string password, CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Auth:Email and Auth:Password must be non-empty.");

        try
        {
            await auth.LoginAsync(serverUrl, email, password, stoppingToken);
        }
        catch (HttpRequestException ex) when (
            ex.StatusCode == HttpStatusCode.Unauthorized &&
            !ex.Message.Contains("locked out", StringComparison.OrdinalIgnoreCase))
        {
            await auth.RegisterAsync(serverUrl, email, password, stoppingToken);
            await auth.LoginAsync(serverUrl, email, password, stoppingToken);
        }

        var (_, playerId) = await auth.GetMeAsync(stoppingToken);
        return playerId;
    }

    private async Task ProcessTicksAsync(
        ChannelReader<GridSnapshot> snapshotReader,
        ChannelReader<IReadOnlyList<Event>> eventReader,
        int playerId,
        CancellationToken stoppingToken)
    {
        var monotonicCounter = 0;
        var orchestrator = new EntityOrchestrator(playerId, (entityId, ex) =>
        {
            logger.LogError("Error in strategy for entity {EntityId}: {Message}", entityId, ex.Message);
        });

        await foreach (var grid in snapshotReader.ReadAllAsync(stoppingToken))
        {
            var events = new List<Event>();
            while (eventReader.TryRead(out var batch))
            {
                events.AddRange(batch);
            }

            foreach (var ended in events.OfType<MatchEnded>())
            {
                var outcome = ended.WinnerIds switch
                {
                    [var id] when id > 0 => $"Player {id}",
                    { Length: > 1 } ids => $"Draw ({string.Join(", ", ids)})",
                    _ => "No winner"
                };
                Console.WriteLine($"[Match {ended.MatchId} ended at tick {ended.Tick}] Winner: {outcome}");
            }

            foreach (var joined in events
                .OfType<EntityJoined>()
                .Where(joined => joined.PlayerId == playerId))
            {
                IEntityStrategy strategy = CreateStrategy(monotonicCounter++);
                orchestrator.AssignStrategy(joined.EntityId, strategy);
                Console.WriteLine($"Assigned strategy to entity {joined.EntityId}");
            }

            var decisions = orchestrator.NextDecisions(grid, events);

            foreach (var decision in decisions)
            {
                if (connection.State != ConnectionState.Connected || stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    switch (decision)
                    {
                        case MoveDecision move:
                            await connection.MoveAsync(move.EntityId, move.Direction, stoppingToken);
                            break;

                        case AttackDecision attack:
                            await connection.AttackAsync(attack.EntityId, attack.Direction, stoppingToken);
                            break;

                        case SkipDecision skip:
                            await connection.SkipAsync(skip.EntityId, stoppingToken);
                            break;
                    }
                }
                catch (InvalidOperationException)
                {
                    break;
                }
            }
        }
    }



    private static IEntityStrategy CreateStrategy(int counter)
    {
        var index = Random.Shared.Next(BuiltInStrategies.All.Count);
        var strategy = BuiltInStrategies.All[index].Create();
        Console.WriteLine($"Creating {strategy.GetType().Name} for entity {counter}");
        return strategy;
    }
}
