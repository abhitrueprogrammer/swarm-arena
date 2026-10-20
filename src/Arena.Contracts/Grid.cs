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
}


