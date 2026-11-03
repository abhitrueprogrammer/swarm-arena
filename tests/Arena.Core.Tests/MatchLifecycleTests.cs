using Arena.Contracts;

namespace Arena.Core.Tests;

public class MatchLifecycleTests
{
    [Fact]
    public void MatchStart_EmitsMatchStartedEventOnFirstTick()
    {
        var arena = new ArenaObject(seed: 12345);
        var (_, evts) = arena.Step(TickCommands.Collapse(1, Array.Empty<Command>()));

        var matchStarted = evts.OfType<MatchStarted>().Single();
        Assert.Equal(12345, matchStarted.Seed);
        Assert.True(matchStarted.MatchId > 0);
    }

    [Fact]
    public void JoinCommand_AddsEntityAndEmitsEntityJoined()
    {
        var arena = new ArenaObject(42);
        var (grid, evts) = arena.Step(TickCommands.Collapse(1, new Command[]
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
    public void JoinCommand_DuplicatePlayerId_Ignored()
    {
        var arena = new ArenaObject(42);
        var (grid, evts) = arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(playerId: 99),
            new JoinCommand(playerId: 99) // Duplicate
        }));

        // Only one EntityJoined emitted and only one entity placed
        Assert.Single(evts.OfType<EntityJoined>());
        Assert.Single(grid.Entities);
    }

    [Fact]
    public void DisconnectCommand_RemovesEntityFromGridAndArena()
    {
        var arena = new ArenaObject(42);
        var (grid1, _) = arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(playerId: 99)
        }));
        var entity = grid1.Entities.Single();

        var (grid2, evts2) = arena.Step(TickCommands.Collapse(2, new Command[]
        {
            new DisconnectCommand(playerId: 99)
        }));

        var removedEvent = evts2.OfType<EntityRemoved>().Single();
        Assert.Equal(entity.Id, removedEvent.EntityId);
        Assert.Empty(grid2.Entities);
        Assert.Null(grid2.GetEntityAt(entity.X, entity.Y));
    }

    [Fact]
    public void MatchEnd_EmitsMatchEndedAtTick6000()
    {
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        // E0 kills E1 at tick 11
        for (int t = 2; t <= 11; t++)
        {
            arena.Step(TickCommands.Collapse(t, new Command[]
            {
                new AttackCommand(0, Direction.Up)
            }));
        }

        // Fast-forward to tick 5999
        for (int t = 12; t < 6000; t++)
        {
            arena.Step(TickCommands.Collapse(t, Array.Empty<Command>()));
        }

        // Tick 6000
        var (_, evts6000) = arena.Step(TickCommands.Collapse(6000, Array.Empty<Command>()));
        var matchEnded = evts6000.OfType<MatchEnded>().Single();
        Assert.Equal(6000, matchEnded.Tick);
        Assert.Equal(0, matchEnded.WinnerID); // E0 has 1 kill, E1 has 0 kills
    }

    [Fact]
    public void WinnerDetermination_TiebreaksByDeathsThenId()
    {
        // When kills are equal, fewest deaths wins.
        // If kills and deaths are equal, lowest Id wins.
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(1), // Id 0
            new JoinCommand(2)  // Id 1
        }));

        // Neither entity scores any kills; both have 0 kills and 0 deaths
        // Lowest Id (0) should win
        var winner = arena.GetWinner();
        Assert.NotNull(winner);
        Assert.Equal(0, winner.Id);

        // Advance to kill E1 (Id 1) so it has 1 death
        for (int t = 2; t <= 11; t++)
        {
            arena.Step(TickCommands.Collapse(t, new Command[]
            {
                new AttackCommand(0, Direction.Up)
            }));
        }

        // Now E0 has 1 kill and 0 deaths, E1 has 0 kills and 1 death
        winner = arena.GetWinner();
        Assert.NotNull(winner);
        Assert.Equal(0, winner.Id);
    }

    [Fact]
    public void MatchEnd_AutomaticRestartIntoNewMatch()
    {
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        // Fast forward through the entire match to tick 6000
        for (int t = 2; t <= 6000; t++)
        {
            arena.Step(TickCommands.Collapse(t, Array.Empty<Command>()));
        }

        // Step once more: enters tick 1 of match 2
        var (gridMatch2, evtsMatch2) = arena.Step(TickCommands.Collapse(1, Array.Empty<Command>()));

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
