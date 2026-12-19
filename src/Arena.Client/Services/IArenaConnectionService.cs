using Arena.Contracts;

/// <summary>
/// Manages the SignalR connection to the Arena hub, surfaces server broadcasts,
/// and dispatches entity commands.
/// </summary>
public interface IArenaConnectionService: IAsyncDisposable
{
    /// <summary>
    /// Gets the current connection lifecycle state.
    /// </summary>
    ConnectionState State { get; }

    /// <summary>
    /// Raised whenever <see cref="State"/> changes.
    /// May be invoked on a SignalR background thread during reconnects or connection closure.
    /// </summary>
    event Action<ConnectionState>? StateChanged;

    /// <summary>
    /// Raised when the underlying hub connection closes, with the cause exception if any.
    /// </summary>
    event Action<Exception?>? Closed;

    /// <summary>
    /// Raised on each <c>OnTick</c> broadcast from the hub.
    /// Invoked synchronously on a SignalR background thread.
    /// </summary>
    event Action <GridSnapshot, IReadOnlyList<Event>>? TickReceived;

    /// <summary>
    /// Raised when the hub broadcasts an <c>OnLeaderboard</c> update.
    /// </summary>
    event Action<LeaderboardEntry[]>? LeaderboardReceived;

    /// <summary>
    /// Raised when the hub delivers a <c>ReceiveMessage</c> notification.
    /// </summary>
    event Action<string>? MessageReceived;

    /// <summary>
    /// Requests the server to spawn a new entity for the authenticated player.
    /// </summary>
    /// <param name="ct">Token to cancel the hub invocation.</param>
    /// <exception cref="InvalidOperationException">Thrown when not connected to the server.</exception>
    Task SpawnAsync( CancellationToken ct = default);

    /// <summary>
    /// Builds and starts a SignalR connection to <c>{serverUrl}/ArenaHub</c> with automatic reconnect.
    /// </summary>
    /// <param name="serverUrl">Base URL of the Arena server.</param>
    /// <param name="ct">Token to cancel the connection startup.</param>
    Task ConnectAsync(string serverUrl,CancellationToken ct = default);

    /// <summary>
    /// Stops and disposes the active hub connection without clearing authentication state.
    /// </summary>
    /// <param name="ct">Token to cancel stopping the hub connection.</param>
    Task DisconnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Sends a move command for an entity in the specified direction.
    /// </summary>
    /// <param name="entityID">Identifier of the entity to move.</param>
    /// <param name="direction">Direction to move.</param>
    /// <param name="ct">Token to cancel the hub invocation.</param>
    /// <exception cref="InvalidOperationException">Thrown when not connected to the server.</exception>
    Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default);

    /// <summary>
    /// Sends an attack command for an entity in the specified direction.
    /// </summary>
    /// <param name="entityID">Identifier of the attacking entity.</param>
    /// <param name="direction">Direction to attack.</param>
    /// <param name="ct">Token to cancel the hub invocation.</param>
    /// <exception cref="InvalidOperationException">Thrown when not connected to the server.</exception>
    Task AttackAsync(int entityID, Direction direction, CancellationToken ct = default);

    /// <summary>
    /// Sends a skip command for an entity on the current tick.
    /// </summary>
    /// <param name="entityID">Identifier of the entity skipping its action.</param>
    /// <param name="ct">Token to cancel the hub invocation.</param>
    /// <exception cref="InvalidOperationException">Thrown when not connected to the server.</exception>
    Task SkipAsync(int entityID, CancellationToken ct = default);
}