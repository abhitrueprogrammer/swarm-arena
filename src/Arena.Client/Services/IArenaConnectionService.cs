using Arena.Contracts;

public interface IArenaConnectionService: IAsyncDisposable
{
    ConnectionState State { get; }
    event Action<ConnectionState>? StateChanged;
    event Action<Exception?>? Closed;
    event Action <GridSnapshot, IReadOnlyList<Event>>? TickReceived;
    event Action<LeaderboardEntry[]>? LeaderboardReceived;

    event Action<string>? MessageReceived;

    Task SpawnAsync( CancellationToken ct = default);
    Task ConnectAsync(string serverUrl,CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);

    Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default);
    Task AttackAsync(int entityID, Direction direction, CancellationToken ct = default);

    Task SkipAsync(int entityID, CancellationToken ct = default);
}