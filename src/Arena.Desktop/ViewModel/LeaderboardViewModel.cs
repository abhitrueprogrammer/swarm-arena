using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using Arena.Desktop.ViewModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
namespace Arena.Desktop.ViewModel
{
    public record LeaderboardRankedEntry(int Rank, int PlayerId, int Kills);
    public sealed record Standings(
        int PlayerId,
        int Kills,
        int Deaths,
        int AliveCount,
        bool IsLocalPlayer);

    public partial class LeaderboardViewModel : ObservableObject, IDisposable
    {
        public const int MatchDurationTicks = GameRules.MatchDurationTicks;
        public const double TicksPerSecond = GameRules.TicksPerSecond;


        [ObservableProperty]
        private string matchTimeRemainingText = string.Empty;

        [ObservableProperty]
        private LeaderboardRankedEntry[] globalTop = Array.Empty<LeaderboardRankedEntry>();
        [ObservableProperty]
        private Standings[] standings = Array.Empty<Standings>();
        [ObservableProperty]
        private bool isBannerVisible = false;

        [ObservableProperty]
        private string bannerText = string.Empty;
        private readonly ArenaViewModel _arena;
        private readonly IArenaConnectionService _arenaService;
        public LeaderboardViewModel(ArenaViewModel arena, IArenaConnectionService arenaService)
        {
            ArgumentNullException.ThrowIfNull(arenaService);

            ArgumentNullException.ThrowIfNull(arena);
            _arena = arena;
            _arenaService = arenaService;
            _arena.TickReceived += OnTickReceived;
            _arenaService.LeaderboardReceived += OnLeaderboardUpdated;
        }

        private void OnLeaderboardUpdated(LeaderboardEntry[] entries)
        {
            void ApplyLeaderboard()
            {
                GlobalTop = entries
                    .Select((e, i) => new LeaderboardRankedEntry(i + 1, e.PlayerId, e.Kills))
                    .ToArray();
            }

            UiDispatcher.Dispatch(ApplyLeaderboard);
        }
        private void OnTickReceived(GridSnapshot? grid, IReadOnlyList<Event> events, IReadOnlyDictionary<int, TrackedEntity> trackedEntities)
        {
            foreach (var ev in events)
            {
                if (ev is MatchEnded ended)
                {
                    var outcome = ended.WinnerIds switch
                    {
                        [var id] when id > 0 => $"Winner: Player {id}",
                        { Length: > 1 } ids => $"Draw: Players {string.Join(", ", ids)}",
                        _ => "Winner: No winner"
                    };
                    BannerText = $"Match #{ended.MatchId} ended — {outcome}";
                    IsBannerVisible = true;
                }
            }

            var localPlayerId = _arena.LocalPlayerId;
            var standings = trackedEntities.Values
                .GroupBy(e => e.PlayerId)
                .Select(g =>
                {
                    var playerId = g.Key;
                    var kills = g.Sum(e => e.Kills);
                    var deaths = g.Sum(e => e.Deaths);
                    var aliveCount = g.Count(e => e.IsAlive);
                    return new Standings(playerId, kills, deaths, aliveCount, playerId == localPlayerId);
                })
                .OrderByDescending(s => s.Kills)
                .ThenBy(s => s.Deaths)
                .ThenBy(s => s.PlayerId)
                .ToArray();

            if (!standings.SequenceEqual(Standings))
            {
                Standings = standings;
            }
        }

        [RelayCommand]
        private void DismissBanner()
        {
            IsBannerVisible = false;
        }

        public void Dispose()
        {
            _arena.TickReceived -= OnTickReceived;
            _arenaService.LeaderboardReceived -= OnLeaderboardUpdated;
        }
        public void ClearForLogout()
        {
            GlobalTop = Array.Empty<LeaderboardRankedEntry>();
            Standings = Array.Empty<Standings>();
            IsBannerVisible = false;
            BannerText = string.Empty;
        }
    }
}