
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;

public class ArenaConnectionService(ILogger<ArenaConnectionService> logger, IArenaAuthService authService) : IArenaConnectionService
{
    private HubConnection? _connection;
    private ConnectionState _state = ConnectionState.Disconnected;
    public ConnectionState State => _state;

    public event Action<ConnectionState>? StateChanged;
    public event Action<Exception?>? Closed;
    public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
    public event Action<LeaderboardEntry[]>? LeaderboardReceived;
    public event Action<string>? MessageReceived;
    public async Task ConnectAsync(string serverUrl, CancellationToken ct = default)
    {
        _connection = new HubConnectionBuilder()
   .WithUrl(serverUrl.TrimEnd('/') + "/ArenaHub", o => o.AccessTokenProvider = () => authService.GetAccessTokenAsync(CancellationToken.None))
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
            _connection = null;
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
        if (_connection is null)
            throw new InvalidOperationException("Not connected to the server.");

        await RequireConnection().InvokeAsync(
   "Attack",
   entityID,
   direction,
   ct);
    }
    public async Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default)
    {
        if (_connection is null)
            throw new InvalidOperationException("Not connected to the server.");

        await RequireConnection().InvokeAsync(
    "Move",
    entityID,
    direction,
    ct);
    }
    public async Task SkipAsync(int entityID, CancellationToken ct = default)
    {

        await RequireConnection().InvokeAsync(
            "Skip",
            entityID,
            ct);
    }
    public async Task SpawnAsync(CancellationToken ct = default)
    {

        await RequireConnection().InvokeAsync("SpawnEntity", ct);
    }



    // not logout, just disconnect from the hub. Logout is handled by the auth service.
    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_connection is not null)
        {
            ChangeState(ConnectionState.Disconnected);
            await _connection.StopAsync(ct);
            await DisposeAsync();
        }


    }

    public ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            ChangeState(ConnectionState.Disconnected);
            _connection.DisposeAsync();
        }
        _connection = null;
        return ValueTask.CompletedTask;
    }
    private void ChangeState(ConnectionState newState)
    {
        _state = newState;
        StateChanged?.Invoke(newState);
    }
    // Helper to make sure we have a connection before invoking methods on it. This is used in the public methods that call the hub.    
    private HubConnection RequireConnection() =>
        _connection ?? throw new InvalidOperationException("Not connected to the server.");

}