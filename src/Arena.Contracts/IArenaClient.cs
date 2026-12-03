using Arena.Contracts;



public interface IArenaClient
{
    Task OnTick(GridSnapshot grid, IReadOnlyList<Event> events);
    Task ReceiveMessage(string message);
    Task OnLeaderboard(LeaderboardEntry[] top5);
}