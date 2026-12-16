using Arena.Contracts;

namespace Arena.Core.Tests;

public class DeathAndKillTests
{
    [Fact]
    public void LethalBlow_MarksEntityDead_RemovesFromGrid_AttributesKill()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3)
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1), // E0
            new JoinCommand(2)  // E1
        }));

        var e0 = grid1.Entities.First(e => e.PlayerId == 1);
        var e1 = grid1.Entities.First(e => e.PlayerId == 2);

        // 9 attacks: E1 health drops to 10
        for (int t = 2; t <= 10; t++)
        {
            var (_, evts) = arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(e0.PlayerId, e0.Id, Direction.Up)
            }));
            Assert.Empty(evts.OfType<EntityDeathEvent>());
        }

        // 10th attack on tick 11 deals lethal damage
        var (finalGrid, finalEvts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new AttackCommand(e0.PlayerId, e0.Id, Direction.Up)
        }));

        // Death event emitted with victim and credited killer
        var death = finalEvts.OfType<EntityDeathEvent>().Single();
        Assert.Equal(11, death.Tick);
        Assert.Equal(e1.Id, death.VictimID);
        Assert.NotNull(death.KillerIDs);
        Assert.Single(death.KillerIDs!);
        Assert.Equal(e0.Id, death.KillerIDs[0]);

        // Killer snapshot has 1 kill
        var killerSnapshot = finalGrid.Entities.First(e => e.Id == e0.Id);
        Assert.Equal(1, killerSnapshot.Kills);

        // Victim is removed from grid
        Assert.DoesNotContain(finalGrid.Entities, e => e.Id == e1.Id);
        Assert.Null(finalGrid.GetEntityAt(5, 3));
    }

    [Fact]
    public void SimultaneousKill_MultipleAttackersCredited()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3), E2 joins as well
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1), // E0
            new JoinCommand(2), // E1 (victim)
            new JoinCommand(3)  // E2 (second attacker)
        }));

        var e0 = grid1.Entities.First(e => e.PlayerId == 1);
        var e1 = grid1.Entities.First(e => e.PlayerId == 2);
        var e2 = grid1.Entities.First(e => e.PlayerId == 3);

        // Move E2 to (4, 3) which is adjacent (Left) to E1 at (5, 3)
        GridSnapshot currentGrid = grid1;
        while (true)
        {
            var curE2 = currentGrid.Entities.First(e => e.Id == e2.Id);
            if (curE2.X == 4 && curE2.Y == 3)
                break;

            Direction dir;
            if (curE2.X < 4) dir = Direction.Right;
            else if (curE2.X > 4) dir = Direction.Left;
            else if (curE2.Y < 3) dir = Direction.Down;
            else dir = Direction.Up;

            var (nextGrid, _) = arena.Step(TickCommands.Collapse(new Command[]
            {
                new MoveCommand(e2.PlayerId, e2.Id, dir)
            }));
            currentGrid = nextGrid;
        }

        // Damage E1 down to 20 health (8 attacks from E0)
        for (int i = 0; i < 8; i++)
        {
            var (g, _) = arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(e0.PlayerId, e0.Id, Direction.Up)
            }));
            currentGrid = g;
        }

        var victimBefore = currentGrid.Entities.First(e => e.Id == e1.Id);
        Assert.Equal(20, victimBefore.Health);

        // Both E0 (attacking Up) and E2 (attacking Right) attack E1 in the same tick!
        var (finalGrid, finalEvts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new AttackCommand(e0.PlayerId, e0.Id, Direction.Up),
            new AttackCommand(e2.PlayerId, e2.Id, Direction.Right)
        }));

        var death = finalEvts.OfType<EntityDeathEvent>().Single();
        Assert.Equal(e1.Id, death.VictimID);
        Assert.Contains(e0.Id, death.KillerIDs!);
        Assert.Contains(e2.Id, death.KillerIDs!);

        // Victim removed from grid
        Assert.DoesNotContain(finalGrid.Entities, e => e.Id == e1.Id);
    }

    [Fact]
    public void MutualKill_BothEntitiesDieAndCreditEachOther()
    {
        // Seed 18: E0 at (5,4) and E1 at (5,3)
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        // Both attack each other 9 times -> both drop to 10 health
        for (int t = 2; t <= 10; t++)
        {
            arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(1, 0, Direction.Up),
                new AttackCommand(2, 1, Direction.Down)
            }));
        }

        // 10th mutual attack: both deliver lethal damage simultaneously
        var (finalGrid, finalEvts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new AttackCommand(1, 0, Direction.Up),
            new AttackCommand(2, 1, Direction.Down)
        }));

        var deaths = finalEvts.OfType<EntityDeathEvent>().ToList();
        Assert.Equal(2, deaths.Count);

        var death0 = deaths.Single(d => d.VictimID == 0);
        Assert.Contains(1, death0.KillerIDs!);

        var death1 = deaths.Single(d => d.VictimID == 1);
        Assert.Contains(0, death1.KillerIDs!);

        // Both entities are removed from grid
        Assert.Empty(finalGrid.Entities);
    }
}
