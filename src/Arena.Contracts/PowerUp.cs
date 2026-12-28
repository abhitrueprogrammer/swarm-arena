using System.Text.Json.Serialization;

namespace Arena.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PowerUpType
{
    None = 0,
    RepairKit = 1,
    WhirlwindBlade = 2,
    PiercingLance = 3,
    ReflectShield = 4,
    ShockwaveCore = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DamageSource
{
    Melee = 0,
    Reflect = 1,
    PiercingLance = 2,
    Whirlwind = 3,
    Shockwave = 4
}
public sealed record PowerUpSnapshot(
    int Id,
    PowerUpType Type,
    int X,
    int Y,
    int TicksRemaining,
    int ArmingTicksRemaining = 0); // 0 = ready; kept flat to avoid polymorphic JSON/casts for one field

public readonly record struct ActiveBuff(PowerUpType Type, int TicksRemaining);
public static class PowerUpTypeExtensions
{
    public static bool IsTimedBuff(this PowerUpType type) => type switch
    {
        PowerUpType.ReflectShield => true,
        PowerUpType.WhirlwindBlade => true,
        PowerUpType.PiercingLance => true,
        _ => false
    };
}