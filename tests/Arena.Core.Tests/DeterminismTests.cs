using Arena.Contracts;

namespace Arena.Core.Tests;

public class DeterminismTests
{
    [Fact]
    public void SameSeed_ProducesIdenticalSnapshotsAndEvents()
    {
        const int seed = 777;

        var arena1 = new ArenaObject(seed);
        var arena2 = new ArenaObject(seed);

        var joinCommands = new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2),
            new JoinCommand(3)
        };

        var (grid1_t1, evts1_t1) = arena1.Step(TickCommands.Collapse(joinCommands));
        var (grid2_t1, evts2_t1) = arena2.Step(TickCommands.Collapse(joinCommands));

        // Placements match
        Assert.Equal(grid1_t1.Entities.Count, grid2_t1.Entities.Count);
        for (int i = 0; i < grid1_t1.Entities.Count; i++)
        {
            var e1 = grid1_t1.Entities[i];
            var e2 = grid2_t1.Entities[i];
            Assert.Equal(e1.Id, e2.Id);
            Assert.Equal(e1.PlayerId, e2.PlayerId);
            Assert.Equal(e1.X, e2.X);
            Assert.Equal(e1.Y, e2.Y);
        }

        // Run a sequence of mixed move and attack actions across 10 ticks
        var actionSequence = new (int playerId, int entityId, Direction dir)[]
        {
            (1, 0, Direction.Up),
            (2, 1, Direction.Down),
            (3, 2, Direction.Left),
            (1, 0, Direction.Right),
            (2, 1, Direction.Right),
            (3, 2, Direction.Down),
            (1, 0, Direction.Down),
            (2, 1, Direction.Left),
            (3, 2, Direction.Up),
            (1, 0, Direction.Left)
        };

        for (int t = 2; t <= 11; t++)
        {
            var action = actionSequence[t - 2];
            var cmds = new Command[]
            {
                new MoveCommand(action.playerId, action.entityId, action.dir)
            };

            var (g1, ev1) = arena1.Step(TickCommands.Collapse(cmds));
            var (g2, ev2) = arena2.Step(TickCommands.Collapse(cmds));

            Assert.Equal(ev1.Count, ev2.Count);
            for (int i = 0; i < ev1.Count; i++)
            {
                Assert.Equal(ev1[i].GetType(), ev2[i].GetType());
                Assert.Equal(ev1[i].Tick, ev2[i].Tick);
            }

            Assert.Equal(g1.Entities.Count, g2.Entities.Count);
            for (int i = 0; i < g1.Entities.Count; i++)
            {
                Assert.Equal(g1.Entities[i].X, g2.Entities[i].X);
                Assert.Equal(g1.Entities[i].Y, g2.Entities[i].Y);
                Assert.Equal(g1.Entities[i].Health, g2.Entities[i].Health);
            }
        }
    }

    [Fact]
    public void DifferentSeeds_ProduceDifferentEntityPlacements()
    {
        var arena1 = new ArenaObject(seed: 101);
        var arena2 = new ArenaObject(seed: 999);

        var join = new Command[] { new JoinCommand(1) };
        var (grid1, _) = arena1.Step(TickCommands.Collapse(join));
        var (grid2, _) = arena2.Step(TickCommands.Collapse(join));

        var e1 = grid1.Entities.Single();
        var e2 = grid2.Entities.Single();

        // With high probability across different seeds, coordinates differ
        Assert.True(e1.X != e2.X || e1.Y != e2.Y);
    }
}
