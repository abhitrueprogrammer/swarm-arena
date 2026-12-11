using Arena.Contracts;

public interface IArenaConnectionService: IAsyncDisposable
{
    ConnectionState State { get; }
    event Action<ConnectionState> StateChanged;
    event Action<Exception>? Closed;
    event Action <GridSnapshot, IReadOnlyList<Event>>? SnapshotReceived;
    event Action<LeaderboardEntry>? LeaderboardReceived;

    event Action<string>? MessageReceived;

    Task ConnectAsync(string serverUrl, string accessToken, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);

    Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default);
    Task AttackAsync(int entityID, Direction direction, CancellationToken ct = default);

    Task SkipAsync(int entityID, CancellationToken ct = default);
}