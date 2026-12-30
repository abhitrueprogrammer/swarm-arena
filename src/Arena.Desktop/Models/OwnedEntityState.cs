using Arena.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Arena.Desktop.Models;

public partial class OwnedEntityState : ObservableObject
{
    [ObservableProperty]
    private int entityId;

    [ObservableProperty]
    private int x;

    [ObservableProperty]
    private int y;

    [ObservableProperty]
    private int health;

    [ObservableProperty]
    private int attackPower;

    [ObservableProperty]
    private int kills;

    [ObservableProperty]
    private int deaths;

    [ObservableProperty]
    private bool isAlive;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BuffSecondsRemaining))]
    private ActiveBuff? buff;

    public double BuffSecondsRemaining => (Buff?.TicksRemaining ?? 0) / GameRules.TicksPerSecond;

    [ObservableProperty]
    private int? diedAtTick;

    [ObservableProperty]
    private double respawnSecondsRemaining;

    [ObservableProperty]
    private EntityControlMode controlMode = EntityControlMode.Bot;

    [ObservableProperty]
    private string strategyId = string.Empty;

    [ObservableProperty]
    private string? lastFaultMessage;

    [ObservableProperty]
    private bool isChecked;


    public void UpdateRespawnCounter(int currentTick)
    {
        RespawnSecondsRemaining = DiedAtTick is int diedAt
        ? Math.Clamp((diedAt + GameRules.RespawnTicks - currentTick) / GameRules.TicksPerSecond, 0, GameRules.RespawnTicks / GameRules.TicksPerSecond)
        : 0;
    }
}
