using Arena.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arena.Client.Tests;

public sealed class ArenaConnectionServiceTests
{
    private sealed class StubAuthService : IArenaAuthService
    {
        public Task<bool> PingAsync(string serverUrl, CancellationToken ct = default) => Task.FromResult(true);
        public Task RegisterAsync(string serverUrl, string email, string password, CancellationToken ct = default) => Task.CompletedTask;
        public Task<AuthSession> LoginAsync(string serverUrl, string email, string password, CancellationToken ct = default) =>
            Task.FromResult(new AuthSession("token", "refresh", DateTimeOffset.UtcNow.AddHours(1)));
        public Task<string?> GetAccessTokenAsync(CancellationToken ct = default) => Task.FromResult<string?>("token");
        public Task<(string Username, int PlayerId)> GetMeAsync(CancellationToken ct = default) => Task.FromResult(("user", 1));
        public Task LogoutAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private static ArenaConnectionService CreateService() =>
        new(NullLogger<ArenaConnectionService>.Instance, new StubAuthService());

    [Fact]
    public async Task InitialState_IsDisconnected()
    {
        await using var sut = CreateService();

        Assert.Equal(ConnectionState.Disconnected, sut.State);
    }

    [Fact]
    public async Task HubActions_WhenDisconnected_ThrowInvalidOperationException()
    {
        await using var sut = CreateService();
        var ct = CancellationToken.None;

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SpawnAsync(ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.MoveAsync(1, Direction.Up, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.AttackAsync(1, Direction.Right, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SkipAsync(1, ct));
    }

    [Fact]
    public async Task DisconnectAndDispose_WhenDisconnected_DoNotThrowAndRemainDisconnected()
    {
        var sut = CreateService();

        await sut.DisconnectAsync(CancellationToken.None);
        Assert.Equal(ConnectionState.Disconnected, sut.State);

        await sut.DisposeAsync();
        await sut.DisposeAsync();
        Assert.Equal(ConnectionState.Disconnected, sut.State);
    }

    [Fact]
    public async Task ConnectAsync_WhenCancelled_ResetsStateToDisconnectedAndClearsConnection()
    {
        await using var sut = CreateService();
        var states = new List<ConnectionState>();
        sut.StateChanged += states.Add;

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sut.ConnectAsync("http://localhost:5000/", cts.Token));

        Assert.Equal(ConnectionState.Disconnected, sut.State);
        Assert.Equal([ConnectionState.Connecting, ConnectionState.Disconnected], states);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SpawnAsync(CancellationToken.None));
    }
}
