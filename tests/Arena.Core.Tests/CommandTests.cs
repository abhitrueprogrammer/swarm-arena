using Arena.Contracts;

namespace Arena.Core.Tests;

public class CommandTests
{
    [Theory]
    [InlineData(5, 5, Direction.Up, 5, 4)]
    [InlineData(5, 5, Direction.Down, 5, 6)]
    [InlineData(5, 5, Direction.Left, 4, 5)]
    [InlineData(5, 5, Direction.Right, 6, 5)]
    public void DirectionExtensions_GetDestinationCoords_CalculatesCorrectly(
        int srcX, int srcY, Direction direction, int expectedX, int expectedY)
    {
        var (x, y) = DirectionExtensions.GetDestinationCoords(srcX, srcY, direction);
        Assert.Equal(expectedX, x);
        Assert.Equal(expectedY, y);
    }

    [Fact]
    public void DirectionExtensions_ThrowsOnInvalidDirection()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DirectionExtensions.GetDestinationCoords(0, 0, (Direction)999));
    }

    [Fact]
    public void CommandTypes_InstantiateWithCorrectProperties()
    {
        var move = new MoveCommand(entityId: 1, Direction.Left);
        Assert.Equal(1, move.EntityId);
        Assert.Equal(Direction.Left, move.Direction);

        var attack = new AttackCommand(entityId: 2, Direction.Right);
        Assert.Equal(2, attack.EntityId);
        Assert.Equal(Direction.Right, attack.Direction);

        var join = new JoinCommand(playerId: 100);
        Assert.Equal(100, join.PlayerId);

        var disconnect = new DisconnectCommand(playerId: 200);
        Assert.Equal(200, disconnect.PlayerId);
    }

    [Fact]
    public void TickCommands_Collapse_SeparatesLifecycleAndActions()
    {
        var drained = new Command[]
        {
            new JoinCommand(1),
            new MoveCommand(entityId: 10, Direction.Up),
            new DisconnectCommand(2),
            new AttackCommand(entityId: 20, Direction.Down)
        };

        var tickCmds = TickCommands.Collapse(tick: 5, drained);

        Assert.Equal(5, tickCmds.Tick);
        Assert.Equal(2, tickCmds.Lifecycle.Count);
        Assert.IsType<JoinCommand>(tickCmds.Lifecycle[0]);
        Assert.IsType<DisconnectCommand>(tickCmds.Lifecycle[1]);

        Assert.Equal(2, tickCmds.Actions.Count);
        Assert.IsType<MoveCommand>(tickCmds.Actions[10]);
        Assert.IsType<AttackCommand>(tickCmds.Actions[20]);
    }

    [Fact]
    public void TickCommands_Collapse_EnforcesLastActionWinsPerEntity()
    {
        var drained = new Command[]
        {
            new MoveCommand(entityId: 1, Direction.Up),
            new MoveCommand(entityId: 1, Direction.Down),
            new AttackCommand(entityId: 1, Direction.Right), // Final action for entity 1
            new MoveCommand(entityId: 2, Direction.Left)     // Action for entity 2
        };

        var tickCmds = TickCommands.Collapse(tick: 1, drained);

        Assert.Equal(2, tickCmds.Actions.Count);

        var entity1Action = tickCmds.Actions[1];
        Assert.IsType<AttackCommand>(entity1Action);
        Assert.Equal(Direction.Right, entity1Action.Direction);

        var entity2Action = tickCmds.Actions[2];
        Assert.IsType<MoveCommand>(entity2Action);
        Assert.Equal(Direction.Left, entity2Action.Direction);
    }
}
