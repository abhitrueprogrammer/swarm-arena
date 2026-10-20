namespace Arena.Contracts;

public record Entity
{
    public int Id { get; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Deaths { get; set; } = 0;

    public int Kills { get; set; } = 0;

    public int Health { get; set; } = 100;

    public Entity(int id, int x, int y)
    {
        Id = id;
        X = x;
        Y = y;
    }
}