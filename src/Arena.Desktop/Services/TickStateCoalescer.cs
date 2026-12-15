    using Arena.Contracts;

    namespace Arena.Desktop.Services;

    /// <summary>
    /// Coalesces high-frequency server ticks into the latest grid snapshot and a bounded event queue
    /// so the WPF UI thread drains at most one pending render pass at a time.
    /// </summary>
    public sealed class TickStateCoalescer
    {
        public const int MaxPendingEvents = 500;

        private readonly Lock _gate = new();
        private GridSnapshot? _latestSnapshot;
        private List<Event> _pendingEvents = [];
        private int _droppedEvents;
        private bool _drainScheduled;

        /// <summary>
        /// Records the latest grid snapshot and appends tick events, dropping oldest events past the cap.
        /// Returns <see langword="true"/> if the caller should schedule a UI drain.
        /// </summary>
        public bool Publish(GridSnapshot grid, IReadOnlyList<Event> events)
        {
            ArgumentNullException.ThrowIfNull(grid);
            ArgumentNullException.ThrowIfNull(events);

            lock (_gate)
            {
                _latestSnapshot = grid;

                if (events.Count > 0)
                {
                    _pendingEvents.AddRange(events);
                    var overflow = _pendingEvents.Count - MaxPendingEvents;
                    if (overflow > 0)
                    {
                        _pendingEvents.RemoveRange(0, overflow);
                        _droppedEvents += overflow;
                    }
                }

                if (_drainScheduled)
                {
                    return false;
                }

                _drainScheduled = true;
                return true;
            }
        }

        /// <summary>
        /// Resets the scheduled-drain flag and takes any pending snapshot, events, and dropped-event count.
        /// Always clears the drain flag even when returning <see langword="false"/>.
        /// </summary>
        public bool TryConsume(out GridSnapshot? grid, out IReadOnlyList<Event> events, out int droppedEvents)
        {
            lock (_gate)
            {
                _drainScheduled = false;

                grid = _latestSnapshot;
                _latestSnapshot = null;

                if (_pendingEvents.Count == 0)
                {
                    events = Array.Empty<Event>();
                }
                else
                {
                    events = _pendingEvents;
                    _pendingEvents = [];
                }

                droppedEvents = _droppedEvents;
                _droppedEvents = 0;

                return grid is not null || events.Count > 0 || droppedEvents > 0;
            }
        }

        /// <summary>
        /// Clears the scheduled-drain flag if dispatching the UI callback fails or is aborted.
        /// </summary>
        public void ResetDrainFlag()
        {
            lock (_gate)
            {
                _drainScheduled = false;
            }
        }
    }