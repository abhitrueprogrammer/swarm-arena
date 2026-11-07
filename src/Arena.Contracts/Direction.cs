using Arena.Contracts;

public enum Direction
{
    Up,
    Down,
    Left,
    Right
}

public static class DirectionExtensions
{
    public static Direction GetDirectionTowards(Position from, Position to)
    {
        if (from.X < to.X)
        {
            return Direction.Right;
        }

        if (from.X > to.X)
        {
            return Direction.Left;
        }

        if (from.Y < to.Y)
        {
            return Direction.Down;
        }

        if (from.Y > to.Y)
        {
            return Direction.Up;
        }

        throw new ArgumentException(
            "Source and destination positions must be different.");
    }

    public static Position GetDestination(Position source, Direction direction)
    {
        var (x, y) = GetDestinationCoords(source.X, source.Y, direction);
        return new Position(x, y);
    }

    public static (int X, int Y) GetDestinationCoords(int sourceX, int sourceY, Direction direction)
    {
        return direction switch
        {
            Direction.Up    => (sourceX, sourceY - 1),
            Direction.Down  => (sourceX, sourceY + 1),
            Direction.Left  => (sourceX - 1, sourceY),
            Direction.Right => (sourceX + 1, sourceY),
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Invalid direction")
        };
    }
}