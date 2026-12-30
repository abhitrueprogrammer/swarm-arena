using System.Collections.ObjectModel;
using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using Arena.Desktop.ViewModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
namespace Arena.Desktop.ViewModel
{
    public record LeaderboardRankedEntry(int Rank, int PlayerId, int Kills);

    public partial class LeaderboardViewModel : ObservableObject, IDisposable
    {
        public const int MatchDurationTicks = GameRules.MatchDurationTicks;
        public const double TicksPerSecond = GameRules.TicksPerSecond;


        [ObservableProperty]
        private string matchTimeRemainingText = string.Empty;

        [ObservableProperty]
        private LeaderboardRankedEntry[] globalTop = Array.Empty<LeaderboardRankedEntry>();
        public ObservableCollection<StandingRow> Standings { get; } = new();
        private readonly Dictionary<int, StandingRow> _rowsByPlayer = new();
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

            SyncStandings(trackedEntities, _arena.LocalPlayerId);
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
            _rowsByPlayer.Clear();
            Standings.Clear();
            IsBannerVisible = false;
            BannerText = string.Empty;
        }
        private void SyncStandings(IReadOnlyDictionary<int, TrackedEntity> trackedEntities, int localPlayerId)
        {
            var next = trackedEntities.Values
                .GroupBy(e => e.PlayerId)
                .Select(g => (
                    PlayerId: g.Key,
                    Kills: g.Sum(e => e.Kills),
                    Deaths: g.Sum(e => e.Deaths),
                    AliveCount: g.Count(e => e.IsAlive)))
                .OrderByDescending(s => s.Kills)
                .ThenBy(s => s.Deaths)
                .ThenBy(s => s.PlayerId)
                .ToList();

            var activeIds = next.Select(s => s.PlayerId).ToHashSet();

            for (int i = Standings.Count - 1; i >= 0; i--)
            {
                var row = Standings[i];
                if (!activeIds.Contains(row.PlayerId))
                {
                    Standings.RemoveAt(i);
                    _rowsByPlayer.Remove(row.PlayerId);
                }
            }

            for (int i = 0; i < next.Count; i++)
            {
                var s = next[i];
                if (!_rowsByPlayer.TryGetValue(s.PlayerId, out var row))
                {
                    row = new StandingRow(s.PlayerId);
                    _rowsByPlayer[s.PlayerId] = row;
                    Standings.Insert(i, row);
                }
                else
                {
                    int currentIndex = Standings.IndexOf(row);
                    if (currentIndex != i)
                        Standings.Move(currentIndex, i);
                }

                row.Kills = s.Kills;
                row.Deaths = s.Deaths;
                row.AliveCount = s.AliveCount;
                row.IsLocalPlayer = s.PlayerId == localPlayerId;
            }
        }
    }
}