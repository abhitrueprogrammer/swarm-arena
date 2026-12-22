using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Tests;

public sealed class EntityRosterViewModelTests
{
    private sealed class FakeArenaConnectionService : IArenaConnectionService
    {
        private ConnectionState _state = ConnectionState.Connected;

        public ConnectionState State => _state;

        public event Action<ConnectionState>? StateChanged;
        public event Action<Exception?>? Closed { add { } remove { } }
        public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived { add { } remove { } }
        public event Action<LeaderboardEntry[]>? LeaderboardReceived { add { } remove { } }
        public event Action<string>? MessageReceived { add { } remove { } }

        public int SpawnCalls { get; private set; }
        public Func<CancellationToken, Task>? OnSpawnAsync { get; set; }

        public void SetState(ConnectionState state)
        {
            _state = state;
            StateChanged?.Invoke(state);
        }

        public Task SpawnAsync(CancellationToken ct = default)
        {
            SpawnCalls++;
            return OnSpawnAsync is not null ? OnSpawnAsync(ct) : Task.CompletedTask;
        }

        public Task ConnectAsync(string serverUrl, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default) => Task.CompletedTask;
        public Task AttackAsync(int entityID, Direction direction, CancellationToken ct = default) => Task.CompletedTask;
        public Task SkipAsync(int entityID, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static StrategyRegistry CreateDefaultRegistry() =>
        new(
        [
            new StrategyDescriptor("hunter", "Hunter", "BuiltIn", () => new HunterStrategy()),
            new StrategyDescriptor("random-walker", "Random Walker", "BuiltIn", () => new RandomWalkerStrategy())
        ]);

    private static (EntityRosterViewModel Roster, ArenaViewModel Arena, FakeArenaConnectionService Connection, BotRunnerService Runner)
        CreateSut(ConnectionState initialState = ConnectionState.Connected, bool isSpectatorOnly = false, StrategyRegistry? registry = null)
    {
        var effectiveRegistry = registry ?? CreateDefaultRegistry();
        var connection = new FakeArenaConnectionService();
        connection.SetState(initialState);
        var arena = new ArenaViewModel(connection);
        var runner = new BotRunnerService(connection, effectiveRegistry);
        var roster = new EntityRosterViewModel(arena, connection, effectiveRegistry, runner)
        {
            IsSpectatorOnly = isSpectatorOnly
        };
        return (roster, arena, connection, runner);
    }

    private static OwnedEntityState MakeOwnedEntity(int id) => new() { EntityId = id, IsAlive = true, Health = 100 };

    [Fact]
    public async Task InitialState_ExposesRegistryStrategiesAndDefaultBulkStrategy()
    {
        var registry = CreateDefaultRegistry();
        var (roster, _, _, runner) = CreateSut(registry: registry);
        await using var _ = runner;

        Assert.Equal(10, EntityRosterViewModel.MaxOwnedEntities);
        Assert.Empty(roster.OwnedEntities);
        Assert.Equal(0, roster.OwnedCount);
        Assert.Equal("hunter", roster.DefaultStrategyId);
        Assert.Same(registry.Strategies, roster.Strategies);
        Assert.NotNull(roster.SelectedBulkStrategy);
        Assert.Equal("hunter", roster.SelectedBulkStrategy!.Id);
        Assert.False(roster.IsSpectatorOnly);
        Assert.False(runner.IsSuppressed);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));
        Assert.True(roster.FillToTenCommand.CanExecute(null));
    }

    [Fact]
    public async Task InitialState_WhenDefaultStrategyMissing_FallsBackToFirstStrategy()
    {
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("random-walker", "Random Walker", "BuiltIn", () => new RandomWalkerStrategy())
        ]);

        var (roster, _, _, runner) = CreateSut(registry: registry);
        await using var _ = runner;

        Assert.NotNull(roster.SelectedBulkStrategy);
        Assert.Equal("random-walker", roster.SelectedBulkStrategy!.Id);
    }

    [Fact]
    public async Task InitialState_WhenSpectatorOnly_SyncsBotRunnerIsSuppressed()
    {
        var (roster, _, _, runner) = CreateSut(isSpectatorOnly: true);
        await using var _ = runner;

        Assert.True(roster.IsSpectatorOnly);
        Assert.True(runner.IsSuppressed);
    }

    [Fact]
    public async Task TogglingIsSpectatorOnly_SyncsBotRunnerIsSuppressed()
    {
        var (roster, _, _, runner) = CreateSut(isSpectatorOnly: false);
        await using var _ = runner;

        Assert.False(runner.IsSuppressed);

        roster.IsSpectatorOnly = true;
        Assert.True(runner.IsSuppressed);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));

        roster.IsSpectatorOnly = false;
        Assert.False(runner.IsSuppressed);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));
        Assert.True(roster.FillToTenCommand.CanExecute(null));
    }

    [Fact]
    public async Task SpawnOneCommand_EnforcesTenEntityCap_WithPendingSpawns()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        for (var i = 0; i < 10; i++)
        {
            Assert.True(roster.SpawnOneCommand.CanExecute(null));
            await roster.SpawnOneCommand.ExecuteAsync(null);
        }

        Assert.Equal(10, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));

        // Calling beyond the cap must be a no-op.
        await roster.SpawnOneCommand.ExecuteAsync(null);
        await roster.SpawnOneAsync();
        Assert.Equal(10, connection.SpawnCalls);
    }

    [Fact]
    public async Task SpawnOneCommand_EnforcesTenEntityCap_WithOwnedPlusPending()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        for (var i = 1; i <= 7; i++)
        {
            roster.OwnedEntities.Add(MakeOwnedEntity(i));
        }

        Assert.Equal(7, roster.OwnedCount);

        for (var i = 0; i < 3; i++)
        {
            await roster.SpawnOneCommand.ExecuteAsync(null);
        }

        Assert.Equal(3, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));

        await roster.SpawnOneAsync();
        Assert.Equal(3, connection.SpawnCalls);
    }

    [Fact]
    public async Task SpawnOneCommand_AllowsConcurrentQueuedSpawnsWhileInFlight()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;
        connection.OnSpawnAsync = _ => gate.Task;

        var first = roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));

        var second = roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(2, connection.SpawnCalls);

        gate.SetResult();
        await Task.WhenAll(first, second);
    }

    [Theory]
    [InlineData(ConnectionState.Disconnected)]
    [InlineData(ConnectionState.Connecting)]
    [InlineData(ConnectionState.Reconnecting)]
    [InlineData(ConnectionState.Disconnecting)]
    public async Task SpawnCommands_DisabledWhenNotConnected(ConnectionState state)
    {
        var (roster, _, connection, runner) = CreateSut(initialState: state);
        await using var _ = runner;

        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));

        await roster.SpawnOneAsync();
        await roster.FillToTenAsync();

        Assert.Equal(0, connection.SpawnCalls);
    }

    [Fact]
    public async Task SpawnCommands_DisabledWhenSpectatorOnly()
    {
        var (roster, _, connection, runner) = CreateSut(isSpectatorOnly: true);
        await using var _ = runner;

        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));

        await roster.SpawnOneAsync();
        await roster.FillToTenAsync();

        Assert.Equal(0, connection.SpawnCalls);
    }

    [Fact]
    public async Task SpawnCommands_CanExecuteUpdatesOnStateAndSpectatorAndOwnedChanges()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        var spawnOneCanExecuteChanges = 0;
        var fillToTenCanExecuteChanges = 0;
        roster.SpawnOneCommand.CanExecuteChanged += (_, _) => spawnOneCanExecuteChanges++;
        roster.FillToTenCommand.CanExecuteChanged += (_, _) => fillToTenCanExecuteChanges++;

        roster.IsSpectatorOnly = true;
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));

        roster.IsSpectatorOnly = false;
        Assert.True(roster.SpawnOneCommand.CanExecute(null));

        connection.SetState(ConnectionState.Disconnected);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));

        connection.SetState(ConnectionState.Connected);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));

        var ownedCountNotifications = 0;
        roster.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EntityRosterViewModel.OwnedCount))
            {
                ownedCountNotifications++;
            }
        };

        for (var i = 1; i <= 10; i++)
        {
            roster.OwnedEntities.Add(MakeOwnedEntity(i));
        }

        Assert.Equal(10, ownedCountNotifications);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));
        Assert.True(spawnOneCanExecuteChanges > 0);
        Assert.True(fillToTenCanExecuteChanges > 0);
    }

    [Fact]
    public async Task SpawnOneAsync_WhenSpawnThrowsSynchronously_DoesNotCrashAndReleasesPendingSlot()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        for (var i = 1; i <= 9; i++)
        {
            roster.OwnedEntities.Add(MakeOwnedEntity(i));
        }

        var shouldThrow = true;
        connection.OnSpawnAsync = _ =>
        {
            if (shouldThrow)
            {
                throw new InvalidOperationException("hub send failed");
            }

            return Task.CompletedTask;
        };

        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(1, connection.SpawnCalls);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));

        shouldThrow = false;
        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(2, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
    }

    [Fact]
    public async Task SpawnOneAsync_WhenSpawnFaultsAsynchronously_DoesNotCrashAndReleasesPendingSlot()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        for (var i = 1; i <= 9; i++)
        {
            roster.OwnedEntities.Add(MakeOwnedEntity(i));
        }

        var shouldFault = true;
        connection.OnSpawnAsync = _ => shouldFault
            ? Task.FromException(new InvalidOperationException("async hub failure"))
            : Task.CompletedTask;

        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(1, connection.SpawnCalls);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));

        shouldFault = false;
        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(2, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
    }

    [Fact]
    public async Task FillToTenCommand_SpawnsExactlyTenWhenEmpty()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        await roster.FillToTenCommand.ExecuteAsync(null);

        Assert.Equal(10, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));
    }

    [Fact]
    public async Task FillToTenCommand_AccountsForOwnedEntitiesAndPendingSpawns()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        for (var i = 1; i <= 3; i++)
        {
            roster.OwnedEntities.Add(MakeOwnedEntity(i));
        }

        var callIndex = 0;
        connection.OnSpawnAsync = _ =>
        {
            callIndex++;
            return callIndex <= 2 ? gate.Task : Task.CompletedTask;
        };

        var pending1 = roster.SpawnOneCommand.ExecuteAsync(null);
        var pending2 = roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(2, connection.SpawnCalls);

        // 3 owned + 2 pending = 5 remaining.
        await roster.FillToTenCommand.ExecuteAsync(null);
        Assert.Equal(7, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));

        gate.SetResult();
        await Task.WhenAll(pending1, pending2);
    }

    [Fact]
    public async Task FillToTenCommand_WhenSomeSpawnsFail_DoesNotInfiniteLoopAndReleasesFailedSlots()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        // First 3 fail, remaining succeed.
        var attempts = 0;
        connection.OnSpawnAsync = _ =>
        {
            attempts++;
            return attempts <= 3
                ? Task.FromException(new InvalidOperationException("transient error"))
                : Task.CompletedTask;
        };

        await roster.FillToTenCommand.ExecuteAsync(null);
        Assert.Equal(10, connection.SpawnCalls);
        // 7 succeeded so 3 slots remain available.
        Assert.True(roster.SpawnOneCommand.CanExecute(null));
        Assert.True(roster.FillToTenCommand.CanExecute(null));

        await roster.FillToTenCommand.ExecuteAsync(null);
        Assert.Equal(13, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));
    }

    [Fact]
    public async Task FillToTenCommand_StopsIfDisconnectedMidLoop()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        connection.OnSpawnAsync = _ =>
        {
            if (connection.SpawnCalls == 4)
            {
                connection.SetState(ConnectionState.Disconnected);
            }

            return Task.CompletedTask;
        };

        await roster.FillToTenCommand.ExecuteAsync(null);

        Assert.Equal(4, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.FillToTenCommand.CanExecute(null));
    }

    [Fact]
    public async Task FillToTenCommand_StopsIfOwnedEntitiesReachCapMidLoop()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        connection.OnSpawnAsync = _ =>
        {
            roster.OwnedEntities.Add(MakeOwnedEntity(connection.SpawnCalls));
            return Task.CompletedTask;
        };

        await roster.FillToTenCommand.ExecuteAsync(null);

        // Each call adds 1 owned entity AND holds 1 pending slot, so after 5 spawns
        // OwnedCount (5) + _pendingSpawns (5) == 10 and the loop stops.
        Assert.Equal(5, connection.SpawnCalls);
        Assert.False(roster.FillToTenCommand.CanExecute(null));
    }
}
