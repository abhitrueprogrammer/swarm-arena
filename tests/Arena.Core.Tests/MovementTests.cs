using Arena.Contracts;

namespace Arena.Core.Tests;

public class MovementTests
{
    [Fact]
    public void ValidMovement_UpdatesPositionAndGrid()
    {
        // Seed 18 spawns E0 at (5,4) and E1 at (5,3)
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        var e0 = grid1.Entities.First(e => e.PlayerId == 1);
        Assert.Equal(5, e0.X);
        Assert.Equal(4, e0.Y);

        // Move E0 Right to (6,4) which is empty
        var (grid2, evts2) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(e0.PlayerId, e0.Id, Direction.Right)
        }));

        var e0After = grid2.Entities.First(e => e.Id == e0.Id);
        Assert.Equal(6, e0After.X);
        Assert.Equal(4, e0After.Y);

        // Grid reflects move: old tile empty, new tile occupied
        Assert.Null(grid2.GetEntityAt(5, 4));
        Assert.NotNull(grid2.GetEntityAt(6, 4));
        Assert.Equal(e0.Id, grid2.GetEntityAt(6, 4)!.Id);
        Assert.Empty(evts2.OfType<ActionCancelled>());
    }

    [Fact]
    public void MovementOutOfBounds_BlockedAndCancelled()
    {
        // Seed 18 spawns E0 at (5,4)
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1)
        }));
        var e0 = grid1.Entities.First(e => e.PlayerId == 1);

        // Move left 5 times to reach (0,4)
        for (int i = 0; i < 5; i++)
        {
            arena.Step(TickCommands.Collapse(new Command[]
            {
                new MoveCommand(e0.PlayerId, e0.Id, Direction.Left)
            }));
        }

        var (atEdgeGrid, _) = arena.Step(TickCommands.Collapse(Array.Empty<Command>()));
        var edgeBot = atEdgeGrid.Entities.First(e => e.Id == e0.Id);
        Assert.Equal(0, edgeBot.X);
        Assert.Equal(4, edgeBot.Y);

        // Now move Left again from X=0 -> targets (-1, 4), out of bounds!
        var (blockedGrid, blockedEvts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(e0.PlayerId, e0.Id, Direction.Left)
        }));

        var cancel = blockedEvts.OfType<ActionCancelled>().Single();
        Assert.Equal(e0.Id, cancel.EntityId);
        Assert.Equal(nameof(MoveCommand), cancel.CommandType);
        Assert.Contains("out of bounds", cancel.Reason, StringComparison.OrdinalIgnoreCase);

        // Bot remains at (0,4)
        var botAfter = blockedGrid.Entities.First(e => e.Id == e0.Id);
        Assert.Equal(0, botAfter.X);
        Assert.Equal(4, botAfter.Y);
    }

    [Fact]
    public void MovementIntoOccupiedTile_BlockedAndCancelled()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3)
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        var e0 = grid1.Entities.First(e => e.PlayerId == 1);
        var e1 = grid1.Entities.First(e => e.PlayerId == 2);

        // E0 attempts to move Up into (5,3) where E1 is standing; E1 does not move
        var (grid2, evts2) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(e0.PlayerId, e0.Id, Direction.Up)
        }));

        var cancel = evts2.OfType<ActionCancelled>().Single();
        Assert.Equal(e0.Id, cancel.EntityId);
        Assert.Contains("occupied", cancel.Reason, StringComparison.OrdinalIgnoreCase);

        // Positions unchanged
        var e0After = grid2.Entities.First(e => e.Id == e0.Id);
        var e1After = grid2.Entities.First(e => e.Id == e1.Id);
        Assert.Equal(5, e0After.X);
        Assert.Equal(4, e0After.Y);
        Assert.Equal(5, e1After.X);
        Assert.Equal(3, e1After.Y);
    }

    [Fact]
    public void ContestedMovement_MultipleBotsTargetSameTile_AllBlocked()
    {
        // Seed 88 spawns E0 at (12,22) and E1 at (12,20)
        var arena = new ArenaObject(88);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        var e0 = grid1.Entities.First(e => e.PlayerId == 1);
        var e1 = grid1.Entities.First(e => e.PlayerId == 2);

        // Both target (12, 21) which is currently empty
        var (grid2, evts2) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(e0.PlayerId, e0.Id, Direction.Up),   // targets (12, 21)
            new MoveCommand(e1.PlayerId, e1.Id, Direction.Down)  // targets (12, 21)
        }));

        var cancellations = evts2.OfType<ActionCancelled>().ToList();
        Assert.Equal(2, cancellations.Count);
        Assert.All(cancellations, c =>
        {
            Assert.Equal(nameof(MoveCommand), c.CommandType);
            Assert.Contains("contested", c.Reason, StringComparison.OrdinalIgnoreCase);
        });

        // Neither moved
        var e0After = grid2.Entities.First(e => e.Id == e0.Id);
        var e1After = grid2.Entities.First(e => e.Id == e1.Id);
        Assert.Equal(12, e0After.X);
        Assert.Equal(22, e0After.Y);
        Assert.Equal(12, e1After.X);
        Assert.Equal(20, e1After.Y);
        Assert.Null(grid2.GetEntityAt(12, 21));
    }

    [Fact]
    public void SwapMovement_TwoBotsSwappingTiles_BothBlocked()
    {
        // Seed 18: E0 at (5,4), E1 at (5,3)
        var arena = new ArenaObject(18);
        var (grid1, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        var e0 = grid1.Entities.First(e => e.PlayerId == 1);
        var e1 = grid1.Entities.First(e => e.PlayerId == 2);

        // E0 moves Up into E1's tile; E1 moves Down into E0's tile
        var (grid2, evts2) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(e0.PlayerId, e0.Id, Direction.Up),
            new MoveCommand(e1.PlayerId, e1.Id, Direction.Down)
        }));

        var cancellations = evts2.OfType<ActionCancelled>().ToList();
        Assert.Equal(2, cancellations.Count);
        Assert.All(cancellations, c =>
        {
            Assert.Contains("occupied", c.Reason, StringComparison.OrdinalIgnoreCase);
        });

        // Neither moved; both remain at starting positions
        var e0After = grid2.Entities.First(e => e.Id == e0.Id);
        var e1After = grid2.Entities.First(e => e.Id == e1.Id);
        Assert.Equal(5, e0After.X);
        Assert.Equal(4, e0After.Y);
        Assert.Equal(5, e1After.X);
        Assert.Equal(3, e1After.Y);
    }

    [Fact]
    public void DeadBot_Movement_BlockedAndCancelled()
    {
        // Seed 18: kill E1 over ticks 2..11
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1),
            new JoinCommand(2)
        }));

        for (int t = 2; t <= 11; t++)
        {
            arena.Step(TickCommands.Collapse(new Command[]
            {
                new AttackCommand(1, 0, Direction.Up)
            }));
        }

        // At tick 12, E1 is dead; send MoveCommand for E1
        var (_, evts12) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(2, 1, Direction.Left)
        }));

        var cancel = evts12.OfType<ActionCancelled>().Single();
        Assert.Equal(1, cancel.EntityId);
        Assert.Contains("dead", cancel.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NonExistentBot_Movement_CancelledWithoutCrashing()
    {
        var arena = new ArenaObject(42);
        var (_, evts) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(1, 999, Direction.Up)
        }));

        var cancel = evts.OfType<ActionCancelled>().Single();
        Assert.Equal(999, cancel.EntityId);
        Assert.Contains("not exist", cancel.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MultipleMovesInSameTick_LastActionWinsExecution()
    {
        // Seed 18: E0 at (5,4)
        var arena = new ArenaObject(18);
        arena.Step(TickCommands.Collapse(new Command[]
        {
            new JoinCommand(1)
        }));

        // Submit multiple moves for E0 in the same tick: Up, Left, then Right
        var (grid2, _) = arena.Step(TickCommands.Collapse(new Command[]
        {
            new MoveCommand(1, 0, Direction.Up),
            new MoveCommand(1, 0, Direction.Left),
            new MoveCommand(1, 0, Direction.Right) // Last action
        }));

        var e0After = grid2.Entities.First(e => e.Id == 0);
        // E0 should have moved Right from (5,4) -> (6,4)
        Assert.Equal(6, e0After.X);
        Assert.Equal(4, e0After.Y);
    }
}
