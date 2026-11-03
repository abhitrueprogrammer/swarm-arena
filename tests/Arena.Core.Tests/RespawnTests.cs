using Arena.Contracts;

namespace Arena.Core.Tests;

public class RespawnTests
{
    [Fact]
    public void Respawn_ExactTiming_OccursAt60Ticks()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3)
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

        // Ticks 12 through 70 (59 ticks after death): E1 remains dead
        for (int t = 12; t <= 70; t++)
        {
            var (g, evts) = arena.Step(TickCommands.Collapse(t, Array.Empty<Command>()));
            Assert.DoesNotContain(g.Entities, e => e.Id == 1);
            Assert.Empty(evts.OfType<EntityRespawned>());
        }

        // Tick 71: exactly 60 ticks after dying at tick 11 (71 - 11 = 60). E1 respawns!
        var (respawnGrid, respawnEvts) = arena.Step(TickCommands.Collapse(71, Array.Empty<Command>()));
        var respawnEvent = respawnEvts.OfType<EntityRespawned>().Single();
        Assert.Equal(1, respawnEvent.EntityId);
        Assert.Equal(71, respawnEvent.Tick);

        // Respawned bot is on the grid with full health and preserved stats
        var respawnedSnapshot = respawnGrid.Entities.Single(e => e.Id == 1);
        Assert.True(respawnedSnapshot.IsAlive);
        Assert.Equal(100, respawnedSnapshot.Health);
        Assert.Equal(1, respawnedSnapshot.Deaths);
        Assert.Equal(respawnEvent.X, respawnedSnapshot.X);
        Assert.Equal(respawnEvent.Y, respawnedSnapshot.Y);
    }

    [Fact]
    public void RespawnedBot_CanMoveAndActAfterRespawn()
    {
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        for (int t = 2; t <= 11; t++)
        {
            arena.Step(TickCommands.Collapse(t, new Command[]
            {
                new AttackCommand(0, Direction.Up)
            }));
        }

        // Advance to respawn at tick 71
        for (int t = 12; t <= 70; t++)
        {
            arena.Step(TickCommands.Collapse(t, Array.Empty<Command>()));
        }
        var (respawnGrid, _) = arena.Step(TickCommands.Collapse(71, Array.Empty<Command>()));
        var e1 = respawnGrid.Entities.First(e => e.Id == 1);

        // Determine a valid direction to move
        Direction moveDir = Direction.Right;
        if (e1.X == 31) moveDir = Direction.Left;

        // Execute move on tick 72
        var (grid72, evts72) = arena.Step(TickCommands.Collapse(72, new Command[]
        {
            new MoveCommand(e1.Id, moveDir)
        }));

        var e1After = grid72.Entities.First(e => e.Id == 1);
        var expectedDest = DirectionExtensions.GetDestinationCoords(e1.X, e1.Y, moveDir);
        Assert.Equal(expectedDest.X, e1After.X);
        Assert.Equal(expectedDest.Y, e1After.Y);
        Assert.Empty(evts72.OfType<ActionCancelled>());
    }
}
