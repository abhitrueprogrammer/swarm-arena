namespace Arena.Desktop.Models;

public sealed record TrackedEntity(
    int Id,
    int PlayerId,
    int X,
    int Y,
    bool IsAlive,
    int Deaths,
    int Kills,
    int Health,
    int AttackPower,
     int? DiedAtTick = null);