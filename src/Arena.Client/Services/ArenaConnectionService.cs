
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;

public class ArenaConnectionService(ILogger<ArenaConnectionService> logger, ArenaAuthService authService, HttpClient httpClient) : IArenaConnectionService
{
    private ConnectionState _state = ConnectionState.Disconnected;

    public ConnectionState State => throw new NotImplementedException();

    public event Action<ConnectionState>? StateChanged;
    public event Action<Exception?>? Closed;
    public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
    public event Action<LeaderboardEntry[]>? LeaderboardReceived;
    public event Action<string>? MessageReceived;

    public Task AttackAsync(int entityID, Direction direction, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task ConnectAsync(string hubUrl, CancellationToken ct = default)
    {
        var connection = new HubConnectionBuilder()
    .WithUrl(hubUrl, o => o.AccessTokenProvider = () => authService.GetAccessTokenAsync(ct))
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
    })
    .WithAutomaticReconnect()
    .Build();
        return connection.StartAsync(ct);
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public ValueTask DisposeAsync()
    {
        throw new NotImplementedException();
    }

    public Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task SkipAsync(int entityID, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task SpawnAsync(CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }
}