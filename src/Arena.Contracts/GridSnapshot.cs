using System.Text.Json.Serialization;

namespace Arena.Contracts;

public sealed record EntitySnapshot(
    int Id,
    int PlayerId,
    int X,
    int Y,
    bool IsAlive,
    int Deaths,
    int Kills,
    int Health,
    int AttackPower);



public sealed record GridSnapshot
{
    private readonly IReadOnlyList<EntitySnapshot> _entities;

    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<EntitySnapshot> Entities => _entities;

    // needs to be public for client to create object using serialised json. tag not needed strictly, but why not
    [JsonConstructor]
    public GridSnapshot(int width, int height, IEnumerable<EntitySnapshot> entities)
    {
        Width = width;
        Height = height;
        _entities = (entities ?? Array.Empty<EntitySnapshot>()).ToList().AsReadOnly();
    }

    public EntitySnapshot? GetEntityAt(int x, int y)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return null;
        }

        return _entities.FirstOrDefault(entity => entity.X == x && entity.Y == y);
    }
}