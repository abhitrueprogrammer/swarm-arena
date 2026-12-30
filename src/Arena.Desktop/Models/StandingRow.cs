using CommunityToolkit.Mvvm.ComponentModel;

public sealed partial class StandingRow : ObservableObject
{
    public int PlayerId { get; }

    [ObservableProperty]
    private int kills;

    [ObservableProperty]
    private int deaths;

    [ObservableProperty]
    private int aliveCount;

    [ObservableProperty]
    private bool isLocalPlayer;

    public StandingRow(int playerId) => PlayerId = playerId;
}