
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;

public class ArenaConnectionService(ILogger<ArenaConnectionService> logger, ArenaAuthService authService, HttpClient httpClient) : IArenaConnectionService
{
    private HubConnection? _connection;
    private ConnectionState _state = ConnectionState.Disconnected;

    public ConnectionState State => _state;

    public event Action<ConnectionState>? StateChanged;
    public event Action<Exception?>? Closed;
    public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
    public event Action<LeaderboardEntry[]>? LeaderboardReceived;
    public event Action<string>? MessageReceived;
    public async Task ConnectAsync(string hubUrl, CancellationToken ct = default)
    {
        _connection = new HubConnectionBuilder()
   .WithUrl(hubUrl, o => o.AccessTokenProvider = () => authService.GetAccessTokenAsync(ct))
   .ConfigureLogging(logging =>
   {
       logging.SetMinimumLevel(LogLevel.Information);
   })
   .WithAutomaticReconnect()
   .Build();

        AddConnectionInstructions(_connection, ct);
        ChangeState(ConnectionState.Connecting);
        try
        {
            await _connection.StartAsync(ct);
            ChangeState(ConnectionState.Connected);
        }
        catch
        {
            await _connection.DisposeAsync();
            ChangeState(ConnectionState.Disconnected);
            throw;
        }
    }
    void AddConnectionInstructions(HubConnection connection, CancellationToken stoppingToken)
    {

        connection.Reconnecting += _ =>
        {
            ChangeState(ConnectionState.Reconnecting);
            return Task.CompletedTask;
        };

        connection.Reconnected += _ =>
        {
            ChangeState(ConnectionState.Connected);
            return Task.CompletedTask;
        };

        connection.Closed += ex =>
        {
            ChangeState(ConnectionState.Disconnected);
            Closed?.Invoke(ex);
            return Task.CompletedTask;
        };
        connection.On<LeaderboardEntry[]>("OnLeaderboard", top5 =>
        {
            LeaderboardReceived?.Invoke(top5);
        });

        connection.On<string>("ReceiveMessage", message =>
        {
            MessageReceived?.Invoke(message);
        });

        connection.On<GridSnapshot, IReadOnlyList<Event>>(
            "OnTick",
             (grid, events) =>
            {
                TickReceived?.Invoke(grid, events);
            });
    }
    public async Task AttackAsync(int entityID, Direction direction, CancellationToken ct = default)
    {

        await _connection.InvokeAsync(
   "Attack",
   entityID,
   direction,
   ct);
    }
    public async Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default)
    {
        await _connection.InvokeAsync(
    "Move",
    entityID,
    direction,
    ct);
    }
    public async Task SkipAsync(int entityID, CancellationToken ct = default)
    {
        await _connection.InvokeAsync(
            "Skip",
            entityID,
            ct);
    }
    public async Task SpawnAsync(CancellationToken ct = default)
    {
        await _connection.InvokeAsync("SpawnEntity", ct);
    }



    public Task DisconnectAsync(CancellationToken ct = default)
    {
        authService.Logout();
        ChangeState(ConnectionState.Disconnected);
        return _connection.StopAsync(ct);
    }

    public ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            ChangeState(ConnectionState.Disconnected);
            return _connection.DisposeAsync();
        }
        return ValueTask.CompletedTask;
    }
    private void ChangeState(ConnectionState newState)
    {
        _state = newState;
        StateChanged?.Invoke(newState);
    }

}