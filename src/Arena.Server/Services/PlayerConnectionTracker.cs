using System.Threading.Channels;
using Arena.Contracts;

public sealed class PlayerConnectionTracker(
    ChannelWriter<Command> commandWriter,
    ILogger<PlayerConnectionTracker> logger,
    TimeSpan? gracePeriod = null,
    TimeSpan? pollInterval = null
) : BackgroundService
{
    public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(1);

    private readonly TimeSpan _gracePeriod = gracePeriod ?? DefaultGracePeriod;
    private readonly TimeSpan _pollInterval = pollInterval ?? DefaultPollInterval;

    private readonly Lock _lock = new(); //C# convention to name it lock, its used to ensure when disconnecting and connecting, the dictionary is not being modified by another thread.
    private readonly Dictionary<int, HashSet<string>> _allPlayerConnections = new();
    private readonly Dictionary<int, DateTimeOffset> _disconnectDeadlines = new();

    public void OnConnected(int playerId, string connectionId)
    {
        lock (_lock)
        {
            if (!_allPlayerConnections.TryGetValue(playerId, out var playerConnections))
            {
                playerConnections = [];
                _allPlayerConnections[playerId] = playerConnections;
            }

            playerConnections.Add(connectionId);

            if (_disconnectDeadlines.Remove(playerId))
            {
                logger.LogInformation(
                    "Player {PlayerId} reconnected; cancelled pending disconnect cleanup.",
                    playerId);
            }
        }
    }

    public void OnDisconnected(int playerId, string connectionId)
    {
        lock (_lock)
        {
            if (!_allPlayerConnections.TryGetValue(playerId, out var playerConnections) ||
                !playerConnections.Remove(connectionId) ||
                playerConnections.Count > 0)
            {
                return;
            }

            _allPlayerConnections.Remove(playerId);
            _disconnectDeadlines[playerId] = DateTimeOffset.UtcNow + _gracePeriod;

            logger.LogInformation(
                "Player {PlayerId} lost last connection; scheduling cleanup in {GracePeriodSeconds:0.##}s.",
                playerId,
                _gracePeriod.TotalSeconds);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_pollInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                List<int> expired = [];
                var now = DateTimeOffset.UtcNow;

                lock (_lock)
                {
                    if (_disconnectDeadlines.Count == 0)
                        continue;

                    foreach (var (playerId, deadline) in _disconnectDeadlines)
                    {
                        if (deadline <= now)
                            expired.Add(playerId);
                    }

                    foreach (var playerId in expired)
                        _disconnectDeadlines.Remove(playerId);
                }

                foreach (var playerId in expired)
                {
                    if (!commandWriter.TryWrite(new DisconnectPlayerCommand(playerId)))
                    {
                        logger.LogWarning(
                            "Could not enqueue DisconnectPlayerCommand for Player {PlayerId}; command channel unavailable.",
                            playerId);
                    }
                    else
                    {
                        logger.LogInformation(
                            "Disconnect grace period expired for Player {PlayerId}; enqueued entity cleanup.",
                            playerId);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown
        }
    }
}
