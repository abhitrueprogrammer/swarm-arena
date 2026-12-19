using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Windows;

namespace Arena.Desktop.ViewModel
{
    public partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        public event EventHandler? LoginRequested;
        private readonly IArenaConnectionService _arenaService;
        private readonly IArenaAuthService _authService;
        [ObservableProperty]
        ArenaViewModel arena;

        [ObservableProperty]
        ConnectionState connectionState = ConnectionState.Disconnected;

        [ObservableProperty]
        string serverUrl = string.Empty;

        [ObservableProperty]
        string username = string.Empty;

        [ObservableProperty]
        int playerId;

        [ObservableProperty]
        bool isSpectatorOnly;



        public MainWindowViewModel(ArenaViewModel arena, IArenaConnectionService arenaService, IArenaAuthService authService)
        {
            ArgumentNullException.ThrowIfNull(arena);
            ArgumentNullException.ThrowIfNull(arenaService);
            ArgumentNullException.ThrowIfNull(authService);
            this.arena = arena;
            _arenaService = arenaService;
            _authService = authService;
            _arenaService.StateChanged += HandleConnectionStateChanged;
        }
        [RelayCommand]
        public async Task LogoutAsync()
        {
            await _arenaService.DisconnectAsync();
            _authService.Logout();
            ResetArenaState();
            SetLoginState(string.Empty, string.Empty, 0);
            LoginRequested?.Invoke(this, EventArgs.Empty);
        }

        private void HandleConnectionStateChanged(ConnectionState newState)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                ConnectionState = newState;
                return;
            }

            if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                dispatcher.BeginInvoke(() => ConnectionState = newState);
            }
        }
        public void ResetArenaState()
        {
            arena.LatestSnapshot = new Arena.Contracts.GridSnapshot(32, 32, []);
            arena.LocalPlayerId = 0;
            arena.SelectedEntityId = null;
            arena.SelectedEntity = null;
            arena.MatchId = null;
        }
        public void SetLoginState(string serverUrl, string username, int playerId)
        {
            ServerUrl = serverUrl;
            Username = username;
            PlayerId = playerId;
        }
        public void Dispose()
        {
            _arenaService.StateChanged -= HandleConnectionStateChanged;
        }
    }
}
