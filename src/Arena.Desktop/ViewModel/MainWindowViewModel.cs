using Arena.Contracts;
using Arena.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;

namespace Arena.Desktop.ViewModel
{
    public partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        public event EventHandler? LoginRequested;
        private readonly IArenaConnectionService _arenaService;
        private readonly IArenaAuthService _authService;
        private readonly BotRunnerService _botRunnerService;
        public ArenaViewModel Arena { get; }

        public LeaderboardViewModel Leaderboard { get; }
        public EntityRosterViewModel Roster { get; }
        public EventFeedViewModel EventFeed { get; }

        [ObservableProperty]
        ConnectionState connectionState = ConnectionState.Disconnected;

        [ObservableProperty]
        string serverUrl = string.Empty;

        [ObservableProperty]
        string username = string.Empty;



        public MainWindowViewModel(
            ArenaViewModel arena,
            EntityRosterViewModel roster,
            LeaderboardViewModel leaderboard,
            EventFeedViewModel eventFeed,
            IArenaConnectionService arenaService,
            BotRunnerService botRunnerService,
            IArenaAuthService authService)
        {
            ArgumentNullException.ThrowIfNull(arena);
            ArgumentNullException.ThrowIfNull(roster);
            ArgumentNullException.ThrowIfNull(arenaService);
            ArgumentNullException.ThrowIfNull(authService);
            ArgumentNullException.ThrowIfNull(botRunnerService);
            ArgumentNullException.ThrowIfNull(leaderboard);
            Arena = arena;
            Leaderboard = leaderboard;
            Roster = roster;
            EventFeed = eventFeed;
            _arenaService = arenaService;
            _authService = authService;
            _botRunnerService = botRunnerService;
            _arenaService.StateChanged += HandleConnectionStateChanged;
        }
        [RelayCommand]
        public async Task LogoutAsync()
        {
            await _arenaService.DisconnectAsync();
            await _authService.LogoutAsync(CancellationToken.None);
            ResetArenaState();
            Leaderboard.ClearForLogout();
            EventFeed.ClearForLogout();
            SetLoginState(string.Empty, string.Empty, 0);
            Roster.ClearForLogout();
            LoginRequested?.Invoke(this, EventArgs.Empty);

            
        }

        private void HandleConnectionStateChanged(ConnectionState newState)
        {
            UiDispatcher.Dispatch(() => ConnectionState = newState);
        }
        public void ResetArenaState()
        {
            Arena.ClearTrackedEntities();
Arena.MatchTimeRemainingText = string.Empty;
            Arena.LatestSnapshot = new GridSnapshot(
                GameRules.GridWidth,
                GameRules.GridHeight,
                []);
            Arena.LocalPlayerId = 0;
            Arena.SelectedEntityId = null;
            Arena.SelectedEntity = null;
            Arena.MatchId = null;
        }
        public void SetLoginState(string serverUrl, string username, int localPlayerId)
        {
            ServerUrl = serverUrl;
            Username = username;
            Arena.LocalPlayerId = localPlayerId;
            _botRunnerService.Reset(localPlayerId);
        }
        public void Dispose()
        {
            _arenaService.StateChanged -= HandleConnectionStateChanged;
        }
    }
}
