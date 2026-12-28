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
        Assert.Equal(e1.Id, death.VictimId);
        Assert.NotNull(death.KillerIds);
        Assert.Single(death.KillerIds!);
        Assert.Equal(e0.Id, death.KillerIds[0]);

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
        Assert.Equal(e1.Id, death.VictimId);
        Assert.Contains(e0.Id, death.KillerIds!);
        Assert.Contains(e2.Id, death.KillerIds!);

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

        var death0 = deaths.Single(d => d.VictimId == 0);
        Assert.Contains(1, death0.KillerIds!);

        var death1 = deaths.Single(d => d.VictimId == 1);
        Assert.Contains(0, death1.KillerIds!);

        // Both entities are removed from grid
        Assert.Empty(finalGrid.Entities);
    }

    [Fact]
    public void FriendlyFire_DealsDamage_DoesNotAwardKillCredit()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3) — both owned by player 1
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1), // E0
            new JoinCommand(1)  // E1
        }));

        var e0 = grid1.Entities.First(e => e.Id == 0);
        var e1 = grid1.Entities.First(e => e.Id == 1);

        // 10 friendly-fire attacks kill E1
        GridSnapshot finalGrid = grid1;
        IReadOnlyList<Event> finalEvts = Array.Empty<Event>();
        for (int t = 2; t <= 11; t++)
        {
            (finalGrid, finalEvts) = arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(e0.PlayerId, e0.Id, Direction.Up)
            }));
        }

        // Friendly hit event is still emitted
        Assert.Single(finalEvts.OfType<EntityHitEvent>());

        // Victim dies, but no killer credit is recorded
        var death = finalEvts.OfType<EntityDeathEvent>().Single();
        Assert.Equal(e1.Id, death.VictimId);
        Assert.Empty(death.KillerIds!);
        Assert.Empty(death.KillerPlayerIds!);

        var e0After = finalGrid.Entities.First(e => e.Id == e0.Id);
        Assert.Equal(0, e0After.Kills);
        Assert.DoesNotContain(finalGrid.Entities, e => e.Id == e1.Id);
    }

    [Fact]
    public void SimultaneousKill_SamePlayerMultipleBots_CreditsOnlyOneKillPerPlayer()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3), E2 joins for player 1 as well
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1), // E0 (player 1)
            new JoinCommand(2), // E1 (player 2 victim)
            new JoinCommand(1)  // E2 (player 1 second bot)
        }));

        var e0 = grid1.Entities.First(e => e.Id == 0);
        var e1 = grid1.Entities.First(e => e.Id == 1);
        var e2 = grid1.Entities.First(e => e.Id == 2);

        // Move E2 to (4, 3) adjacent (Left) to E1 at (5, 3)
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

        // Bring E1 down to 20 HP (8 attacks from E0)
        for (int i = 0; i < 8; i++)
        {
            (currentGrid, _) = arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(e0.PlayerId, e0.Id, Direction.Up)
            }));
        }

        Assert.Equal(20, currentGrid.Entities.First(e => e.Id == e1.Id).Health);

        // Both player 1 bots hit E1 in the same lethal tick
        var (finalGrid, finalEvts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new AttackCommand(e0.PlayerId, e0.Id, Direction.Up),
            new AttackCommand(e2.PlayerId, e2.Id, Direction.Right)
        }));

        // Both hits occurred
        Assert.Equal(2, finalEvts.OfType<EntityHitEvent>().Count());

        // Only 1 kill credited for player 1
        var death = finalEvts.OfType<EntityDeathEvent>().Single();
        Assert.Equal(e1.Id, death.VictimId);
        Assert.Single(death.KillerIds!);
        Assert.Single(death.KillerPlayerIds!);
        Assert.Equal(1, death.KillerPlayerIds![0]);

        var totalPlayer1Kills = finalGrid.Entities.Where(e => e.PlayerId == 1).Sum(e => e.Kills);
        Assert.Equal(1, totalPlayer1Kills);
    }

    [Fact]
    public void SimultaneousKill_AllLethalTickEnemyPlayersCredited_IncludingEarlierHits()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3), E2 (player 3) moves to (4,3)
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1), // E0
            new JoinCommand(2), // E1 (victim)
            new JoinCommand(3)  // E2
        }));

        var e0 = grid1.Entities.First(e => e.Id == 0);
        var e1 = grid1.Entities.First(e => e.Id == 1);
        var e2 = grid1.Entities.First(e => e.Id == 2);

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

            (currentGrid, _) = arena.Step(TickCommands.Collapse(new Command[]
            {
                new MoveCommand(e2.PlayerId, e2.Id, dir)
            }));
        }

        // Bring E1 down to 20 HP (8 attacks from E0)
        for (int i = 0; i < 8; i++)
        {
            (currentGrid, _) = arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(e0.PlayerId, e0.Id, Direction.Up)
            }));
        }

        // E0 drops 20 -> 10, E2 drops 10 -> 0 in the same tick: BOTH get 1 kill
        var (finalGrid, finalEvts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new AttackCommand(e0.PlayerId, e0.Id, Direction.Up),
            new AttackCommand(e2.PlayerId, e2.Id, Direction.Right)
        }));

        var death = finalEvts.OfType<EntityDeathEvent>().Single();
        Assert.Equal(2, death.KillerIds!.Length);
        Assert.Equal(1, finalGrid.Entities.First(e => e.Id == e0.Id).Kills);
        Assert.Equal(1, finalGrid.Entities.First(e => e.Id == e2.Id).Kills);
    }
}
