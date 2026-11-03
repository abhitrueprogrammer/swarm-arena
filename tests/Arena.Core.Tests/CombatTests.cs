using Arena.Contracts;

namespace Arena.Core.Tests;

public class CombatTests
{
    [Fact]
    public void AdjacentAttack_Deals10Damage_EmitsEntityHitEvent()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3)
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        var e0 = grid1.Entities.First(e => e.PlayerId == 1);
        var e1 = grid1.Entities.First(e => e.PlayerId == 2);

        // E0 attacks Up towards E1
        var (grid2, evts2) = arena.Step(TickCommands.Collapse(2, new Command[]
        {
            new AttackCommand(e0.Id, Direction.Up)
        }));

        var hit = evts2.OfType<EntityHitEvent>().Single();
        Assert.Equal(2, hit.Tick);
        Assert.Equal(e0.Id, hit.AttackerId);
        Assert.Equal(e1.Id, hit.VictimId);
        Assert.Equal(10, hit.Damage);

        // Victim health reduced from 100 to 90
        var e1After = grid2.Entities.First(e => e.Id == e1.Id);
        Assert.Equal(90, e1After.Health);
    }

    [Fact]
    public void AttackEmptyTile_EmitsActionCancelled_DoesNotCrash()
    {
        // Seed 18: E0 at (5,4); Left (4,4) is empty
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(1)
        }));

        var (_, evts2) = arena.Step(TickCommands.Collapse(2, new Command[]
        {
            new AttackCommand(0, Direction.Left)
        }));

        var cancel = evts2.OfType<ActionCancelled>().Single();
        Assert.Equal(0, cancel.EntityId);
        Assert.Equal(nameof(AttackCommand), cancel.CommandType);
        Assert.Contains("No target", cancel.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SimultaneousMutualAttacks_BothDealDamage()
    {
        // Seed 18: E0 at (5,4) and E1 at (5,3)
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        // E0 attacks Up (hitting E1); E1 attacks Down (hitting E0)
        var (grid2, evts2) = arena.Step(TickCommands.Collapse(2, new Command[]
        {
            new AttackCommand(0, Direction.Up),
            new AttackCommand(1, Direction.Down)
        }));

        var hits = evts2.OfType<EntityHitEvent>().ToList();
        Assert.Equal(2, hits.Count);

        var hitOn1 = hits.Single(h => h.VictimId == 1);
        Assert.Equal(0, hitOn1.AttackerId);
        Assert.Equal(10, hitOn1.Damage);

        var hitOn0 = hits.Single(h => h.VictimId == 0);
        Assert.Equal(1, hitOn0.AttackerId);
        Assert.Equal(10, hitOn0.Damage);

        var e0After = grid2.Entities.First(e => e.Id == 0);
        var e1After = grid2.Entities.First(e => e.Id == 1);
        Assert.Equal(90, e0After.Health);
        Assert.Equal(90, e1After.Health);
    }

    [Fact]
    public void DeadBot_Attack_BlockedAndCancelled()
    {
        // Seed 18: kill E1 over ticks 2..11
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

        // At tick 12, dead E1 attempts to attack Down
        var (_, evts12) = arena.Step(TickCommands.Collapse(12, new Command[]
        {
            new AttackCommand(1, Direction.Down)
        }));

        var cancel = evts12.OfType<ActionCancelled>().Single();
        Assert.Equal(1, cancel.EntityId);
        Assert.Contains("dead", cancel.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NonExistentBot_Attack_CancelledWithoutCrashing()
    {
        var arena = new ArenaObject(42);
        var (_, evts) = arena.Step(TickCommands.Collapse(1, new Command[]
        {
            new AttackCommand(999, Direction.Up)
        }));

        var cancel = evts.OfType<ActionCancelled>().Single();
        Assert.Equal(999, cancel.EntityId);
        Assert.Contains("not exist", cancel.Reason, StringComparison.OrdinalIgnoreCase);
    }
}
