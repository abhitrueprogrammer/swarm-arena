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
        private void DrainPendingTicks()
        {
            if (_coalescer.TryConsume(out var grid, out var events, out var droppedEvents))
            {
                if (grid is not null)
                {
                    LatestSnapshot = grid;
                    if (SelectedEntityId is int id)
                    {
                        SelectedEntity = grid.Entities.FirstOrDefault(e => e.Id == id);
                    }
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
