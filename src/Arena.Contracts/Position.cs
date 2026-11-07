namespace Arena.Contracts;

public readonly record struct Position
{
    public int X { get; }
    public int Y { get; }

    public Position(int x, int y)
    {
        if (x < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        if (y < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }

        X = x;
        Y = y;
    }
}
