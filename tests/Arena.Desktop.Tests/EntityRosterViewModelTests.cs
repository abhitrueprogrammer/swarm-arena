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

        public Task MoveAsync(int entityID, Direction direction, CancellationToken ct = default)
        {
            RecordCommand("Move", entityID, direction);
            return Task.CompletedTask;
        }

        public Task AttackAsync(int entityID, Direction direction, CancellationToken ct = default)
        {
            RecordCommand("Attack", entityID, direction);
            return Task.CompletedTask;
        }

        public Task SkipAsync(int entityID, CancellationToken ct = default)
        {
            RecordCommand("Skip", entityID, null);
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
}
