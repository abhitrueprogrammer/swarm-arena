using System.Collections.ObjectModel;
using System.Windows;
using Arena.Contracts;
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
                NotifySpawnCommandsCanExecuteChanged();
            };

            _arenaConnectionService.StateChanged += HandleConnectionStateChanged;
            _botRunnerService.StrategyFaulted += OnStrategyFaulted;
            _arenaViewModel.TickReceived += OnTickReceived;
        }

        private void OnTickReceived(GridSnapshot? grid, IReadOnlyList<Event> events)
        {
            var localPlayerId = _arenaViewModel.LocalPlayerId;
            if (localPlayerId <= 0) return;

            var pendingBefore = _pendingSpawns;

            // 1. things that happened
            foreach (var ev in events)
            {
                switch (ev)
                {
                    case EntityJoined e when e.PlayerId == localPlayerId:
                        _pendingSpawns = Math.Max(0, _pendingSpawns - 1);
                        if (GetOrAddOwnedEntity(e.EntityId) is { } joined)
                        {
                            (joined.X, joined.Y) = ((int)e.X, (int)e.Y);
                        }
                        break;

                    case ActionCancelled e when e.CommandType == "Join":
                        _pendingSpawns = Math.Max(0, _pendingSpawns - 1);
                        break;

                    case EntityDeathEvent e when e.VictimPlayerId == localPlayerId:
                        if (FindOwnedEntity(e.VictimID) is { } dead)
                        {
                            dead.IsAlive = false;
                            dead.Health = 0;
                            dead.DiedAtTick = e.Tick;
                        }
                        break;

                    case EntityRespawned e:
                        if (FindOwnedEntity(e.EntityId) is { } back)
                        {
                            back.IsAlive = true;
                            back.DiedAtTick = null;
                            back.RespawnSecondsRemaining = 0;
                            (back.X, back.Y) = ((int)e.X, (int)e.Y);
                        }
                        break;

                    case EntityRemoved e:
                        if (FindOwnedEntity(e.EntityId) is { } gone)
                        {
                            OwnedEntities.Remove(gone);
                            _botRunnerService.PauseEntity(e.EntityId);
                        }
                        break;

                    case MatchEnded:
                        foreach (var o in OwnedEntities)
                        {
                            o.IsAlive = true;
                            o.DiedAtTick = null;
                            o.RespawnSecondsRemaining = 0;
                        }
                        break;
                }
            }

            // 2. how things are now
            if (grid is not null)
            {
                foreach (var e in grid.Entities.Where(x => x.PlayerId == localPlayerId && x.Health > 0))
                {
                    if (GetOrAddOwnedEntity(e.Id) is not { } o) continue;
                    (o.X, o.Y) = ((int)e.X, (int)e.Y);
                    o.Health = e.Health;
                    o.AttackPower = e.AttackPower;
                    o.Kills = e.Kills;
                    o.Deaths = e.Deaths;
                    o.IsAlive = true;
                    o.DiedAtTick = null;
                    o.RespawnSecondsRemaining = 0;
                }

                foreach (var o in OwnedEntities.Where(x => !x.IsAlive))
                    o.UpdateRespawnCounter(grid.Tick);
            }


            if (_pendingSpawns != pendingBefore)
                NotifySpawnCommandsCanExecuteChanged();

        }
        private OwnedEntityState? FindOwnedEntity(int id) =>
            OwnedEntities.FirstOrDefault(o => o.EntityId == id);

        private int GetLowestFreeSlot()
        {
            for (var slot = 1; slot <= MaxOwnedEntities; slot++)
            {
                if (OwnedEntities.All(o => o.SlotNumber != slot))
                {
                    return slot;
                }
            }

            return -1;
        }

        private OwnedEntityState? GetOrAddOwnedEntity(int id)
        {
            if (FindOwnedEntity(id) is { } existing) return existing;

            var slot = GetLowestFreeSlot();
            if (slot < 0) return null;

            var added = new OwnedEntityState
            {
                EntityId = id,
                SlotNumber = slot,
                StrategyId = DefaultStrategyId,
                ControlMode = EntityControlMode.Bot,
                IsAlive = true
            };
            OwnedEntities.Add(added);
            _botRunnerService.SetStrategy(id, DefaultStrategyId);
            return added;
        }
        private void OnStrategyFaulted(int entityId, Exception exception)
        {
            void ApplyFault()
            {
                var entity = OwnedEntities.FirstOrDefault(e => e.EntityId == entityId);
                if (entity is not null)
                {
                    entity.LastFaultMessage = exception.Message;
                    entity.ControlMode = EntityControlMode.Paused;
                }
            }

            // background thread does smth so we ask the dispatcher to tell ui to do what it says when it gets to it
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                ApplyFault();
                return;
            }

            if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                dispatcher.BeginInvoke(ApplyFault);
            }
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

        [RelayCommand]
        public void ApplyBulkStrategy()
        {
            if (SelectedBulkStrategy is null)
            {
                return;
            }
            foreach (var entity in OwnedEntities)
            {
                SetEntityStrategy(entity, SelectedBulkStrategy.Id);
            }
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
                var strategyId = string.IsNullOrWhiteSpace(entity.StrategyId)
                    ? DefaultStrategyId
                    : entity.StrategyId;
                _botRunnerService.SetStrategy(entity.EntityId, strategyId);
                entity.StrategyId = strategyId;
                entity.LastFaultMessage = null;
                entity.ControlMode = EntityControlMode.Bot;
            }
            else
            {
                _botRunnerService.PauseEntity(entity.EntityId);
                entity.ControlMode = EntityControlMode.Paused;
            }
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

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                ApplyStateChange();
                return;
            }

            if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                dispatcher.BeginInvoke(ApplyStateChange);
            }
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
    }

}