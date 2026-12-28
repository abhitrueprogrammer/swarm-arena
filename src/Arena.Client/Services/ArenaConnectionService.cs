
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;

/// <summary>
/// SignalR-backed implementation of <see cref="IArenaConnectionService"/> that authenticates
/// hub connections via <see cref="IArenaAuthService"/> and forwards hub broadcasts and commands.
/// </summary>
public class ArenaConnectionService(ILogger<ArenaConnectionService> logger, IArenaAuthService authService) : IArenaConnectionService
{
    private HubConnection? _connection;
    private ConnectionState _state = ConnectionState.Disconnected;

    /// <inheritdoc />
    public ConnectionState State => _state;

    /// <inheritdoc />
    public event Action<ConnectionState>? StateChanged;

    /// <inheritdoc />
    public event Action<Exception?>? Closed;

    /// <inheritdoc />
    public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;

    /// <inheritdoc />
    public event Action<LeaderboardEntry[]>? LeaderboardReceived;

    /// <inheritdoc />
    public event Action<string>? MessageReceived;

    private CancellationTokenSource? _connectionCts;
    /// <summary>
    /// Connects to <c>/ArenaHub</c> on <paramref name="serverUrl"/> using bearer tokens from <see cref="IArenaAuthService"/>
    /// and enables automatic reconnect. Disposes the hub connection and resets <see cref="State"/> to
    /// <see cref="ConnectionState.Disconnected"/> if startup fails.
    /// </summary>
    /// <param name="serverUrl">Base URL of the Arena server.</param>
    /// <param name="ct">Token to cancel connection startup.</param>
    public async Task ConnectAsync(string serverUrl, CancellationToken ct = default)
    {
        CancelAndDisposeConnectionCts();
        var connectionCts = new CancellationTokenSource();
        _connectionCts = connectionCts;
        var token = connectionCts.Token;
        _connection = new HubConnectionBuilder()
   .WithUrl(serverUrl.TrimEnd('/') + "/ArenaHub", o => o.AccessTokenProvider = () => authService.GetAccessTokenAsync(token))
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
            CancelAndDisposeConnectionCts();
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
    /// <inheritdoc />
    public async Task AttackAsync(int entityId, Direction direction, CancellationToken ct = default)
    {
        if (_connection is null)
            throw new InvalidOperationException("Not connected to the server.");

        await RequireConnection().InvokeAsync(
   "Attack",
   entityId,
   direction,
   ct);
    }
    /// <inheritdoc />
    public async Task MoveAsync(int entityId, Direction direction, CancellationToken ct = default)
    {
        if (_connection is null)
            throw new InvalidOperationException("Not connected to the server.");

        await RequireConnection().InvokeAsync(
    "Move",
    entityId,
    direction,
    ct);
    }
    /// <inheritdoc />
    public async Task SkipAsync(int entityId, CancellationToken ct = default)
    {

        await RequireConnection().InvokeAsync(
            "Skip",
            entityId,
            ct);
    }
    /// <inheritdoc />
    public async Task SpawnAsync(CancellationToken ct = default)
    {

        await RequireConnection().InvokeAsync("SpawnEntity", ct);
    }



    // not logout, just disconnect from the hub. Logout is handled by the auth service.
    /// <inheritdoc />
    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        CancelAndDisposeConnectionCts();
        if (_connection is not null)
        {
            ChangeState(ConnectionState.Disconnected);
            await _connection.StopAsync(ct);
            await DisposeAsync();
        }


    }

    /// <summary>
    /// Disposes the underlying <see cref="HubConnection"/> if active and transitions <see cref="State"/>
    /// to <see cref="ConnectionState.Disconnected"/>.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        CancelAndDisposeConnectionCts();
        if (_connection is not null)
        {
            ChangeState(ConnectionState.Disconnected);
            await _connection.DisposeAsync();
            _connection = null;
        }
    }

    private void CancelAndDisposeConnectionCts()
    {
        var cts = Interlocked.Exchange(ref _connectionCts, null);
        if (cts is null) return;
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
        cts.Dispose();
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