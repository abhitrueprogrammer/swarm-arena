namespace Arena.Contracts;

public static class GameRules
{
    // Match & tick timing
    public const int TickIntervalMs = 50;                        // 20 Hz
    public const double TicksPerSecond = 1000.0 / TickIntervalMs; // 20.0 ticks/sec
    public const int MatchDurationTicks = 6000;                  // 5 min

    // Grid
    public const int GridWidth = 32;
    public const int GridHeight = 32;

    // Entities
    public const int MaxEntitiesPerPlayer = 10;
    public const int MaxHealth = 100;
    public const int BaseAttackPower = 10;
    public const int RespawnTicks = 60;                          // 3.0 s

    // Power-ups
    public const int PowerUpSpawnIntervalTicks = 40;             // 2.0 s
    public const int PowerUpTtlTicks = 200;                      // 10.0 s (after armed)
    public const int MaxActivePowerUps = 5;
    public const int RepairKitHealAmount = 50;
    public const int TimedBuffDurationTicks = 100;               // 5.0 s
    public const int ShockwaveArmingTicks = 40;                  // 2.0 s
    public const int ShockwaveDamage = 40;
    public const int ShockwaveRadius = 2;                        // 5×5 square
    public const int CentralZoneMin = 8;                         // Central 16×16: [8..23]
    public const int CentralZoneMax = 23;
}
