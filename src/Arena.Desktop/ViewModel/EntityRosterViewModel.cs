using System.Collections.ObjectModel;
using System.Windows;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Arena.Desktop.ViewModel
{
    public partial class EntityRosterViewModel : ObservableObject
    {
        public const int MaxOwnedEntities = 10;

        internal int _pendingSpawns;

        public ObservableCollection<OwnedEntityState> OwnedEntities { get; } = new();

        public int OwnedCount => OwnedEntities.Count;

        public string DefaultStrategyId { get; } = "hunter";

        public IReadOnlyList<StrategyDescriptor> Strategies { get; }

        [ObservableProperty]
        StrategyDescriptor? selectedBulkStrategy;

        [ObservableProperty]
        bool isSpectatorOnly;

        private readonly ArenaViewModel _arenaViewModel;
        private readonly IArenaConnectionService _arenaConnectionService;
        private readonly BotRunnerService _botRunnerService;

        public EntityRosterViewModel(
            ArenaViewModel arenaViewModel,
            IArenaConnectionService arenaConnectionService,
            StrategyRegistry strategyRegistry,
            BotRunnerService botRunnerService)
        {
            ArgumentNullException.ThrowIfNull(arenaViewModel);
            ArgumentNullException.ThrowIfNull(arenaConnectionService);
            ArgumentNullException.ThrowIfNull(strategyRegistry);
            ArgumentNullException.ThrowIfNull(botRunnerService);
            _arenaViewModel = arenaViewModel;
            _arenaConnectionService = arenaConnectionService;
            _botRunnerService = botRunnerService;
            Strategies = strategyRegistry.Strategies;
            selectedBulkStrategy = strategyRegistry.TryGet(DefaultStrategyId, out var defaultStrategy)
                ? defaultStrategy
                : Strategies.FirstOrDefault();

            OwnedEntities.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(OwnedCount));
                NotifySpawnCommandsCanExecuteChanged();
            };

            _arenaConnectionService.StateChanged += HandleConnectionStateChanged;
        }

        partial void OnIsSpectatorOnlyChanged(bool value)
        {
            _botRunnerService.IsSuppressed = value;
            NotifySpawnCommandsCanExecuteChanged();
        }

        private bool CanSpawn() =>
            OwnedCount + _pendingSpawns < MaxOwnedEntities
            && !IsSpectatorOnly
            && _arenaConnectionService.State == ConnectionState.Connected;

        [RelayCommand(CanExecute = nameof(CanSpawn), AllowConcurrentExecutions = true)]
        public async Task SpawnOneAsync()
        {
            if (!CanSpawn())
            {
                return;
            }

            _pendingSpawns++;
            NotifySpawnCommandsCanExecuteChanged();
            try
            {
                await _arenaConnectionService.SpawnAsync();
            }
            catch
            {
                _pendingSpawns = Math.Max(0, _pendingSpawns - 1);
                NotifySpawnCommandsCanExecuteChanged();
            }
        }

        [RelayCommand(CanExecute = nameof(CanSpawn), AllowConcurrentExecutions = true)]
        public async Task FillToTenAsync()
        {
            var remaining = MaxOwnedEntities - (OwnedCount + _pendingSpawns);
            for (var i = 0; i < remaining; i++)
            {
                if (!CanSpawn())
                {
                    break;
                }

                await SpawnOneAsync();
            }
        }

        [RelayCommand]
        public void ApplyBulkStrategy()
        {
            if (SelectedBulkStrategy is null)
            {
                return;
            }
            foreach (var entity in OwnedEntities)
            {
                _botRunnerService.SetStrategy(entity.EntityId, SelectedBulkStrategy.Id);
            }
        }

        private void HandleConnectionStateChanged(ConnectionState _)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                NotifySpawnCommandsCanExecuteChanged();
                return;
            }

            if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                dispatcher.BeginInvoke(NotifySpawnCommandsCanExecuteChanged);
            }
        }

        private void NotifySpawnCommandsCanExecuteChanged()
        {
            SpawnOneCommand.NotifyCanExecuteChanged();
            FillToTenCommand.NotifyCanExecuteChanged();
        }
    }

}