using Arena.Contracts;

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
    ActiveBuff? Buff = null,
     int? DiedAtTick = null);