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
    int AttackPower,
    ActiveBuff? Buff = null);



public sealed record GridSnapshot
{
    private readonly IReadOnlyList<EntitySnapshot> _entities;
    private readonly IReadOnlyList<PowerUpSnapshot> _powerUps = Array.Empty<PowerUpSnapshot>();
    public int Tick { get; init; }
    public int MatchId { get; init; }
    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<EntitySnapshot> Entities => _entities;
    public IReadOnlyList<PowerUpSnapshot> PowerUps
    {
        get => _powerUps;
        init => _powerUps = (value ?? Array.Empty<PowerUpSnapshot>()).ToList().AsReadOnly();
    }     // Parameter type must match Entities (IReadOnlyList<EntitySnapshot>) for System.Text.Json constructor binding.
    [JsonConstructor]

    public GridSnapshot(int width, int height, IReadOnlyList<EntitySnapshot> entities)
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