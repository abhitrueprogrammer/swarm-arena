using Arena.Contracts;

namespace Arena.Core.Tests;

public class MatchLifecycleTests
{
    [Fact]
    public void MatchStart_EmitsMatchStartedEventOnFirstTick()
    {
        var arena = new ArenaObject(seed: 12345);
        var (_, evts) = arena.Step(TickCommands.Collapse(Array.Empty<Command>()));

        var matchStarted = evts.OfType<MatchStarted>().Single();
        Assert.Equal(12345, matchStarted.Seed);
        Assert.True(matchStarted.MatchId > 0);
    }

    [Fact]
    public void JoinCommand_AddsEntityAndEmitsEntityJoined()
    {
        var arena = new ArenaObject(42);
        var (grid, evts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(playerId: 99)
        }));

        var joinedEvent = evts.OfType<EntityJoined>().Single();
        Assert.Equal(1, joinedEvent.Tick);
        Assert.Equal(99, joinedEvent.PlayerId);

        var entitySnapshot = grid.Entities.Single();
        Assert.Equal(joinedEvent.EntityId, entitySnapshot.Id);
        Assert.Equal(99, entitySnapshot.PlayerId);
        Assert.Equal(joinedEvent.X, entitySnapshot.X);
        Assert.Equal(joinedEvent.Y, entitySnapshot.Y);
        Assert.Equal(100, entitySnapshot.Health);
        Assert.True(entitySnapshot.IsAlive);
        Assert.Equal(0, entitySnapshot.Kills);
        Assert.Equal(0, entitySnapshot.Deaths);
    }

    [Fact]
    public void JoinCommand_AllowsMultipleEntitiesPerPlayerUpToMaxLimit()
    {
        var arena = new ArenaObject(42);
        var commands = Enumerable.Range(0, 11)
            .Select(_ => (Command)new JoinCommand(playerId: 99))
            .ToArray();

        var (grid, evts) = arena.Step(TickCommands.Collapse(commands));

        // MaxEntitiesPerPlayer is 10; the 11th join is cancelled
        Assert.Equal(10, evts.OfType<EntityJoined>().Count());
        Assert.Equal(10, grid.Entities.Count);
        var cancel = Assert.Single(evts.OfType<ActionCancelled>());
        Assert.Contains("maximum", cancel.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DisconnectCommand_RemovesEntityFromGridAndArena()
    {
        var arena = new ArenaObject(42);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(playerId: 99)
        }));
        var entity = grid1.Entities.Single();

        var (grid2, evts2) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new DisconnectCommand(playerId: 99, entityId: entity.Id)
        }));

        var removedEvent = evts2.OfType<EntityRemoved>().Single();
        Assert.Equal(entity.Id, removedEvent.EntityId);
        Assert.Empty(grid2.Entities);
        Assert.Null(grid2.GetEntityAt(entity.X, entity.Y));
    }

    [Fact]
    public void DisconnectPlayerCommand_RemovesOnlyTargetPlayerEntitiesAndEmitsEvents()
    {
        var arena = new ArenaObject(42);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(playerId: 1),
            new JoinCommand(playerId: 1),
            new JoinCommand(playerId: 2)
        }));

        var player1Entities = grid1.Entities.Where(e => e.PlayerId == 1).ToList();
        var player2Entity = grid1.Entities.Single(e => e.PlayerId == 2);
        Assert.Equal(2, player1Entities.Count);

        var (grid2, evts2) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new DisconnectPlayerCommand(playerId: 1)
        }));

        var removedIds = evts2.OfType<EntityRemoved>().Select(e => e.EntityId).OrderBy(id => id).ToList();
        Assert.Equal(player1Entities.Select(e => e.Id).OrderBy(id => id).ToList(), removedIds);

        foreach (var removed in player1Entities)
        {
            Assert.Null(grid2.GetEntityAt(removed.X, removed.Y));
        }

        var remaining = Assert.Single(grid2.Entities);
        Assert.Equal(player2Entity.Id, remaining.Id);
        Assert.Equal(2, remaining.PlayerId);
    }

    [Fact]
    public void DisconnectPlayerCommand_RemovesDeadEntityOfPlayer()
    {
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(playerId: 1), // E0
            new JoinCommand(playerId: 2)  // E1
        }));

        // E0 kills E1 at tick 11 (E1 is removed from grid but still in _entities)
        for (int t = 2; t <= 11; t++)
        {
            arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(1, 0, Direction.Up)
            }));
        }

        var (gridAfterDisconnect, evts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new DisconnectPlayerCommand(playerId: 2)
        }));

        var removed = Assert.Single(evts.OfType<EntityRemoved>());
        Assert.Equal(1, removed.EntityId);
        Assert.Single(gridAfterDisconnect.Entities);
        Assert.Equal(0, gridAfterDisconnect.Entities[0].Id);
    }

    [Fact]
    public void DisconnectPlayerCommand_WithNoEntities_EmitsNothing()
    {
        var arena = new ArenaObject(42);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(playerId: 1)
        }));

        var (grid, evts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new DisconnectPlayerCommand(playerId: 999)
        }));

        Assert.Empty(evts.OfType<EntityRemoved>());
        Assert.Single(grid.Entities);
    }

    [Fact]
    public void MatchEnd_EmitsMatchEndedAtTick6000()
    {
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        // E0 kills E1 at tick 11
        for (int t = 2; t <= 11; t++)
        {
            arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(1, 0, Direction.Up)
            }));
        }

        // Fast-forward to tick 5999
        for (int t = 12; t < 6000; t++)
        {
            arena.Step(TickCommands.Collapse(Array.Empty<Command>()));
        }

        // Tick 6000
        var (_, evts6000) = arena.Step(TickCommands.Collapse(Array.Empty<Command>()));
        var matchEnded = evts6000.OfType<MatchEnded>().Single();
        Assert.Equal(6000, matchEnded.Tick);
        Assert.Equal(1, matchEnded.WinnerId); // Player 1 (owner of E0) has 1 kill, Player 2 has 0 kills
    }

    [Fact]
    public void WinnerDetermination_TiebreaksByDeathsThenPlayerId()
    {
        // When kills are equal, fewest deaths wins.
        // If kills and deaths are equal, lowest PlayerId wins.
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1), // Id 0
            new JoinCommand(2)  // Id 1
        }));

        // Neither player scores any kills; both have 0 kills and 0 deaths
        // Lowest PlayerId (1) should win
        var winner = arena.GetWinner();
        Assert.NotNull(winner);
        Assert.Equal(1, winner.Value);

        // Advance to kill E1 (Player 2) so it has 1 death
        for (int t = 2; t <= 11; t++)
        {
            arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(1, 0, Direction.Up)
            }));
        }

        // Now Player 1 has 1 kill and 0 deaths, Player 2 has 0 kills and 1 death
        winner = arena.GetWinner();
        Assert.NotNull(winner);
        Assert.Equal(1, winner.Value);
    }

    [Fact]
    public void MatchEnd_AutomaticRestartIntoNewMatch()
    {
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        // Fast forward through the entire match to tick 6000
        for (int t = 2; t <= 6000; t++)
        {
            arena.Step(TickCommands.Collapse(Array.Empty<Command>()));
        }

        // Step once more: enters tick 1 of match 2
        var (gridMatch2, evtsMatch2) = arena.Step(TickCommands.Collapse(Array.Empty<Command>()));

        var matchStarted = evtsMatch2.OfType<MatchStarted>().Single();
        Assert.NotNull(matchStarted);

        // Existing entities are re-placed and their stats are fully reset
        Assert.Equal(2, gridMatch2.Entities.Count);
        foreach (var entity in gridMatch2.Entities)
        {
            Assert.True(entity.IsAlive);
            Assert.Equal(100, entity.Health);
            Assert.Equal(0, entity.Kills);
            Assert.Equal(0, entity.Deaths);
        }
    }
}
