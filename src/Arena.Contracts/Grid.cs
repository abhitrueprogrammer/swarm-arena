namespace Arena.Contracts;
// build the grid, entities, command types, and the tick phases

public class Grid
{
    public int Width { get; }
    public int Height { get; }

    private readonly Entity?[,] _cells;
    private readonly List<int> _free;     // free cell indexes (index = y * Width + x)
    private readonly int[] _freePos;      // position of each cell in _free, or -1 if occupied

    public Grid(int width, int height)
    {
        Width = width;
        Height = height;
        _cells = new Entity?[width, height];
        _free = new List<int>(width * height);
        _freePos = new int[width * height];

        MarkAllFree(0, 0);


    }

    public int FreeCount => _free.Count;

    public bool InBounds(int x, int y) =>
        x >= 0 && x < Width && y >= 0 && y < Height;

    public bool IsFree(int x, int y) =>
        InBounds(x, y) && _cells[x, y] == null;

    public Entity? GetEntityAt(int x, int y) =>
        InBounds(x, y) ? _cells[x, y] : null;

    public GridSnapshot CreateSnapshot()
    {
        var entities = new List<EntitySnapshot>();

        for (var x = 0; x < Width; x++)
        {
            for (var y = 0; y < Height; y++)
            {
                if (_cells[x, y] is not { } entity)
                {
                    continue;
                }

                entities.Add(new EntitySnapshot(
                    entity.Id,
                    entity.PlayerId,
                    entity.Position.X,
                    entity.Position.Y,
                    entity.IsAlive,
                    entity.Deaths,
                    entity.Kills,
                    entity.Health,
                    entity.AttackPower,
                    entity.Buff));
            }
        }

        return new GridSnapshot(Width, Height, entities);
    }

    public bool TryPlace(int x, int y, Entity entity)
    {
        if (!IsFree(x, y))
            return false;

        _cells[x, y] = entity;
        entity.Position = new Position(x, y);
        MarkOccupied(ToIndex(x, y));
        return true;
    }

    public bool Contains(Entity entity) => _cells[entity.Position.X, entity.Position.Y] == entity;
    public void Remove(Entity entity)
    {
        if (GetEntityAt(entity.Position.X, entity.Position.Y) != entity)
            throw new InvalidOperationException(
                $"Entity {entity.Id} is not at ({entity.Position.X}, {entity.Position.Y}).");

        _cells[entity.Position.X, entity.Position.Y] = null;
        MarkFree(ToIndex(entity.Position.X, entity.Position.Y));
    }

    public bool TryMove(int x, int y, Entity entity)
    {
        if (!IsFree(x, y))
            return false;

        Remove(entity);
        TryPlace(x, y, entity);   // always succeeds: target was checked above
        return true;
    }

    public bool TryMove(Entity entity, Direction direction)
    {
        var (x, y) = DirectionExtensions.GetDestinationCoords(entity.Position.X, entity.Position.Y, direction);
        return TryMove(x, y, entity);
    }

    public bool TryGetRandomFreeCell(Random rng, out int x, out int y)
    {
        if (_free.Count == 0)
        {
            x = y = -1;
            return false;
        }

        int i = _free[rng.Next(_free.Count)];
        x = i % Width;
        y = i / Width;
        return true;
    }
    public bool TryGetRandomFreeCell(Random rng, Func<int, int, bool> isAllowed, out int x, out int y)
    {
        var candidates = new List<int>();
        foreach (var idx in _free)
        {
            var cx = idx % Width;
            var cy = idx / Width;
            if (isAllowed(cx, cy))
            {
                candidates.Add(idx);
            }
        }

        if (candidates.Count == 0)
        {
            x = y = -1;
            return false;
        }

        var chosen = candidates[rng.Next(candidates.Count)];
        x = chosen % Width;
        y = chosen / Width;
        return true;
    }
    private int ToIndex(int x, int y) => y * Width + x;

    private void MarkOccupied(int i)
    {
        int pos = _freePos[i];
        int last = _free[^1];

        _free[pos] = last;            // move last free cell into the gap
        _freePos[last] = pos;
        _free.RemoveAt(_free.Count - 1);
        _freePos[i] = -1;
    }

    private void MarkFree(int i)
    {
        _freePos[i] = _free.Count;
        _free.Add(i);
    }
    private void MarkAllFree(int x, int y)
    {
        for (int i = 0; i < Width * Height; i++)
        {
            _freePos[i] = i;
            _free.Add(i);
        }
    }

    public void Reset()
    {
        Array.Clear(_cells, 0, _cells.Length);
        _free.Clear();
        // reset free cells
        MarkAllFree(0, 0);
    }
}