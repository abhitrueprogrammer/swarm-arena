namespace Arena.Bot.Core;

public sealed record StrategyDefinition(
    string Id,
    string DisplayName,
    string Description,
    Func<IEntityStrategy> Create);

public static class BuiltInStrategies
{
    public static IReadOnlyList<StrategyDefinition> All { get; } =
    [
        new(
            "hunter",
            "Hunter",
            "Chases the nearest enemy (X before Y) and attacks when adjacent.",
            () => new HunterStrategy()),
        new(
            "random-walker",
            "Random Walker",
            "Moves randomly and attacks adjacent enemies.",
            () => new RandomWalkerStrategy()),
        new(
            "pre-fire-kiter",
            "Pre-Fire Kiter",
            "Attacks empty tile enemies step into, then retreats.",
            () => new PreFireKiterStrategy()),
        new(
            "even-step-evader",
            "Even-Step Evader",
            "Keeps even tile distance so chasers can't reach it.",
            () => new EvenStepEvaderStrategy()),
        new(
            "move-blocker",
            "Move Blocker",
            "Steps onto enemies' next tile to cancel their move.",
            () => new MoveBlockerStrategy()),
        new(
            "low-hp-finisher",
            "Low-HP Finisher",
            "Hovers outside fights and steals low-HP kills.",
            () => new LowHpFinisherStrategy()),
        new(
            "vendetta-chaser",
            "Vendetta Chaser",
            "Locks onto whoever hits it and never retreats.",
            () => new VendettaChaserStrategy()),
        new(
            "surround-pack",
            "Surround Pack",
            "Up to 4 allies pincer the same enemy from all sides.",
            () => new SurroundPackStrategy()),
        new(
            "reflect-tank",
            "Reflect Tank",
            "Grabs Reflect Shield, dives into crowds to reflect.",
            () => new ReflectTankStrategy()),
        new(
            "powerup-denier",
            "Power-Up Denier",
            "Races to every pickup to starve enemies of buffs.",
            () => new PowerUpDenierStrategy()),
        new(
            "rail-sniper",
            "Rail Sniper",
            "Grabs Piercing Lance and shoots through allies.",
            () => new RailSniperStrategy()),
        new(
            "smart-looter",
            "Smart Looter",
            "Picks best power-up by distance; keeps better buffs.",
            () => new SmartLooterStrategy()),
    ];
}