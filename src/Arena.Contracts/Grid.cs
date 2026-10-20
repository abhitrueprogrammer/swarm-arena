namespace Arena.Contracts;
// build the grid, entities, command types, and the tick phases
public record Grid
{
    public int Width { get; }
    public int Height { get; }

    private readonly Entity?[,] _cells;
    public Grid(int width, int height, List<Entity?> entities)
    {
        Width = width;
        Height = height;

        foreach (var entity in entities)
        {
            if (entity != null)
            {
                _cells[entity.X, entity.Y] = entity;
            }
        }

    }
    public Entity? GetEntityAt(int x, int y)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return null;
        }
        return _cells[x, y];
    }
    public void SetEntityAt(int x, int y, Entity? entity)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            throw new ArgumentOutOfRangeException($"Coordinates ({x}, {y}) are out of bounds.");
        }
        _cells[x, y] = entity;
    }
}


