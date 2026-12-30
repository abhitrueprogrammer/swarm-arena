using System.Collections.Concurrent;
using Arena.Bot.Core;
using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Tests;

public sealed class EntityRosterViewModelTests
{
    private const int LocalPlayerId = 1;
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(2);

    private sealed class StubStrategy(Func<EntitySnapshot, EntityContext, BotDecision> decide) : IEntityStrategy
    {
        public int CallCount { get; private set; }

        public BotDecision Decide(EntitySnapshot entity, EntityContext context)
        {
            CallCount++;
            return decide(entity, context);
        }
    }

    private sealed class FakeArenaConnectionService : IArenaConnectionService
    {
        private ConnectionState _state = ConnectionState.Connected;

        public ConnectionState State => _state;

        public event Action<ConnectionState>? StateChanged;
        public event Action<Exception?>? Closed { add { } remove { } }
        public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
        public event Action<LeaderboardEntry[]>? LeaderboardReceived { add { } remove { } }
        public event Action<string>? MessageReceived { add { } remove { } }

        public int SpawnCalls { get; private set; }
        public Func<CancellationToken, Task>? OnSpawnAsync { get; set; }
        public ConcurrentQueue<(string Command, int EntityId, Direction? Direction)> Commands { get; } = new();
        private readonly ConcurrentQueue<(int ExpectedCount, TaskCompletionSource<int> Tcs)> _commandWaiters = new();
        private int _commandCount;

        public void SetState(ConnectionState state)
        {
            _state = state;
            StateChanged?.Invoke(state);
        }

        public void PublishTick(GridSnapshot grid, IReadOnlyList<Event>? events = null) =>
            TickReceived?.Invoke(grid, events ?? []);

        public Task WaitForCommandCountAsync(int expectedCount)
        {
            if (Volatile.Read(ref _commandCount) >= expectedCount)
            {
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            _commandWaiters.Enqueue((expectedCount, tcs));

            if (Volatile.Read(ref _commandCount) >= expectedCount)
            {
                tcs.TrySetResult(expectedCount);
            }

            return tcs.Task.WaitAsync(WaitTimeout);
        }

        private void RecordCommand(string command, int entityId, Direction? direction)
        {
            Commands.Enqueue((command, entityId, direction));
            var count = Interlocked.Increment(ref _commandCount);

            while (_commandWaiters.TryPeek(out var waiter) && count >= waiter.ExpectedCount)
            {
                if (_commandWaiters.TryDequeue(out var dequeued))
                {
                    dequeued.Tcs.TrySetResult(count);
                }
            }
        }

        public Task SpawnAsync(CancellationToken ct = default)
        {
            SpawnCalls++;
            return OnSpawnAsync is not null ? OnSpawnAsync(ct) : Task.CompletedTask;
        }

        public Task ConnectAsync(string serverUrl, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task MoveAsync(int entityId, Direction direction, CancellationToken ct = default)
        {
            RecordCommand("Move", entityId, direction);
            return Task.CompletedTask;
        }

        public Task AttackAsync(int entityId, Direction direction, CancellationToken ct = default)
        {
            RecordCommand("Attack", entityId, direction);
            return Task.CompletedTask;
        }

        public Task SkipAsync(int entityId, CancellationToken ct = default)
        {
            RecordCommand("Skip", entityId, null);
            return Task.CompletedTask;
        }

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

    private static OwnedEntityState MakeOwnedEntity(
        int id,
        EntityControlMode controlMode = EntityControlMode.Bot,
        string strategyId = "hunter",
        string? lastFaultMessage = null) => new()
    {
        EntityId = id,
        IsAlive = true,
        Health = 100,
        ControlMode = controlMode,
        StrategyId = strategyId,
        LastFaultMessage = lastFaultMessage
    };

    private static EntitySnapshot MakeSnapshotEntity(int id, int x, int y, int playerId = LocalPlayerId) =>
        new(id, playerId, x, y, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);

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
        Assert.True(roster.SpawnToMaxCommand.CanExecute(null));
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
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));

        roster.IsSpectatorOnly = false;
        Assert.False(runner.IsSuppressed);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));
        Assert.True(roster.SpawnToMaxCommand.CanExecute(null));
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
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));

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
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));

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
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));

        await roster.SpawnOneAsync();
        await roster.SpawnToMax();

        Assert.Equal(0, connection.SpawnCalls);
    }

    [Fact]
    public async Task SpawnCommands_DisabledWhenSpectatorOnly()
    {
        var (roster, _, connection, runner) = CreateSut(isSpectatorOnly: true);
        await using var _ = runner;

        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));

        await roster.SpawnOneAsync();
        await roster.SpawnToMax();

        Assert.Equal(0, connection.SpawnCalls);
    }

    [Fact]
    public async Task SpawnCommands_CanExecuteUpdatesOnStateAndSpectatorAndOwnedChanges()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        var spawnOneCanExecuteChanges = 0;
        var spawnToMaxCanExecuteChanges = 0;
        roster.SpawnOneCommand.CanExecuteChanged += (_, _) => spawnOneCanExecuteChanges++;
        roster.SpawnToMaxCommand.CanExecuteChanged += (_, _) => spawnToMaxCanExecuteChanges++;

        roster.IsSpectatorOnly = true;
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));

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
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));
        Assert.True(spawnOneCanExecuteChanges > 0);
        Assert.True(spawnToMaxCanExecuteChanges > 0);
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
    public async Task SpawnToMaxCommand_SpawnsExactlyTenWhenEmpty()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        await roster.SpawnToMaxCommand.ExecuteAsync(null);

        Assert.Equal(10, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));
    }

    [Fact]
    public async Task SpawnToMaxCommand_AccountsForOwnedEntitiesAndPendingSpawns()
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
        await roster.SpawnToMaxCommand.ExecuteAsync(null);
        Assert.Equal(7, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));

        gate.SetResult();
        await Task.WhenAll(pending1, pending2);
    }

    [Fact]
    public async Task SpawnToMaxCommand_WhenSomeSpawnsFail_DoesNotInfiniteLoopAndReleasesFailedSlots()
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

        await roster.SpawnToMaxCommand.ExecuteAsync(null);
        Assert.Equal(10, connection.SpawnCalls);
        // 7 succeeded so 3 slots remain available.
        Assert.True(roster.SpawnOneCommand.CanExecute(null));
        Assert.True(roster.SpawnToMaxCommand.CanExecute(null));

        await roster.SpawnToMaxCommand.ExecuteAsync(null);
        Assert.Equal(13, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));
    }

    [Fact]
    public async Task SpawnToMaxCommand_StopsIfDisconnectedMidLoop()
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

        await roster.SpawnToMaxCommand.ExecuteAsync(null);

        Assert.Equal(4, connection.SpawnCalls);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));
    }

    [Fact]
    public async Task SpawnToMaxCommand_StopsIfOwnedEntitiesReachCapMidLoop()
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        connection.OnSpawnAsync = _ =>
        {
            roster.OwnedEntities.Add(MakeOwnedEntity(connection.SpawnCalls));
            return Task.CompletedTask;
        };

        await roster.SpawnToMaxCommand.ExecuteAsync(null);

        // Each call adds 1 owned entity AND holds 1 pending slot, so after 5 spawns
        // OwnedCount (5) + _pendingSpawns (5) == 10 and the loop stops.
        Assert.Equal(5, connection.SpawnCalls);
        Assert.False(roster.SpawnToMaxCommand.CanExecute(null));
    }

    [Fact]
    public async Task SetEntityStrategy_WhenBotMode_PushesFreshInstancesAndUpdatesStrategyId()
    {
        var createdInstances = new ConcurrentQueue<StubStrategy>();
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("stub", "Stub", "Test", () =>
            {
                var instance = new StubStrategy((e, _) => new SkipDecision(e.Id));
                createdInstances.Enqueue(instance);
                return instance;
            })
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var entity = MakeOwnedEntity(1, EntityControlMode.Bot, strategyId: "hunter");
        roster.OwnedEntities.Add(entity);

        var snapshot = new GridSnapshot(32, 32, [MakeSnapshotEntity(1, 2, 2)]);

        roster.SetEntityStrategy(entity, "stub");
        Assert.Equal("stub", entity.StrategyId);
        Assert.Equal(EntityControlMode.Bot, entity.ControlMode);
        connection.PublishTick(snapshot);
        await connection.WaitForCommandCountAsync(1);

        roster.SetEntityStrategy(entity, "stub");
        connection.PublishTick(snapshot);
        await connection.WaitForCommandCountAsync(2);

        var instances = createdInstances.ToArray();
        Assert.Equal(2, instances.Length);
        Assert.NotSame(instances[0], instances[1]);
        Assert.Equal(1, instances[0].CallCount);
        Assert.Equal(1, instances[1].CallCount);
    }

    [Fact]
    public async Task SetEntityStrategy_WhenPaused_UpdatesStrategyIdWithoutPushingOrResuming()
    {
        var stubCreations = 0;
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("stub", "Stub", "Test", () =>
            {
                Interlocked.Increment(ref stubCreations);
                return new StubStrategy((e, _) => new MoveDecision(e.Id, Direction.Right));
            }),
            new StrategyDescriptor("healthy", "Healthy", "Test", () => new StubStrategy((e, _) => new SkipDecision(e.Id)))
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var paused = MakeOwnedEntity(1, EntityControlMode.Paused, strategyId: "healthy", lastFaultMessage: "previous fault");
        var active = MakeOwnedEntity(2, EntityControlMode.Bot, strategyId: "healthy");
        roster.OwnedEntities.Add(paused);
        roster.OwnedEntities.Add(active);
        roster.SetEntityStrategy(active, "healthy");

        roster.SetEntityStrategy(paused, "stub");

        Assert.Equal("stub", paused.StrategyId);
        Assert.Equal(EntityControlMode.Paused, paused.ControlMode);
        Assert.Equal("previous fault", paused.LastFaultMessage);
        Assert.Equal(0, Volatile.Read(ref stubCreations));

        connection.PublishTick(new GridSnapshot(32, 32, [MakeSnapshotEntity(1, 2, 2), MakeSnapshotEntity(2, 4, 4)]));
        await connection.WaitForCommandCountAsync(1);

        var command = Assert.Single(connection.Commands);
        Assert.Equal(("Skip", 2, (Direction?)null), command);
    }

    [Fact]
    public async Task ApplyBulkStrategyCommand_PushesFreshInstancePerBotAndKeepsPausedEntitiesPaused()
    {
        var createdInstances = new ConcurrentQueue<StubStrategy>();
        var stubDescriptor = new StrategyDescriptor("stub", "Stub", "Test", () =>
        {
            var instance = new StubStrategy((e, _) => new SkipDecision(e.Id));
            createdInstances.Enqueue(instance);
            return instance;
        });
        var registry = new StrategyRegistry([stubDescriptor]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var bot1 = MakeOwnedEntity(1, EntityControlMode.Bot);
        var bot2 = MakeOwnedEntity(2, EntityControlMode.Bot);
        var paused = MakeOwnedEntity(3, EntityControlMode.Paused, lastFaultMessage: "faulted earlier");
        bot1.IsChecked = true;
        bot2.IsChecked = true;
        paused.IsChecked = true;
        roster.OwnedEntities.Add(bot1);
        roster.OwnedEntities.Add(bot2);
        roster.OwnedEntities.Add(paused);

        roster.SelectedBulkStrategy = stubDescriptor;
        roster.ApplyBulkStrategyCommand.Execute(null);

        var instances = createdInstances.ToArray();
        Assert.Equal(2, instances.Length);
        Assert.NotSame(instances[0], instances[1]);

        Assert.Equal("stub", bot1.StrategyId);
        Assert.Equal("stub", bot2.StrategyId);
        Assert.Equal("stub", paused.StrategyId);
        Assert.Equal(EntityControlMode.Bot, bot1.ControlMode);
        Assert.Equal(EntityControlMode.Bot, bot2.ControlMode);
        Assert.Equal(EntityControlMode.Paused, paused.ControlMode);
        Assert.Equal("faulted earlier", paused.LastFaultMessage);

        connection.PublishTick(new GridSnapshot(32, 32,
        [
            MakeSnapshotEntity(1, 1, 1),
            MakeSnapshotEntity(2, 2, 2),
            MakeSnapshotEntity(3, 3, 3)
        ]));
        await connection.WaitForCommandCountAsync(2);

        Assert.Equal([1, 2], connection.Commands.Select(c => c.EntityId).OrderBy(id => id).ToArray());
    }

    [Fact]
    public async Task TogglePauseCommand_PausePreservesStrategyIdAndStopsCommands()
    {
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("move-right", "Move Right", "Test", () => new StubStrategy((e, _) => new MoveDecision(e.Id, Direction.Right))),
            new StrategyDescriptor("skip", "Skip", "Test", () => new StubStrategy((e, _) => new SkipDecision(e.Id)))
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var entity1 = MakeOwnedEntity(1, EntityControlMode.Bot);
        var entity2 = MakeOwnedEntity(2, EntityControlMode.Bot);
        roster.OwnedEntities.Add(entity1);
        roster.OwnedEntities.Add(entity2);
        roster.SetEntityStrategy(entity1, "move-right");
        roster.SetEntityStrategy(entity2, "skip");

        roster.TogglePauseCommand.Execute(entity1);

        Assert.Equal(EntityControlMode.Paused, entity1.ControlMode);
        Assert.Equal("move-right", entity1.StrategyId);

        connection.PublishTick(new GridSnapshot(32, 32, [MakeSnapshotEntity(1, 2, 2), MakeSnapshotEntity(2, 4, 4)]));
        await connection.WaitForCommandCountAsync(1);

        var command = Assert.Single(connection.Commands);
        Assert.Equal(("Skip", 2, (Direction?)null), command);
    }

    [Fact]
    public async Task TogglePauseCommand_ResumeClearsLastFaultMessageAndReappliesStrategy()
    {
        var stubCreations = 0;
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("stub", "Stub", "Test", () =>
            {
                Interlocked.Increment(ref stubCreations);
                return new StubStrategy((e, _) => new SkipDecision(e.Id));
            })
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var entity = MakeOwnedEntity(1, EntityControlMode.Paused, strategyId: "stub", lastFaultMessage: "boom");
        roster.OwnedEntities.Add(entity);

        roster.TogglePauseCommand.Execute(entity);

        Assert.Equal(EntityControlMode.Bot, entity.ControlMode);
        Assert.Equal("stub", entity.StrategyId);
        Assert.Null(entity.LastFaultMessage);
        Assert.Equal(1, Volatile.Read(ref stubCreations));

        connection.PublishTick(new GridSnapshot(32, 32, [MakeSnapshotEntity(1, 2, 2)]));
        await connection.WaitForCommandCountAsync(1);

        var command = Assert.Single(connection.Commands);
        Assert.Equal(("Skip", 1, (Direction?)null), command);
    }

    [Fact]
    public async Task TogglePauseCommand_WhenPausedWithBlankStrategyId_FallsBackToDefaultStrategy()
    {
        var (roster, _, _, runner) = CreateSut();
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var entity = MakeOwnedEntity(1, EntityControlMode.Paused, strategyId: "", lastFaultMessage: "boom");
        roster.OwnedEntities.Add(entity);

        roster.TogglePauseCommand.Execute(entity);

        Assert.Equal(EntityControlMode.Bot, entity.ControlMode);
        Assert.Equal(roster.DefaultStrategyId, entity.StrategyId);
        Assert.Null(entity.LastFaultMessage);
    }

    [Fact]
    public async Task StrategyFaulted_SetsLastFaultMessageAndPausedOnlyForFaultingEntity()
    {
        var expectedException = new InvalidOperationException("strategy boom");
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("faulty", "Faulty", "Test", () => new StubStrategy((_, _) => throw expectedException)),
            new StrategyDescriptor("healthy", "Healthy", "Test", () => new StubStrategy((e, _) => new SkipDecision(e.Id)))
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var faultTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StrategyFaulted += (_, _) => faultTcs.TrySetResult();

        var faulty = MakeOwnedEntity(1, EntityControlMode.Bot);
        var healthy = MakeOwnedEntity(2, EntityControlMode.Bot);
        roster.OwnedEntities.Add(faulty);
        roster.OwnedEntities.Add(healthy);
        roster.SetEntityStrategy(faulty, "faulty");
        roster.SetEntityStrategy(healthy, "healthy");

        var snapshot = new GridSnapshot(32, 32, [MakeSnapshotEntity(1, 2, 2), MakeSnapshotEntity(2, 4, 4)]);
        connection.PublishTick(snapshot);

        await faultTcs.Task.WaitAsync(WaitTimeout);
        await connection.WaitForCommandCountAsync(1);

        Assert.Equal(EntityControlMode.Paused, faulty.ControlMode);
        Assert.Equal("strategy boom", faulty.LastFaultMessage);
        Assert.Equal("faulty", faulty.StrategyId);

        Assert.Equal(EntityControlMode.Bot, healthy.ControlMode);
        Assert.Null(healthy.LastFaultMessage);

        // Next tick: only the healthy bot runs.
        connection.PublishTick(snapshot);
        await connection.WaitForCommandCountAsync(2);

        Assert.All(connection.Commands, cmd => Assert.Equal(("Skip", 2, (Direction?)null), cmd));
    }

    [Fact]
    public async Task SetEntityStrategy_And_TogglePause_WithNullEntity_AreNoOps()
    {
        var (roster, _, _, runner) = CreateSut();
        await using var _ = runner;

        roster.SetEntityStrategy(null, "hunter");
        roster.TogglePauseCommand.Execute(null);
    }

    private static GridSnapshot MakeTickSnapshot(int tick, params EntitySnapshot[] entities) =>
        new(32, 32, entities) { Tick = tick };

    private static EntitySnapshot MakeDetailedSnapshotEntity(
        int id,
        int x,
        int y,
        int playerId = LocalPlayerId,
        int health = 100,
        int attackPower = 10,
        int kills = 0,
        int deaths = 0) =>
        new(id, playerId, x, y, IsAlive: health > 0, Deaths: deaths, Kills: kills, Health: health, AttackPower: attackPower);

    [Fact]
    public async Task Lifecycle_EntityJoined_DeathCountdown_Respawn_Removed()
    {
        var (roster, arena, connection, runner) = CreateSut();
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;
        runner.Reset(LocalPlayerId);

        // Queue one pending spawn so EntityJoined verifies decrement.
        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(1, roster._pendingSpawns);

        // 1. EntityJoined + living snapshot at tick 100
        var joinedSnapshot = MakeTickSnapshot(
            100,
            MakeDetailedSnapshotEntity(id: 42, x: 3, y: 4, health: 100, attackPower: 15, kills: 0, deaths: 0));
        connection.PublishTick(joinedSnapshot, [new EntityJoined(100, 42, LocalPlayerId, 3, 4)]);
        arena.DrainPendingTicks();

        Assert.Equal(0, roster._pendingSpawns);
        var entity = Assert.Single(roster.OwnedEntities);
        Assert.Equal(42, entity.EntityId);
        Assert.Equal(3, entity.X);
        Assert.Equal(4, entity.Y);
        Assert.Equal(100, entity.Health);
        Assert.Equal(15, entity.AttackPower);
        Assert.True(entity.IsAlive);
        Assert.Null(entity.DiedAtTick);
        Assert.Equal(0, entity.RespawnSecondsRemaining);
        Assert.Equal(EntityControlMode.Bot, entity.ControlMode);
        Assert.Equal(roster.DefaultStrategyId, entity.StrategyId);

        // BotRunnerService received default strategy on join (runs on next tick after UI drain).
        connection.PublishTick(MakeTickSnapshot(
            101,
            MakeDetailedSnapshotEntity(id: 42, x: 3, y: 4, health: 100, attackPower: 15, kills: 0, deaths: 0)), []);
        arena.DrainPendingTicks();
        await connection.WaitForCommandCountAsync(1);
        Assert.Contains(connection.Commands, c => c.EntityId == 42);

        // 2. EntityDeathEvent at tick 120; victim is absent from GridSnapshot (server behavior).
        var deathSnapshot = MakeTickSnapshot(120);
        connection.PublishTick(deathSnapshot, [new EntityDeathEvent(120, 42, [99], LocalPlayerId, [2], victimX: 3, victimY: 4)]);
        arena.DrainPendingTicks();

        Assert.False(entity.IsAlive);
        Assert.Equal(0, entity.Health);
        Assert.Equal(120, entity.DiedAtTick);
        Assert.Equal(1, entity.Deaths); // ArenaViewModel increments Deaths immediately on EntityDeathEvent so standings stay accurate during respawn.
        Assert.Equal(3.0, entity.RespawnSecondsRemaining, precision: 5);

        // 3. Intermediate tick 150 while still dead -> 1.5s remaining.
        connection.PublishTick(MakeTickSnapshot(150), []);
        arena.DrainPendingTicks();

        Assert.False(entity.IsAlive);
        Assert.Equal(1.5, entity.RespawnSecondsRemaining, precision: 5);

        // 4. EntityRespawned at tick 180 with updated stats in GridSnapshot.
        var commandsBeforeRespawn = connection.Commands.Count;
        var respawnSnapshot = MakeTickSnapshot(
            180,
            MakeDetailedSnapshotEntity(id: 42, x: 9, y: 11, health: 100, attackPower: 15, kills: 1, deaths: 1));
        connection.PublishTick(respawnSnapshot, [new EntityRespawned(180, 42, 9, 11)]);
        arena.DrainPendingTicks();
        await connection.WaitForCommandCountAsync(commandsBeforeRespawn + 1);

        Assert.True(entity.IsAlive);
        Assert.Null(entity.DiedAtTick);
        Assert.Equal(0, entity.RespawnSecondsRemaining);
        Assert.Equal(9, entity.X);
        Assert.Equal(11, entity.Y);
        Assert.Equal(100, entity.Health);
        Assert.Equal(1, entity.Kills);
        Assert.Equal(1, entity.Deaths);

        // 5. EntityRemoved removes from roster and pauses entity in BotRunnerService.
        var commandsBeforeRemove = connection.Commands.Count;
        connection.PublishTick(MakeTickSnapshot(190), [new EntityRemoved(190, 42)]);
        arena.DrainPendingTicks();

        Assert.Empty(roster.OwnedEntities);

        // Even if entity 42 were somehow present on a later tick, its paused strategy emits nothing.
        var commandsAfterRemove = connection.Commands.Count;
        var healthy = MakeOwnedEntity(7, EntityControlMode.Bot);
        roster.OwnedEntities.Add(healthy);
        roster.SetEntityStrategy(healthy, "hunter");

        connection.PublishTick(
            MakeTickSnapshot(191, MakeDetailedSnapshotEntity(42, 9, 11), MakeDetailedSnapshotEntity(7, 1, 1)),
            []);
        await connection.WaitForCommandCountAsync(commandsAfterRemove + 1);

        var postRemoveCommands = connection.Commands.Skip(commandsBeforeRemove).ToList();
        Assert.DoesNotContain(postRemoveCommands, c => c.EntityId == 42);
    }

    [Fact]
    public async Task MatchEnded_ResetsAliveAndCountdown_KeepsEntitiesAndStrategies_AndNextSnapshotUpdatesStats()
    {
        var strategyCreations = 0;
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("hunter", "Hunter", "Test", () =>
            {
                Interlocked.Increment(ref strategyCreations);
                return new StubStrategy((e, _) => new SkipDecision(e.Id));
            })
        ]);

        var (roster, arena, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;
        runner.Reset(LocalPlayerId);

        // Join entity 10 and kill it before MatchEnded.
        var entity10Tick = MakeDetailedSnapshotEntity(10, 2, 3, health: 80, kills: 5, deaths: 2);
        connection.PublishTick(
            MakeTickSnapshot(10, entity10Tick),
            [new EntityJoined(10, 10, LocalPlayerId, 2, 3)]);
        arena.DrainPendingTicks();
        connection.PublishTick(MakeTickSnapshot(11, entity10Tick), []);
        arena.DrainPendingTicks();
        await connection.WaitForCommandCountAsync(1);

        var creationsBeforeMatchEnd = Volatile.Read(ref strategyCreations);

        connection.PublishTick(
            MakeTickSnapshot(20),
            [new EntityDeathEvent(20, 10, [99], LocalPlayerId, [2], victimX: 2, victimY: 3)]);
        arena.DrainPendingTicks();

        var entity = Assert.Single(roster.OwnedEntities);
        Assert.False(entity.IsAlive);
        Assert.Equal(20, entity.DiedAtTick);
        Assert.Equal(3.0, entity.RespawnSecondsRemaining, precision: 5);

        // MatchEnded resets alive/respawn state while keeping entity and strategy intact.
        connection.PublishTick(MakeTickSnapshot(30), [new MatchEnded(30, winnerIds: [2], matchId: 1)]);
        arena.DrainPendingTicks();

        Assert.Same(entity, Assert.Single(roster.OwnedEntities));
        Assert.True(entity.IsAlive);
        Assert.Null(entity.DiedAtTick);
        Assert.Equal(0, entity.RespawnSecondsRemaining);
        Assert.Equal("hunter", entity.StrategyId);
        Assert.Equal(EntityControlMode.Bot, entity.ControlMode);
        Assert.Equal(creationsBeforeMatchEnd, Volatile.Read(ref strategyCreations));

        // Next match snapshot overwrites stats without a new EntityJoined, and bot keeps running.
        var commandsBeforeNextMatch = connection.Commands.Count;
        connection.PublishTick(
            MakeTickSnapshot(1, MakeDetailedSnapshotEntity(10, 4, 5, health: 100, attackPower: 10, kills: 0, deaths: 0)),
            []);
        arena.DrainPendingTicks();
        await connection.WaitForCommandCountAsync(commandsBeforeNextMatch + 1);

        Assert.Equal(100, entity.Health);
        Assert.Equal(0, entity.Kills);
        Assert.Equal(0, entity.Deaths);
        Assert.Equal(4, entity.X);
        Assert.Equal(5, entity.Y);
        Assert.Equal(creationsBeforeMatchEnd, Volatile.Read(ref strategyCreations));
    }

    [Fact]
    public async Task TickReconciliation_ActionCancelledJoin_ReleasesPendingSlot()
    {
        var (roster, arena, connection, runner) = CreateSut();
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;

        for (var i = 0; i < EntityRosterViewModel.MaxOwnedEntities; i++)
        {
            await roster.SpawnOneCommand.ExecuteAsync(null);
        }

        Assert.False(roster.SpawnOneCommand.CanExecute(null));

        connection.PublishTick(
            MakeTickSnapshot(50),
            [new ActionCancelled(50, -1, LocalPlayerId, nameof(JoinCommand), "No free cells available for joining.")]);
        arena.DrainPendingTicks();

        Assert.Equal(EntityRosterViewModel.MaxOwnedEntities - 1, roster._pendingSpawns);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));
    }

    [Fact]
    public async Task TickReconciliation_ActionCancelledJoinFromOtherPlayer_DoesNotReleasePendingSlot()
    {
        var (roster, arena, connection, runner) = CreateSut();
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;

        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(1, roster._pendingSpawns);

        connection.PublishTick(
            MakeTickSnapshot(51),
            [new ActionCancelled(51, -1, LocalPlayerId + 1, nameof(JoinCommand), "Player owns maximum number of entities allowed")]);
        arena.DrainPendingTicks();

        Assert.Equal(1, roster._pendingSpawns);
    }

    [Fact]
    public async Task TickReconciliation_IgnoresOtherPlayers_AndAddsMissingLivingOwnedEntityFromSnapshot()
    {
        var (roster, arena, connection, runner) = CreateSut();
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;
        runner.Reset(LocalPlayerId);

        connection.PublishTick(
            MakeTickSnapshot(
                10,
                MakeDetailedSnapshotEntity(id: 50, x: 1, y: 2, playerId: 2, health: 100),
                MakeDetailedSnapshotEntity(id: 60, x: 7, y: 8, playerId: LocalPlayerId, health: 90, kills: 3, deaths: 1)),
            [new EntityJoined(10, 50, playerId: 2, 1, 2)]);
        arena.DrainPendingTicks();

        var owned = Assert.Single(roster.OwnedEntities);
        Assert.Equal(60, owned.EntityId);
        Assert.Equal(7, owned.X);
        Assert.Equal(8, owned.Y);
        Assert.Equal(90, owned.Health);
        Assert.Equal(3, owned.Kills);
        Assert.Equal(1, owned.Deaths);
        Assert.Equal(roster.DefaultStrategyId, owned.StrategyId);
        Assert.Equal(EntityControlMode.Bot, owned.ControlMode);

        // Next tick runs the strategy assigned from the snapshot.
        connection.PublishTick(
            MakeTickSnapshot(
                11,
                MakeDetailedSnapshotEntity(id: 50, x: 1, y: 2, playerId: 2, health: 100),
                MakeDetailedSnapshotEntity(id: 60, x: 7, y: 8, playerId: LocalPlayerId, health: 90, kills: 3, deaths: 1)),
            []);
        arena.DrainPendingTicks();
        await connection.WaitForCommandCountAsync(1);
        Assert.Contains(connection.Commands, c => c.EntityId == 60);
    }

    [Fact]
    public async Task OwnedEntities_WhenAlreadyAtMaxOwnedEntities_IgnoresExtraEntity()
    {
        var (roster, arena, connection, runner) = CreateSut();
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;
        runner.Reset(LocalPlayerId);

        var snapshots = Enumerable.Range(1, EntityRosterViewModel.MaxOwnedEntities)
            .Select(i => MakeDetailedSnapshotEntity(id: i, x: i, y: 1))
            .ToArray();
        connection.PublishTick(MakeTickSnapshot(10, snapshots), []);
        arena.DrainPendingTicks();

        Assert.Equal(EntityRosterViewModel.MaxOwnedEntities, roster.OwnedCount);

        connection.PublishTick(
            MakeTickSnapshot(11, [.. snapshots, MakeDetailedSnapshotEntity(id: 99, x: 0, y: 0)]),
            [new EntityJoined(11, 99, LocalPlayerId, 0, 0)]);
        arena.DrainPendingTicks();

        Assert.Equal(EntityRosterViewModel.MaxOwnedEntities, roster.OwnedCount);
        Assert.DoesNotContain(roster.OwnedEntities, e => e.EntityId == 99);
    }

    [Fact]
    public async Task Reconnect_ResyncsOwnedEntitiesFromNextSnapshot_AndHealsMissedRespawn()
    {
        var (roster, arena, connection, runner) = CreateSut();
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;
        runner.Reset(LocalPlayerId);

        // Entity 10 joins, then dies before reconnect.
        connection.PublishTick(
            MakeTickSnapshot(10, MakeDetailedSnapshotEntity(id: 10, x: 2, y: 2, health: 100)),
            [new EntityJoined(10, 10, LocalPlayerId, 2, 2)]);
        arena.DrainPendingTicks();

        connection.PublishTick(
            MakeTickSnapshot(20),
            [new EntityDeathEvent(20, 10, [99], LocalPlayerId, [2], victimX: 2, victimY: 2)]);
        arena.DrainPendingTicks();

        var existing = Assert.Single(roster.OwnedEntities);
        Assert.False(existing.IsAlive);
        Assert.Equal(20, existing.DiedAtTick);
        Assert.Equal(3.0, existing.RespawnSecondsRemaining, precision: 5);

        // Simulate Reconnecting -> Connected; EntityRespawned for 10 and EntityJoined for 20 were missed.
        connection.SetState(ConnectionState.Reconnecting);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));

        connection.SetState(ConnectionState.Connected);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));

        var postReconnectSnapshot = MakeTickSnapshot(
            120,
            MakeDetailedSnapshotEntity(id: 10, x: 5, y: 6, health: 90, kills: 2, deaths: 1),
            MakeDetailedSnapshotEntity(id: 20, x: 8, y: 9, health: 100, kills: 0, deaths: 0));
        connection.PublishTick(postReconnectSnapshot, []);
        arena.DrainPendingTicks();

        Assert.Equal(2, roster.OwnedCount);

        var healed = roster.OwnedEntities.Single(e => e.EntityId == 10);
        Assert.True(healed.IsAlive);
        Assert.Null(healed.DiedAtTick);
        Assert.Equal(0, healed.RespawnSecondsRemaining);
        Assert.Equal(5, healed.X);
        Assert.Equal(6, healed.Y);
        Assert.Equal(90, healed.Health);
        Assert.Equal(2, healed.Kills);
        Assert.Equal(1, healed.Deaths);

        var discovered = roster.OwnedEntities.Single(e => e.EntityId == 20);
        Assert.True(discovered.IsAlive);
        Assert.Equal(roster.DefaultStrategyId, discovered.StrategyId);
        Assert.Equal(EntityControlMode.Bot, discovered.ControlMode);

        // Next tick runs bots for both entities (including the newly discovered one).
        var commandsBefore = connection.Commands.Count;
        connection.PublishTick(postReconnectSnapshot with { Tick = 121 }, []);
        arena.DrainPendingTicks();
        await connection.WaitForCommandCountAsync(commandsBefore + 2);

        var emittedIds = connection.Commands.Skip(commandsBefore).Select(c => c.EntityId).ToHashSet();
        Assert.Contains(10, emittedIds);
        Assert.Contains(20, emittedIds);
    }

    [Theory]
    [InlineData(ConnectionState.Disconnected)]
    [InlineData(ConnectionState.Disconnecting)]
    public async Task ConnectionState_DisconnectedAndDisconnecting_ResetsPendingSpawns(ConnectionState targetState)
    {
        var (roster, _, connection, runner) = CreateSut();
        await using var _ = runner;

        for (var i = 0; i < EntityRosterViewModel.MaxOwnedEntities; i++)
        {
            await roster.SpawnOneCommand.ExecuteAsync(null);
        }

        Assert.Equal(EntityRosterViewModel.MaxOwnedEntities, roster._pendingSpawns);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));

        connection.SetState(targetState);
        Assert.Equal(0, roster._pendingSpawns);
        Assert.False(roster.SpawnOneCommand.CanExecute(null));

        connection.SetState(ConnectionState.Connected);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));
    }

    [Fact]
    public async Task ClearForLogout_ClearsOwnedEntities_ResetsPendingSpawns_AndResetsBotRunner()
    {
        var (roster, arena, connection, runner) = CreateSut();
        await using var _ = runner;
        arena.LocalPlayerId = LocalPlayerId;
        runner.Reset(LocalPlayerId);

        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Equal(1, roster._pendingSpawns);

        var snapshot = MakeTickSnapshot(10, MakeDetailedSnapshotEntity(id: 42, x: 3, y: 3));
        connection.PublishTick(snapshot, [new EntityJoined(10, 42, LocalPlayerId, 3, 3)]);
        arena.DrainPendingTicks();

        // Add another pending spawn so ClearForLogout must reset a non-zero counter.
        await roster.SpawnOneCommand.ExecuteAsync(null);
        Assert.Single(roster.OwnedEntities);
        Assert.Equal(1, roster._pendingSpawns);

        // Confirm bot runs before logout.
        connection.PublishTick(snapshot with { Tick = 11 }, []);
        await connection.WaitForCommandCountAsync(1);

        var commandsBeforeLogout = connection.Commands.Count;
        roster.ClearForLogout();

        Assert.Empty(roster.OwnedEntities);
        Assert.Equal(0, roster._pendingSpawns);
        Assert.True(roster.SpawnOneCommand.CanExecute(null));

        // BotRunnerService orchestrator was reset to null, so subsequent ticks emit no commands.
        connection.PublishTick(snapshot with { Tick = 12 }, []);
        await Task.Delay(50);
        Assert.Equal(commandsBeforeLogout, connection.Commands.Count);
    }

    [Fact]
    public async Task BulkCommands_DisabledWhenEmptyOrNoneChecked()
    {
        var (roster, _, _, runner) = CreateSut();
        await using var _ = runner;

        Assert.False(roster.HasOwnedEntities);
        Assert.Equal(0, roster.CheckedCount);
        Assert.False(roster.IsAllChecked);
        Assert.False(roster.ApplyBulkStrategyCommand.CanExecute(null));
        Assert.False(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));

        roster.OwnedEntities.Add(MakeOwnedEntity(1, EntityControlMode.Bot));
        roster.OwnedEntities.Add(MakeOwnedEntity(2, EntityControlMode.Paused));

        Assert.True(roster.HasOwnedEntities);
        Assert.Equal(0, roster.CheckedCount);
        Assert.False(roster.IsAllChecked);
        Assert.False(roster.ApplyBulkStrategyCommand.CanExecute(null));
        Assert.False(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task BulkCommands_TransitionBasedCanExecute_UpdatesAcrossModesAndFaults()
    {
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("faulty", "Faulty", "Test", () => new StubStrategy((_, _) => throw new InvalidOperationException("boom"))),
            new StrategyDescriptor("healthy", "Healthy", "Test", () => new StubStrategy((e, _) => new SkipDecision(e.Id)))
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var active1 = MakeOwnedEntity(1, EntityControlMode.Bot, strategyId: "faulty");
        var active2 = MakeOwnedEntity(2, EntityControlMode.Bot, strategyId: "healthy");
        var paused = MakeOwnedEntity(3, EntityControlMode.Paused, strategyId: "healthy");
        roster.OwnedEntities.Add(active1);
        roster.OwnedEntities.Add(active2);
        roster.OwnedEntities.Add(paused);

        var canExecuteNotifications = 0;
        roster.PauseSelectedCommand.CanExecuteChanged += (_, _) => canExecuteNotifications++;
        roster.ResumeSelectedCommand.CanExecuteChanged += (_, _) => canExecuteNotifications++;
        roster.ApplyBulkStrategyCommand.CanExecuteChanged += (_, _) => canExecuteNotifications++;

        // Only active bots checked -> Pause enabled, Resume disabled.
        active1.IsChecked = true;
        roster.RefreshBulkSelectionCommand.Execute(null);
        Assert.True(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));
        Assert.True(roster.ApplyBulkStrategyCommand.CanExecute(null));
        Assert.True(canExecuteNotifications > 0);

        // Add paused bot -> both Pause and Resume enabled.
        paused.IsChecked = true;
        roster.RefreshBulkSelectionCommand.Execute(null);
        Assert.True(roster.PauseSelectedCommand.CanExecute(null));
        Assert.True(roster.ResumeSelectedCommand.CanExecute(null));

        // Only paused bot checked -> Pause disabled, Resume enabled.
        active1.IsChecked = false;
        roster.RefreshBulkSelectionCommand.Execute(null);
        Assert.False(roster.PauseSelectedCommand.CanExecute(null));
        Assert.True(roster.ResumeSelectedCommand.CanExecute(null));

        // Individual TogglePause updates CanExecute immediately.
        roster.TogglePauseCommand.Execute(paused);
        Assert.True(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));

        // PauseSelected flips state and updates CanExecute immediately.
        roster.PauseSelectedCommand.Execute(null);
        Assert.False(roster.PauseSelectedCommand.CanExecute(null));
        Assert.True(roster.ResumeSelectedCommand.CanExecute(null));

        // ResumeSelected flips state and updates CanExecute immediately.
        roster.ResumeSelectedCommand.Execute(null);
        Assert.True(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));

        // Strategy fault on a checked bot updates CanExecute immediately.
        paused.IsChecked = false;
        active1.IsChecked = true;
        roster.SetEntityStrategy(active1, "faulty");
        roster.RefreshBulkSelectionCommand.Execute(null);
        Assert.True(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));

        var faultTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StrategyFaulted += (_, _) => faultTcs.TrySetResult();
        canExecuteNotifications = 0;

        connection.PublishTick(new GridSnapshot(32, 32, [MakeSnapshotEntity(1, 2, 2)]));
        await faultTcs.Task.WaitAsync(WaitTimeout);

        Assert.Equal(EntityControlMode.Paused, active1.ControlMode);
        Assert.False(roster.PauseSelectedCommand.CanExecute(null));
        Assert.True(roster.ResumeSelectedCommand.CanExecute(null));
        Assert.True(canExecuteNotifications > 0);
    }

    [Fact]
    public async Task ApplyBulkStrategyCommand_UpdatesOnlyCheckedBots_AndKeepsChecked_AndRequiresStrategy()
    {
        var createdInstances = new ConcurrentQueue<StubStrategy>();
        var stubDescriptor = new StrategyDescriptor("stub", "Stub", "Test", () =>
        {
            var instance = new StubStrategy((e, _) => new SkipDecision(e.Id));
            createdInstances.Enqueue(instance);
            return instance;
        });
        var registry = new StrategyRegistry([stubDescriptor]);

        var (roster, _, _, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var checkedBot = MakeOwnedEntity(1, EntityControlMode.Bot, strategyId: "hunter");
        var uncheckedBot = MakeOwnedEntity(2, EntityControlMode.Bot, strategyId: "hunter");
        checkedBot.IsChecked = true;
        roster.OwnedEntities.Add(checkedBot);
        roster.OwnedEntities.Add(uncheckedBot);

        roster.SelectedBulkStrategy = stubDescriptor;
        Assert.True(roster.ApplyBulkStrategyCommand.CanExecute(null));

        roster.ApplyBulkStrategyCommand.Execute(null);

        Assert.Equal("stub", checkedBot.StrategyId);
        Assert.True(checkedBot.IsChecked);
        Assert.Equal("hunter", uncheckedBot.StrategyId);
        Assert.False(uncheckedBot.IsChecked);
        Assert.Single(createdInstances);

        roster.SelectedBulkStrategy = null;
        Assert.False(roster.ApplyBulkStrategyCommand.CanExecute(null));
    }

    [Fact]
    public async Task ToggleSelectAllCommand_And_IsAllChecked_FollowNonePartialAllCycle()
    {
        var (roster, _, _, runner) = CreateSut();
        await using var _ = runner;

        // Empty roster: no-op.
        roster.ToggleSelectAllCommand.Execute(null);
        Assert.False(roster.IsAllChecked);
        Assert.Equal(0, roster.CheckedCount);

        var bot1 = MakeOwnedEntity(1);
        var bot2 = MakeOwnedEntity(2);
        var bot3 = MakeOwnedEntity(3);
        roster.OwnedEntities.Add(bot1);
        roster.OwnedEntities.Add(bot2);
        roster.OwnedEntities.Add(bot3);

        Assert.False(roster.IsAllChecked);
        Assert.Equal(0, roster.CheckedCount);

        // None -> All
        roster.ToggleSelectAllCommand.Execute(null);
        Assert.True(roster.IsAllChecked);
        Assert.Equal(3, roster.CheckedCount);
        Assert.All(roster.OwnedEntities, e => Assert.True(e.IsChecked));

        // All -> None
        roster.ToggleSelectAllCommand.Execute(null);
        Assert.False(roster.IsAllChecked);
        Assert.Equal(0, roster.CheckedCount);
        Assert.All(roster.OwnedEntities, e => Assert.False(e.IsChecked));

        // Partial -> All
        bot2.IsChecked = true;
        roster.RefreshBulkSelectionCommand.Execute(null);
        Assert.Null(roster.IsAllChecked);
        Assert.Equal(1, roster.CheckedCount);

        roster.ToggleSelectAllCommand.Execute(null);
        Assert.True(roster.IsAllChecked);
        Assert.Equal(3, roster.CheckedCount);
        Assert.All(roster.OwnedEntities, e => Assert.True(e.IsChecked));
    }

    [Fact]
    public async Task PauseSelectedCommand_PausesOnlyCheckedActiveBots_AndKeepsChecked()
    {
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("skip", "Skip", "Test", () => new StubStrategy((e, _) => new SkipDecision(e.Id)))
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var checkedActive = MakeOwnedEntity(1, EntityControlMode.Bot, strategyId: "skip");
        var uncheckedActive = MakeOwnedEntity(2, EntityControlMode.Bot, strategyId: "skip");
        var checkedPaused = MakeOwnedEntity(3, EntityControlMode.Paused, strategyId: "skip", lastFaultMessage: "keep fault");
        checkedActive.IsChecked = true;
        checkedPaused.IsChecked = true;
        roster.OwnedEntities.Add(checkedActive);
        roster.OwnedEntities.Add(uncheckedActive);
        roster.OwnedEntities.Add(checkedPaused);
        roster.SetEntityStrategy(checkedActive, "skip");
        roster.SetEntityStrategy(uncheckedActive, "skip");

        roster.PauseSelectedCommand.Execute(null);

        Assert.Equal(EntityControlMode.Paused, checkedActive.ControlMode);
        Assert.True(checkedActive.IsChecked);
        Assert.Equal(EntityControlMode.Paused, checkedPaused.ControlMode);
        Assert.Equal("keep fault", checkedPaused.LastFaultMessage);
        Assert.True(checkedPaused.IsChecked);
        Assert.Equal(EntityControlMode.Bot, uncheckedActive.ControlMode);
        Assert.False(uncheckedActive.IsChecked);

        connection.PublishTick(new GridSnapshot(32, 32,
        [
            MakeSnapshotEntity(1, 1, 1),
            MakeSnapshotEntity(2, 2, 2),
            MakeSnapshotEntity(3, 3, 3)
        ]));
        await connection.WaitForCommandCountAsync(1);

        var command = Assert.Single(connection.Commands);
        Assert.Equal(("Skip", 2, (Direction?)null), command);
    }

    [Fact]
    public async Task ResumeSelectedCommand_ResumesCheckedPausedAndFaultedBots_LeavesUncheckedUntouched_AndKeepsChecked()
    {
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("skip", "Skip", "Test", () => new StubStrategy((e, _) => new SkipDecision(e.Id)))
        ]);

        var (roster, _, connection, runner) = CreateSut(registry: registry);
        await using var _ = runner;
        runner.Reset(LocalPlayerId);

        var checkedPaused = MakeOwnedEntity(1, EntityControlMode.Paused, strategyId: "skip");
        var checkedFaulted = MakeOwnedEntity(2, EntityControlMode.Paused, strategyId: "skip", lastFaultMessage: "boom");
        var uncheckedPaused = MakeOwnedEntity(3, EntityControlMode.Paused, strategyId: "skip", lastFaultMessage: "still faulted");
        checkedPaused.IsChecked = true;
        checkedFaulted.IsChecked = true;
        roster.OwnedEntities.Add(checkedPaused);
        roster.OwnedEntities.Add(checkedFaulted);
        roster.OwnedEntities.Add(uncheckedPaused);

        roster.ResumeSelectedCommand.Execute(null);

        Assert.Equal(EntityControlMode.Bot, checkedPaused.ControlMode);
        Assert.True(checkedPaused.IsChecked);
        Assert.Equal(EntityControlMode.Bot, checkedFaulted.ControlMode);
        Assert.Null(checkedFaulted.LastFaultMessage);
        Assert.True(checkedFaulted.IsChecked);
        Assert.Equal(EntityControlMode.Paused, uncheckedPaused.ControlMode);
        Assert.Equal("still faulted", uncheckedPaused.LastFaultMessage);
        Assert.False(uncheckedPaused.IsChecked);

        connection.PublishTick(new GridSnapshot(32, 32,
        [
            MakeSnapshotEntity(1, 1, 1),
            MakeSnapshotEntity(2, 2, 2),
            MakeSnapshotEntity(3, 3, 3)
        ]));
        await connection.WaitForCommandCountAsync(2);

        Assert.Equal([1, 2], connection.Commands.Select(c => c.EntityId).OrderBy(id => id).ToArray());
    }

    [Fact]
    public async Task RemovingCheckedEntity_And_ClearForLogout_ResetSelectionAndDisableBulkCommands()
    {
        var (roster, _, _, runner) = CreateSut();
        await using var _ = runner;

        var bot1 = MakeOwnedEntity(1, EntityControlMode.Bot);
        var bot2 = MakeOwnedEntity(2, EntityControlMode.Paused);
        bot1.IsChecked = true;
        roster.OwnedEntities.Add(bot1);
        roster.OwnedEntities.Add(bot2);

        Assert.Equal(1, roster.CheckedCount);
        Assert.Null(roster.IsAllChecked);
        Assert.True(roster.ApplyBulkStrategyCommand.CanExecute(null));
        Assert.True(roster.PauseSelectedCommand.CanExecute(null));

        roster.OwnedEntities.Remove(bot1);

        Assert.Equal(0, roster.CheckedCount);
        Assert.False(roster.IsAllChecked);
        Assert.False(roster.ApplyBulkStrategyCommand.CanExecute(null));
        Assert.False(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));

        bot2.IsChecked = true;
        roster.RefreshBulkSelectionCommand.Execute(null);
        Assert.Equal(1, roster.CheckedCount);
        Assert.True(roster.IsAllChecked);
        Assert.True(roster.ResumeSelectedCommand.CanExecute(null));

        roster.ClearForLogout();

        Assert.False(roster.HasOwnedEntities);
        Assert.Equal(0, roster.CheckedCount);
        Assert.False(roster.IsAllChecked);
        Assert.False(roster.ApplyBulkStrategyCommand.CanExecute(null));
        Assert.False(roster.PauseSelectedCommand.CanExecute(null));
        Assert.False(roster.ResumeSelectedCommand.CanExecute(null));
    }
}
