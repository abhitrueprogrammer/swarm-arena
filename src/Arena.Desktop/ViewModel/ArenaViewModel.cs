using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Threading;

namespace Arena.Desktop.ViewModel
{
    public partial class ArenaViewModel : ObservableObject, IDisposable
    {
        public event Action<GridSnapshot?, IReadOnlyList<Event>, IReadOnlyDictionary<int, TrackedEntity>>? TickReceived;
        partial void OnSelectedEntityIdChanged(int? value) => RefreshSelectedEntity();
        partial void OnLatestSnapshotChanged(GridSnapshot value) => RefreshSelectedEntity();
        public event Action? EffectsCleared;
        private readonly Dictionary<int, TrackedEntity> _trackedEntities = new();

        [ObservableProperty]
        GridSnapshot latestSnapshot = new GridSnapshot(GameRules.GridWidth, GameRules.GridHeight, []);

        [ObservableProperty]
        int localPlayerId;

        [ObservableProperty]
        int? selectedEntityId;

        [ObservableProperty]
        TrackedEntity? selectedEntity;

        [ObservableProperty]
        int? matchId;
        public const int MatchDurationTicks = GameRules.MatchDurationTicks;
        public const double TicksPerSecond = GameRules.TicksPerSecond;

        [ObservableProperty]
        string matchTimeRemainingText = string.Empty;


        [ObservableProperty]
        bool showHealthBars = true;

        private readonly TickStateCoalescer _coalescer = new();
        private readonly IArenaConnectionService _arenaService;

        public ArenaViewModel(IArenaConnectionService arenaService)
        {
            ArgumentNullException.ThrowIfNull(arenaService);
            _arenaService = arenaService;
            _arenaService.TickReceived += OnTickReceived;
        }

        public void Dispose()
        {
            _arenaService.TickReceived -= OnTickReceived;
        }

        private void OnTickReceived(GridSnapshot grid, IReadOnlyList<Event> events)
        {
            if (_coalescer.Publish(grid, events))
            {
                var dispatcher = System.Windows.Application.Current?.Dispatcher;

                if (dispatcher is null || dispatcher.HasShutdownStarted | dispatcher.HasShutdownFinished)
                {
                    _coalescer.ResetDrainFlag();
                    return;
                }

                try
                {
                    var operation = dispatcher.BeginInvoke(DispatcherPriority.Render, DrainPendingTicks);
                    operation.Aborted += (_, _) => _coalescer.ResetDrainFlag();

                }
                catch
                {
                    _coalescer.ResetDrainFlag();
                    throw;
                }
            }

        }


        /// <summary>
        /// Updates <see cref="SelectedEntity"/> from <c>_trackedEntities</c> (including dead entities
        /// awaiting respawn), or clears it if no entity is selected or it has been removed.
        /// </summary>
        private void RefreshSelectedEntity()
        {
            SelectedEntity = SelectedEntityId is int id && _trackedEntities.TryGetValue(id, out var found)
                ? found
                : null;

        }
        public void ClearTrackedEntities()
        {
            _coalescer.TryConsume(out _, out _, out _);
            EffectsCleared?.Invoke();
            _trackedEntities.Clear();
            SelectedEntity = null;
        }
        internal void DrainPendingTicks()
        {
            if (_coalescer.TryConsume(out var grid, out var events, out var droppedEvents))
            {
                ApplyTickStates(grid, events);
                if (grid is not null)
                {
                    LatestSnapshot = grid;
                }

                RefreshSelectedEntity();
                TickReceived?.Invoke(grid, events, _trackedEntities);
            }
        }
        private void ApplyTickStates(GridSnapshot? grid, IReadOnlyList<Event> events)
        {
            var endedWithoutRestart = false;
            if (grid is not null && grid.MatchId > 0) MatchId = grid.MatchId;
            foreach (var ev in events)
            {
                switch (ev)
                {
                    case EntityJoined e:
                        {

                            if (!_trackedEntities.ContainsKey(e.EntityId))
                            {
                                _trackedEntities[e.EntityId] = new TrackedEntity(
                                    Id: e.EntityId,
                                    PlayerId: e.PlayerId,
                                    X: e.X,
                                    Y: e.Y,
                                    IsAlive: true,
                                    Deaths: 0,
                                    Kills: 0,
                                    Health: GameRules.MaxHealth,
                                    AttackPower: GameRules.BaseAttackPower);
                            }
                            break;
                        }
                    case EntityRemoved e:
                        {

                            _trackedEntities.Remove(e.EntityId);
                            if (e.EntityId == SelectedEntityId)
                            {
                                SelectedEntityId = null;
                            }
                            break;
                        }
                    case EntityDeathEvent e:
                        {

                            if (_trackedEntities.TryGetValue(e.VictimId, out var victim))
                            {
                                _trackedEntities[e.VictimId] = victim with
                                {
                                    IsAlive = false,
                                    Health = 0,
                                    Deaths = victim.Deaths + 1,
                                    DiedAtTick = e.Tick
                                };
                            }
                            break;
                        }

                    case EntityRespawned e:
                        {

                            if (_trackedEntities.TryGetValue(e.EntityId, out var entity))
                            {
                                _trackedEntities[e.EntityId] = entity with
                                {
                                    X = e.X,
                                    Y = e.Y,
                                    IsAlive = true,
                                    Health = GameRules.MaxHealth,
                                    DiedAtTick = null
                                };
                            }
                            break;
                        }
                    case MatchEnded e:
                        MatchId = null;
                        foreach (var (id, entity) in _trackedEntities.ToList())
                        {
                            _trackedEntities[id] = entity with
                            {
                                IsAlive = true,
                                Health = GameRules.MaxHealth,
                                DiedAtTick = null,
                                Kills = 0,
                                Deaths = 0
                            };
                        }
                        endedWithoutRestart = true;
                        break;

                    case MatchStarted e:
                        endedWithoutRestart = false;
                        MatchId = e.MatchId;
                        break;
                }
            }

            if (grid is not null)
            {
                foreach (var e in grid.Entities)
                {
                    _trackedEntities[e.Id] = new TrackedEntity(
                        e.Id, e.PlayerId, e.X, e.Y,
                        IsAlive: true, e.Deaths, e.Kills, e.Health, e.AttackPower,
                        Buff: e.Buff,
                        DiedAtTick: null);
                }
                if (endedWithoutRestart)
                {
                    MatchTimeRemainingText = string.Empty;
                }
                else
                {
                    MatchTimeRemainingText = FormatMatchTimeRemaining(grid.Tick);
                }

            }

        }
        public static string FormatMatchTimeRemaining(int tick)
        {
            var clampedTick = Math.Clamp(tick, 0, MatchDurationTicks);
            var remainingSeconds = (MatchDurationTicks - clampedTick) / TicksPerSecond;
            var remaining = TimeSpan.FromSeconds(remainingSeconds);
            return $"{(int)remaining.TotalMinutes:D2}:{remaining.Seconds:D2}";
        }
    }
}
