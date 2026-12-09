using System.Collections.Concurrent;
using Arena.Bot.Core;
using Arena.Contracts;

namespace Arena.Desktop.Tests;

public sealed class EntityOrchestratorTests
{
    private const int LocalPlayerId = 1;
    private const int EnemyPlayerId = 2;

    private static EntitySnapshot MakeEntity(
        int id,
        int playerId,
        int x,
        int y,
        bool isAlive = true,
        int health = 100) =>
        new(id, playerId, x, y, isAlive, Deaths: 0, Kills: 0, Health: health, AttackPower: 10);

    private sealed class StubStrategy(Func<EntitySnapshot, EntityContext, BotDecision> decide) : IEntityStrategy
    {
        public int CallCount { get; private set; }

        public BotDecision Decide(EntitySnapshot entity, EntityContext context)
        {
            CallCount++;
            return decide(entity, context);
        }
    }

    [Fact]
    public void NextDecisions_UnassignedEntity_ProducesNoDecisionDoesNotThrow_AndReportsMissingStrategy()
    {
        var errors = new List<(int EntityId, Exception Exception)>();
        var orchestratorWithCallback = new EntityOrchestrator(LocalPlayerId, (id, ex) => errors.Add((id, ex)));
        var orchestratorWithoutCallback = new EntityOrchestrator(LocalPlayerId);

        var snapshot = new GridSnapshot(32, 32, [MakeEntity(10, LocalPlayerId, 5, 5)]);

        var decisions1 = orchestratorWithCallback.NextDecisions(snapshot, []);
        var decisions2 = orchestratorWithoutCallback.NextDecisions(snapshot, []);

        Assert.Empty(decisions1);
        Assert.Empty(decisions2);
        var error = Assert.Single(errors);
        Assert.Equal(10, error.EntityId);
        Assert.IsType<InvalidOperationException>(error.Exception);
    }

    [Fact]
    public void NextDecisions_AssignedStrategy_PassesPartitionedContextInEntityIdOrder()
    {
        var orchestrator = new EntityOrchestrator(LocalPlayerId);
        var invocationOrder = new List<int>();
        EntityContext? capturedContext = null;

        var strat = new StubStrategy((entity, ctx) =>
        {
            invocationOrder.Add(entity.Id);
            capturedContext ??= ctx;
            return new SkipDecision(entity.Id);
        });

        orchestrator.AssignStrategy(20, strat);
        orchestrator.AssignStrategy(10, strat);

        var e20 = MakeEntity(20, LocalPlayerId, 4, 4);
        var e10 = MakeEntity(10, LocalPlayerId, 2, 2);
        var enemy = MakeEntity(30, EnemyPlayerId, 8, 8);
        var events = new Event[] { new EntityJoined(tick: 1, entityId: 10, playerId: LocalPlayerId, x: 2, y: 2) };
        var snapshot = new GridSnapshot(32, 32, [e20, enemy, e10]);

        var decisions = orchestrator.NextDecisions(snapshot, events);

        Assert.Equal([10, 20], invocationOrder);
        Assert.Equal(2, decisions.Count);
        Assert.All(decisions, d => Assert.IsType<SkipDecision>(d));

        Assert.NotNull(capturedContext);
        Assert.Equal(LocalPlayerId, capturedContext!.PlayerId);
        Assert.Equal(10, capturedContext.EntityId);
        Assert.Same(snapshot, capturedContext.Snapshot);
        Assert.Same(events, capturedContext.Events);
        Assert.Equal([e20, e10], capturedContext.OwnedEntities);
        Assert.Equal([enemy], capturedContext.EnemyEntities);
    }

    [Fact]
    public void NextDecisions_DeadOwnedAndEnemyEntities_AreSkippedWithoutErrorCallback()
    {
        var errors = new List<(int EntityId, Exception Exception)>();
        var orchestrator = new EntityOrchestrator(LocalPlayerId, (id, ex) => errors.Add((id, ex)));

        var deadOwnedStrat = new StubStrategy((e, _) => new MoveDecision(e.Id, Direction.Up));
        orchestrator.AssignStrategy(1, deadOwnedStrat);

        var snapshot = new GridSnapshot(32, 32,
        [
            MakeEntity(1, LocalPlayerId, 1, 1, isAlive: false, health: 0),
            MakeEntity(2, EnemyPlayerId, 2, 2, isAlive: true)
        ]);

        var decisions = orchestrator.NextDecisions(snapshot, []);

        Assert.Empty(decisions);
        Assert.Equal(0, deadOwnedStrat.CallCount);
        Assert.Empty(errors);
    }

    [Fact]
    public void RemoveStrategy_StopsDecisionsForRemovedEntity_AndReturnsExpectedStatus()
    {
        var errors = new List<(int EntityId, Exception Exception)>();
        var orchestrator = new EntityOrchestrator(LocalPlayerId, (id, ex) => errors.Add((id, ex)));

        orchestrator.AssignStrategy(5, new StubStrategy((e, _) => new SkipDecision(e.Id)));
        var snapshot = new GridSnapshot(32, 32, [MakeEntity(5, LocalPlayerId, 3, 3)]);

        Assert.Single(orchestrator.NextDecisions(snapshot, []));
        Assert.True(orchestrator.RemoveStrategy(5));
        Assert.False(orchestrator.RemoveStrategy(5));

        var afterRemoval = orchestrator.NextDecisions(snapshot, []);
        Assert.Empty(afterRemoval);
        Assert.Single(errors);
    }

    [Fact]
    public void AssignStrategy_OverwritesPreviousStrategyForSameEntity()
    {
        var orchestrator = new EntityOrchestrator(LocalPlayerId);
        var snapshot = new GridSnapshot(32, 32, [MakeEntity(7, LocalPlayerId, 3, 3)]);

        orchestrator.AssignStrategy(7, new StubStrategy((e, _) => new MoveDecision(e.Id, Direction.Left)));
        var first = Assert.Single(orchestrator.NextDecisions(snapshot, []));
        Assert.Equal(Direction.Left, Assert.IsType<MoveDecision>(first).Direction);

        orchestrator.AssignStrategy(7, new StubStrategy((e, _) => new AttackDecision(e.Id, Direction.Right)));
        var second = Assert.Single(orchestrator.NextDecisions(snapshot, []));
        Assert.Equal(Direction.Right, Assert.IsType<AttackDecision>(second).Direction);
    }

    [Fact]
    public void NextDecisions_ThrowingStrategy_InvokesErrorCallbackAndContinuesRemainingEntities()
    {
        var errors = new ConcurrentBag<(int EntityId, Exception Exception)>();
        var orchestrator = new EntityOrchestrator(LocalPlayerId, (id, ex) => errors.Add((id, ex)));

        orchestrator.AssignStrategy(1, new StubStrategy((e, _) => new MoveDecision(e.Id, Direction.Up)));
        orchestrator.AssignStrategy(2, new StubStrategy((_, _) => throw new InvalidOperationException("Boom")));
        orchestrator.AssignStrategy(3, new StubStrategy((e, _) => new MoveDecision(e.Id, Direction.Down)));

        var snapshot = new GridSnapshot(32, 32,
        [
            MakeEntity(1, LocalPlayerId, 1, 1),
            MakeEntity(2, LocalPlayerId, 2, 2),
            MakeEntity(3, LocalPlayerId, 3, 3)
        ]);

        var decisions = orchestrator.NextDecisions(snapshot, []);

        Assert.Equal(2, decisions.Count);
        Assert.Equal(1, Assert.IsType<MoveDecision>(decisions[0]).EntityId);
        Assert.Equal(3, Assert.IsType<MoveDecision>(decisions[1]).EntityId);

        var reported = Assert.Single(errors);
        Assert.Equal(2, reported.EntityId);
        Assert.Equal("Boom", reported.Exception.Message);
    }

    [Fact]
    public void NextDecisions_StrategyReturningNull_DoesNotAddNullDecision()
    {
        var orchestrator = new EntityOrchestrator(LocalPlayerId);
        orchestrator.AssignStrategy(1, new StubStrategy((_, _) => null!));

        var snapshot = new GridSnapshot(32, 32, [MakeEntity(1, LocalPlayerId, 1, 1)]);
        var decisions = orchestrator.NextDecisions(snapshot, []);

        Assert.Empty(decisions);
    }

    [Fact]
    public async Task ConcurrentAssignRemoveAndNextDecisions_DoesNotThrow()
    {
        var orchestrator = new EntityOrchestrator(LocalPlayerId);
        var entities = Enumerable.Range(1, 10)
            .Select(id => MakeEntity(id, LocalPlayerId, id, id))
            .ToArray();
        var snapshot = new GridSnapshot(32, 32, entities);
        var strategy = new StubStrategy((e, _) => new SkipDecision(e.Id));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));

        var mutator = Task.Run(() =>
        {
            var i = 0;
            while (!cts.IsCancellationRequested)
            {
                var entityId = (i++ % 10) + 1;
                if (i % 2 == 0)
                    orchestrator.AssignStrategy(entityId, strategy);
                else
                    orchestrator.RemoveStrategy(entityId);
            }
        });

        var reader = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                var decisions = orchestrator.NextDecisions(snapshot, []);
                Assert.True(decisions.Count <= 10);
            }
        });

        await Task.WhenAll(mutator, reader);
    }
}
