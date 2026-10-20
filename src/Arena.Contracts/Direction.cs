public enum Direction
{
    Up,
    Down,
    Left,
    Right
}

public static class DirectionExtensions
{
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