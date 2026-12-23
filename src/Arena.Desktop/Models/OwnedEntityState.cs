using CommunityToolkit.Mvvm.ComponentModel;

namespace Arena.Desktop.Models;

public partial class OwnedEntityState : ObservableObject
{
    [ObservableProperty]
    private int entityId;

    [ObservableProperty]
    private int slotNumber;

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
    private int? diedAtTick;

    [ObservableProperty]
    private double respawnSecondsRemaining;

    [ObservableProperty]
    private EntityControlMode controlMode = EntityControlMode.Bot;

    [ObservableProperty]
    private string strategyId = string.Empty;

    [ObservableProperty]
    private string? lastFaultMessage;


    public void UpdateRespawnCounter(int currentTick)
    {
        RespawnSecondsRemaining = DiedAtTick is int diedAt
        ? Math.Max(0, (diedAt + 60 - currentTick) / 20.0)
        : 0;
    }
}
