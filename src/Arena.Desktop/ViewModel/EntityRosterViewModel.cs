using System.Collections.ObjectModel;
using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Arena.Desktop.ViewModel
{
    public partial class EntityRosterViewModel : ObservableObject, IDisposable
    {
        public const int MaxOwnedEntities = GameRules.MaxEntitiesPerPlayer;

        internal int _pendingSpawns;

        public ObservableCollection<OwnedEntityState> OwnedEntities { get; } = new();

        public int OwnedCount => OwnedEntities.Count;

        public bool HasOwnedEntities => OwnedEntities.Count > 0;

        public int CheckedCount => OwnedEntities.Count(e => e.IsChecked);

        /// <summary>
        /// True when all owned bots are checked, false when none are checked, null when partially checked.
        /// </summary>
        public bool? IsAllChecked => OwnedEntities.Count == 0
            ? false
            : CheckedCount switch
            {
                0 => false,
                var count when count == OwnedEntities.Count => true,
                _ => null
            };

        public string DefaultStrategyId { get; } = "hunter";

        public IReadOnlyList<StrategyDescriptor> Strategies { get; }

        [ObservableProperty]
        StrategyDescriptor? selectedBulkStrategy;

        [ObservableProperty]
        bool isSpectatorOnly;

        private readonly IArenaConnectionService _arenaConnectionService;
        private readonly BotRunnerService _botRunnerService;
        private readonly ArenaViewModel _arenaViewModel;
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
                OnPropertyChanged(nameof(HasOwnedEntities));
                NotifySpawnCommandsCanExecuteChanged();
                NotifyBulkSelectionChanged();
            };

            _arenaConnectionService.StateChanged += HandleConnectionStateChanged;
            _botRunnerService.StrategyFaulted += OnStrategyFaulted;
            _arenaViewModel.TickReceived += OnTickReceived;
        }

        private void OnTickReceived(GridSnapshot? grid, IReadOnlyList<Event> events, IReadOnlyDictionary<int, TrackedEntity> trackedEntities)
        {
            var localPlayerId = _arenaViewModel.LocalPlayerId;
            if (localPlayerId <= 0) return;

            var pendingBefore = _pendingSpawns;

            // update pending spawns based on events that indicate a spawn has completed or failed
            foreach (var ev in events)
            {
                switch (ev)
                {
                    case EntityJoined e when e.PlayerId == localPlayerId:
                    case ActionCancelled { CommandType: nameof(JoinCommand) } ac when ac.PlayerId == localPlayerId:
                        _pendingSpawns = Math.Max(0, _pendingSpawns - 1);
                        break;

                }
            }


            RemoveUntrackedOwnedEntities(trackedEntities, localPlayerId);
            // sync owned entities
            SyncOwnedEntities(trackedEntities, localPlayerId);
            if (grid is not null)
            {

                foreach (var o in OwnedEntities)
                    o.UpdateRespawnCounter(grid.Tick);
            }
            if (_pendingSpawns != pendingBefore)
                NotifySpawnCommandsCanExecuteChanged();

        }

        public void SyncOwnedEntities(IReadOnlyDictionary<int, TrackedEntity> trackedEntities, int localPlayerId)
        {
            foreach (var entity in trackedEntities.Values.Where(e => e.PlayerId == localPlayerId))
            {
                var owned = GetOrAddOwnedEntity(entity.Id);
                if (owned is not null)
                {
                    owned.IsAlive = entity.IsAlive;
                    owned.Health = entity.Health;
                    owned.Kills = entity.Kills;
                    owned.Deaths = entity.Deaths;
                    owned.Buff = entity.Buff;
                    owned.X = entity.X;
                    owned.Y = entity.Y;
                    owned.AttackPower = entity.AttackPower;
                    owned.DiedAtTick = entity.DiedAtTick;
                }
            }
        }
        private OwnedEntityState? FindOwnedEntity(int id) =>
            OwnedEntities.FirstOrDefault(o => o.EntityId == id);

        private OwnedEntityState? GetOrAddOwnedEntity(int id)
        {
            if (FindOwnedEntity(id) is { } existing) return existing;

            if (OwnedEntities.Count >= MaxOwnedEntities) return null;
            var strategyId = SelectedBulkStrategy?.Id ?? DefaultStrategyId;
            var added = new OwnedEntityState
            {
                EntityId = id,
                StrategyId = strategyId,
                ControlMode = EntityControlMode.Bot,
                IsAlive = true
            };
            OwnedEntities.Add(added);
            _botRunnerService.SetStrategy(id, strategyId);
            return added;
        }
        private void RemoveUntrackedOwnedEntities(
    IReadOnlyDictionary<int, TrackedEntity> trackedEntities,
    int localPlayerId)
        {
            var removed = OwnedEntities
                .Where(o => !trackedEntities.TryGetValue(o.EntityId, out var t) || t.PlayerId != localPlayerId)
                .ToList();

            foreach (var owned in removed)
            {
                OwnedEntities.Remove(owned);
                _botRunnerService.PauseEntity(owned.EntityId);
            }
        }

        private void OnStrategyFaulted(int entityId, Exception exception)
        {
            void ApplyFault()
            {
                var entity = FindOwnedEntity(entityId);
                if (entity is not null)
                {
                    entity.LastFaultMessage = exception.Message;
                    entity.ControlMode = EntityControlMode.Paused;
                    NotifyBulkSelectionChanged();
                }
            }

            UiDispatcher.Dispatch(ApplyFault);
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
        public async Task SpawnToMax()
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

        partial void OnSelectedBulkStrategyChanged(StrategyDescriptor? value) =>
            ApplyBulkStrategyCommand.NotifyCanExecuteChanged();

        private bool CanApplyBulkStrategy() => CheckedCount > 0 && SelectedBulkStrategy is not null;

        private bool CanPauseSelected() =>
            OwnedEntities.Any(e => e.IsChecked && e.ControlMode != EntityControlMode.Paused);

        private bool CanResumeSelected() =>
            OwnedEntities.Any(e => e.IsChecked && e.ControlMode == EntityControlMode.Paused);

        private void NotifyBulkSelectionChanged()
        {
            OnPropertyChanged(nameof(CheckedCount));
            OnPropertyChanged(nameof(IsAllChecked));
            ApplyBulkStrategyCommand.NotifyCanExecuteChanged();
            PauseSelectedCommand.NotifyCanExecuteChanged();
            ResumeSelectedCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand]
        private void RefreshBulkSelection() => NotifyBulkSelectionChanged();

        [RelayCommand]
        public void ToggleSelectAll()
        {
            if (OwnedEntities.Count == 0)
            {
                return;
            }

            // If none or only some are checked, check all; if all are checked, uncheck all.
            var target = CheckedCount < OwnedEntities.Count;
            foreach (var entity in OwnedEntities)
            {
                entity.IsChecked = target;
            }

            NotifyBulkSelectionChanged();
        }

        [RelayCommand(CanExecute = nameof(CanApplyBulkStrategy))]
        public void ApplyBulkStrategy()
        {
            if (SelectedBulkStrategy is null)
            {
                return;
            }

            foreach (var entity in OwnedEntities.Where(e => e.IsChecked))
            {
                SetEntityStrategy(entity, SelectedBulkStrategy.Id);
            }
        }

        [RelayCommand(CanExecute = nameof(CanPauseSelected))]
        public void PauseSelected()
        {
            foreach (var entity in OwnedEntities.Where(e => e.IsChecked && e.ControlMode != EntityControlMode.Paused))
            {
                PauseEntityState(entity);
            }

            NotifyBulkSelectionChanged();
        }

        [RelayCommand(CanExecute = nameof(CanResumeSelected))]
        public void ResumeSelected()
        {
            foreach (var entity in OwnedEntities.Where(e => e.IsChecked && e.ControlMode == EntityControlMode.Paused))
            {
                ResumeEntityState(entity);
            }

            NotifyBulkSelectionChanged();
        }

        public void SetEntityStrategy(OwnedEntityState? entity, string strategyId)
        {
            if (entity is null)
            {
                return;
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(strategyId);

            if (entity.ControlMode == EntityControlMode.Bot)
            {
                _botRunnerService.SetStrategy(entity.EntityId, strategyId);
            }

            entity.StrategyId = strategyId;
        }

        [RelayCommand]
        public void TogglePause(OwnedEntityState? entity)
        {
            if (entity is null)
            {
                return;
            }

            if (entity.ControlMode == EntityControlMode.Paused)
            {
                ResumeEntityState(entity);
            }
            else
            {
                PauseEntityState(entity);
            }

            NotifyBulkSelectionChanged();
        }

        private void PauseEntityState(OwnedEntityState entity)
        {
            _botRunnerService.PauseEntity(entity.EntityId);
            entity.ControlMode = EntityControlMode.Paused;
        }

        private void ResumeEntityState(OwnedEntityState entity)
        {
            var strategyId = string.IsNullOrWhiteSpace(entity.StrategyId)
                ? DefaultStrategyId
                : entity.StrategyId;
            _botRunnerService.SetStrategy(entity.EntityId, strategyId);
            entity.StrategyId = strategyId;
            entity.LastFaultMessage = null;
            entity.ControlMode = EntityControlMode.Bot;
        }

        private void HandleConnectionStateChanged(ConnectionState newState)
        {
            void ApplyStateChange()
            {
                if (newState is ConnectionState.Disconnected or ConnectionState.Disconnecting)
                {
                    _pendingSpawns = 0;
                }

                NotifySpawnCommandsCanExecuteChanged();
            }

            UiDispatcher.Dispatch(ApplyStateChange);
        }

        private void NotifySpawnCommandsCanExecuteChanged()
        {
            SpawnOneCommand.NotifyCanExecuteChanged();
            SpawnToMaxCommand.NotifyCanExecuteChanged();
        }

        public void ClearForLogout()
        {
            OwnedEntities.Clear();
            _pendingSpawns = 0;
            _botRunnerService.Reset(-1);
            NotifySpawnCommandsCanExecuteChanged();
        }

        public void Dispose()
        {
            _arenaConnectionService.StateChanged -= HandleConnectionStateChanged;
            _botRunnerService.StrategyFaulted -= OnStrategyFaulted;
            _arenaViewModel.TickReceived -= OnTickReceived;
        }
    }

}