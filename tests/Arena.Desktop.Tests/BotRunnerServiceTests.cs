using System.Collections.Concurrent;
using Arena.Bot.Core;
using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;

namespace Arena.Desktop.Tests;

public sealed class BotRunnerServiceTests
{
    private const int LocalPlayerId = 1;
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(2);

    private static EntitySnapshot MakeEntity(int id, int x, int y, int playerId = LocalPlayerId) =>
        new(id, playerId, x, y, IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);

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
        public ConnectionState State => ConnectionState.Connected;

        public event Action<ConnectionState>? StateChanged { add { } remove { } }
        public event Action<Exception?>? Closed { add { } remove { } }
        public event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived;
        public event Action<LeaderboardEntry[]>? LeaderboardReceived { add { } remove { } }
        public event Action<string>? MessageReceived { add { } remove { } }

        public ConcurrentQueue<(string Command, int EntityId, Direction? Direction)> Commands { get; } = new();
        private readonly ConcurrentQueue<(int ExpectedCount, TaskCompletionSource<int> Tcs)> _commandWaiters = new();
        private int _commandCount;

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

            // Re-check in case the count crossed expectedCount right before enqueueing.
            if (Volatile.Read(ref _commandCount) >= expectedCount)
            {
                tcs.TrySetResult(expectedCount);
            }

            return tcs.Task.WaitAsync(WaitTimeout);
        }

        private void RecordCommand(string command, int entityId, Direction? direction)
        {
            Commands.Enqueue((command, entityId, direction));
            var current = Interlocked.Increment(ref _commandCount);

            var remaining = new List<(int ExpectedCount, TaskCompletionSource<int> Tcs)>();
            while (_commandWaiters.TryDequeue(out var waiter))
            {
                if (current >= waiter.ExpectedCount)
                {
                    waiter.Tcs.TrySetResult(current);
                }
                else
                {
                    remaining.Add(waiter);
                }
            }

            foreach (var waiter in remaining)
            {
                _commandWaiters.Enqueue(waiter);
            }
        }

        public Task SpawnAsync(CancellationToken ct = default) => Task.CompletedTask;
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

    [Fact]
    public async Task PauseEntity_ProducesNoCommandsAndDoesNotTriggerStrategyFaulted()
    {
        var connection = new FakeArenaConnectionService();
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("skip", "Skip", "Test", () => new StubStrategy((e, _) => new SkipDecision(e.Id)))
        ]);

        await using var runner = new BotRunnerService(connection, registry);
        var faults = new ConcurrentQueue<(int EntityId, Exception Exception)>();
        runner.StrategyFaulted += (id, ex) => faults.Enqueue((id, ex));

        runner.Reset(LocalPlayerId);
        runner.SetStrategy(1, "skip");
        runner.SetStrategy(2, "skip");
        runner.PauseEntity(1);

        var snapshot = new GridSnapshot(32, 32, [MakeEntity(1, 2, 2), MakeEntity(2, 4, 4)]);
        connection.PublishTick(snapshot);

        await connection.WaitForCommandCountAsync(1);

        var command = Assert.Single(connection.Commands);
        Assert.Equal(("Skip", 2, (Direction?)null), command);
        Assert.Empty(faults);
    }

    [Fact]
    public async Task ThrowingStrategy_PausesOnlyFaultingEntity_WhileOtherBotsKeepRunning()
    {
        var connection = new FakeArenaConnectionService();
        var expectedException = new InvalidOperationException("boom");
        StubStrategy? faultingStrategy = null;
        StubStrategy? healthyStrategy = null;

        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("faulty", "Faulty", "Test", () =>
            {
                faultingStrategy = new StubStrategy((_, _) => throw expectedException);
                return faultingStrategy;
            }),
            new StrategyDescriptor("healthy", "Healthy", "Test", () =>
            {
                healthyStrategy = new StubStrategy((e, _) => new MoveDecision(e.Id, Direction.Right));
                return healthyStrategy;
            })
        ]);

        await using var runner = new BotRunnerService(connection, registry);
        var faultTcs = new TaskCompletionSource<(int EntityId, Exception Exception)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var faults = new ConcurrentQueue<(int EntityId, Exception Exception)>();
        runner.StrategyFaulted += (id, ex) =>
        {
            faults.Enqueue((id, ex));
            faultTcs.TrySetResult((id, ex));
        };

        runner.Reset(LocalPlayerId);
        runner.SetStrategy(1, "faulty");
        runner.SetStrategy(2, "healthy");

        var snapshot = new GridSnapshot(32, 32, [MakeEntity(1, 2, 2), MakeEntity(2, 4, 4)]);

        // Tick 1: entity 1 faults and is auto-paused; entity 2 moves.
        connection.PublishTick(snapshot);
        var fault = await faultTcs.Task.WaitAsync(WaitTimeout);
        await connection.WaitForCommandCountAsync(1);

        Assert.Equal(1, fault.EntityId);
        Assert.Same(expectedException, fault.Exception);
        Assert.Equal(1, faultingStrategy!.CallCount);

        // Tick 2: entity 1 stays paused (not called again, no second fault); entity 2 keeps moving.
        connection.PublishTick(snapshot);
        await connection.WaitForCommandCountAsync(2);

        Assert.Equal(1, faultingStrategy.CallCount);
        Assert.Equal(2, healthyStrategy!.CallCount);
        Assert.Single(faults);
        Assert.All(connection.Commands, cmd => Assert.Equal(("Move", 2, (Direction?)Direction.Right), cmd));
    }

    [Fact]
    public async Task SetStrategy_SwapPushesFreshStrategyInstance()
    {
        var connection = new FakeArenaConnectionService();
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

        await using var runner = new BotRunnerService(connection, registry);
        runner.Reset(LocalPlayerId);

        var snapshot = new GridSnapshot(32, 32, [MakeEntity(1, 2, 2)]);

        runner.SetStrategy(1, "stub");
        connection.PublishTick(snapshot);
        await connection.WaitForCommandCountAsync(1);

        runner.SetStrategy(1, "stub");
        connection.PublishTick(snapshot);
        await connection.WaitForCommandCountAsync(2);

        var instances = createdInstances.ToArray();
        Assert.Equal(2, instances.Length);
        Assert.NotSame(instances[0], instances[1]);
        Assert.Equal(1, instances[0].CallCount);
        Assert.Equal(1, instances[1].CallCount);
    }

    [Fact]
    public async Task IsSuppressed_SuppressesCommandsUntilCleared()
    {
        var connection = new FakeArenaConnectionService();
        var calls = 0;
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("stub", "Stub", "Test", () => new StubStrategy((e, _) =>
            {
                Interlocked.Increment(ref calls);
                return new SkipDecision(e.Id);
            }))
        ]);

        await using var runner = new BotRunnerService(connection, registry);
        runner.Reset(LocalPlayerId);
        runner.SetStrategy(1, "stub");

        var snapshot = new GridSnapshot(32, 32, [MakeEntity(1, 2, 2)]);

        runner.IsSuppressed = true;
        connection.PublishTick(snapshot);
        await Task.Delay(100);

        Assert.Equal(0, Volatile.Read(ref calls));
        Assert.Empty(connection.Commands);

        runner.IsSuppressed = false;
        connection.PublishTick(snapshot);
        await connection.WaitForCommandCountAsync(1);

        Assert.Equal(1, Volatile.Read(ref calls));
        Assert.Single(connection.Commands);
    }
}
