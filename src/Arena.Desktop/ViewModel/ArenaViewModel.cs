using Arena.Contracts;
using Arena.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Threading;

namespace Arena.Desktop.ViewModel
{
    public partial class ArenaViewModel : ObservableObject
    {
        partial void OnSelectedEntityIdChanged(int? value) => RefreshSelectedEntity();
        partial void OnLatestSnapshotChanged(GridSnapshot value) => RefreshSelectedEntity();
        [ObservableProperty]
        GridSnapshot latestSnapshot = new GridSnapshot(32, 32, []);

        [ObservableProperty]
        int localPlayerId;

        [ObservableProperty]
        int? selectedEntityId;

        [ObservableProperty]
        EntitySnapshot? selectedEntity;

        [ObservableProperty]
        int? matchId;

        [ObservableProperty]
        bool showCoordinates = true;

        [ObservableProperty]
        bool showHealthBars = true;

        [ObservableProperty]
        bool showEffects = true;

        private readonly IArenaConnectionService _arenaService;
        private readonly TickStateCoalescer _coalescer;

        public ArenaViewModel(IArenaConnectionService arenaService, TickStateCoalescer coalescer)
        {
            ArgumentNullException.ThrowIfNull(arenaService);
            ArgumentNullException.ThrowIfNull(coalescer);

            _arenaService = arenaService;
            _coalescer = coalescer;

            arenaService.TickReceived += OnTickReceived;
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
        /// If the selected entity is missing from the latest snapshot but was previously alive,
        /// keep it in the selection and mark it as dead so the UI can display its dead state.
        /// If the entity is missing and was already dead, clear the selection.
        /// This method is called whenever the selected entity ID or the latest snapshot changes.
        /// </summary>
        private void RefreshSelectedEntity()
        {
            if (SelectedEntityId is not int id)
            {
                SelectedEntity = null;
                return;
            }

            var found = LatestSnapshot.Entities.FirstOrDefault(e => e.Id == id);
            if (found is not null)
            {
                SelectedEntity = found;
            }
            else if (SelectedEntity?.Id == id && SelectedEntity.IsAlive)
            {
                SelectedEntity = SelectedEntity with { IsAlive = false, Health = 0 };
            }
        }
        private void DrainPendingTicks()
        {
            if (_coalescer.TryConsume(out var grid, out var events, out var droppedEvents))
            {
                if (grid is not null)
                {
                    LatestSnapshot = grid;
                }

                if (events.Count > 0)
                {
                    foreach (var e in events)
                    {
                        HandleEvent(e);
                    }
                }
            }
        }

        private void HandleEvent(Event e)
        {
            if (e is MatchStarted mse)
            {
                MatchId = mse.MatchId;
            }
            else if (e is MatchEnded)
            {
                MatchId = null;
            }
        }
    }
}
