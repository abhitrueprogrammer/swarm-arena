using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Arena.Desktop.ViewModel;

public partial class EventFeedViewModel : ObservableObject, IDisposable
{
    public const int MaxFeedItems = 300;

    /// <summary>
    /// Ring-buffered backing collection capped at <see cref="MaxFeedItems"/>.
    /// </summary>
    private ObservableCollection<EventFeedItem> Items { get; } = new();

    /// <summary>
    /// Filtered view bound by <c>EventFeedView.xaml</c>.
    /// </summary>
    public ICollectionView FilteredItems { get; }

    [ObservableProperty]
    private EventFeedFilter activeFilter = EventFeedFilter.All;

    [ObservableProperty]
    private bool autoScroll = true;

    private readonly ArenaViewModel _arena;
    private readonly IArenaConnectionService _arenaService;
    private readonly BotRunnerService _botRunnerService;

    /// <summary>
    /// Latest tick seen, used to stamp non-tick messages (<c>ReceiveMessage</c> and strategy faults).
    /// </summary>
    private int _lastKnownTick;

    /// <summary>
    /// Remembers owned entity IDs so <see cref="EntityRemoved"/> can still be marked <c>IsMine</c>
    /// (since <c>ArenaViewModel.ApplyTickStates</c> removes the entity from <c>_trackedEntities</c>
    /// before raising <see cref="ArenaViewModel.TickReceived"/>).
    /// </summary>
    private readonly HashSet<int> _ownedEntityIds = new();

    public EventFeedViewModel(
        ArenaViewModel arena,
        IArenaConnectionService arenaService,
        BotRunnerService botRunnerService)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(arenaService);
        ArgumentNullException.ThrowIfNull(botRunnerService);

        _arena = arena;
        _arenaService = arenaService;
        _botRunnerService = botRunnerService;

        FilteredItems = CollectionViewSource.GetDefaultView(Items);
        FilteredItems.Filter = MatchesFilter;

        _arena.TickReceived += OnTickReceived;
        _arenaService.MessageReceived += OnMessageReceived;
        _botRunnerService.StrategyFaulted += OnStrategyFaulted;
    }

    /// <summary>
    /// Handles drained ticks on the UI thread: updates <see cref="_lastKnownTick"/> and <see cref="_ownedEntityIds"/>,
    /// formats each event with <see cref="FormatEvent"/>, and appends via <see cref="AddItem"/>.
    /// </summary>
    private void OnTickReceived(
        GridSnapshot? grid,
        IReadOnlyList<Event> events,
        IReadOnlyDictionary<int, TrackedEntity> trackedEntities)
    {

        foreach (var entity in trackedEntities.Values)
        {
            if (entity.PlayerId == _arena.LocalPlayerId)
            {
                _ownedEntityIds.Add(entity.Id);
            }
        }
        foreach (var ev in events)
        {
            if (ev is EntityJoined ej && ej.PlayerId == _arena.LocalPlayerId)
            {
                _ownedEntityIds.Add(ej.EntityId);
            }
        }
        _lastKnownTick = grid?.Tick ?? _lastKnownTick;
        foreach (var ev in events)
        {
            var item = FormatEvent(ev, _arena.LocalPlayerId);
            if (item is not null)
            {
                AddItem(item);
            }
        }
        foreach (var ev in events)
        {
            if (ev is EntityRemoved er)
            {
                _ownedEntityIds.Remove(er.EntityId);
            }
        }
    }

    /// <summary>
    /// Handles <c>ReceiveMessage(string)</c> from <see cref="IArenaConnectionService"/>.
    /// Marshal to UI thread with <see cref="UiDispatcher.Dispatch"/> before calling <see cref="AddItem"/>.
    /// </summary>
    private void OnMessageReceived(string message)
    {
        UiDispatcher.Dispatch(() => AddItem(new EventFeedItem(
            Tick: _lastKnownTick,
            Text: message,
            Category: EventFeedCategory.Info,
            IsMine: true)));
    }
    /// <summary>
    /// Handles strategy faults from <see cref="BotRunnerService.StrategyFaulted"/> (raised on background thread).
    /// Marshal to UI thread with <see cref="UiDispatcher.Dispatch"/> and add a <see cref="EventFeedCategory.Warning"/> item with <c>IsMine = true</c>.
    /// </summary>
    private void OnStrategyFaulted(int entityId, Exception exception)
    {
        UiDispatcher.Dispatch(() => AddItem(new EventFeedItem(
            Tick: _lastKnownTick,
            Text: $"Strategy fault for entity {entityId}: {exception.Message}",
            Category: EventFeedCategory.Warning,
            IsMine: true)));
    }

    /// <summary>
    /// Converts an <see cref="Arena.Contracts"/> <see cref="Event"/> into an <see cref="EventFeedItem"/>.
    /// Returns <see langword="null"/> for event types that should be ignored.
    /// </summary>
    /// <remarks>
    /// Handle:
    /// <list type="bullet">
    ///   <item><see cref="MatchStarted"/>: <c>MatchId</c>, <c>Seed</c> (note constructor arg order is <c>(seed, matchId)</c>).</item>
    ///   <item><see cref="MatchEnded"/>: <c>Tick</c>, <c>WinnerId</c>, <c>MatchId</c>.</item>
    ///   <item><see cref="EntityJoined"/>: <c>Tick</c>, <c>EntityId</c>, <c>PlayerId</c>, <c>X</c>, <c>Y</c>.</item>
    ///   <item><see cref="EntityRemoved"/>: <c>Tick</c>, <c>EntityId</c>.</item>
    ///   <item><see cref="EntityHitEvent"/>: <c>Tick</c>, <c>AttackerId</c>, <c>VictimId</c>, <c>Damage</c>, <c>AttackerPlayerId</c>, <c>VictimPlayerId</c>.</item>
    ///   <item><see cref="EntityDeathEvent"/>: <c>Tick</c>, <c>VictimId</c>, <c>KillerIds</c>, <c>VictimPlayerId</c>, <c>KillerPlayerIds</c>.</item>
    ///   <item><see cref="EntityRespawned"/>: <c>Tick</c>, <c>EntityId</c>, <c>X</c>, <c>Y</c>.</item>
    ///   <item><see cref="ActionCancelled"/>: <c>Tick</c>, <c>EntityId</c>, <c>CommandType</c>, <c>Reason</c>.</item>
    /// </list>
    /// </remarks>
    private EventFeedItem? FormatEvent(
        Event ev,
        int localPlayerId)
    {
        if (ev is EntityHitEvent)
        {
            return null;
        }

        return new EventFeedItem(
            Tick: ev.Tick,
            Text: ev switch
            {
                MatchStarted ms => $"Match started: seed={ms.Seed}, matchId={ms.MatchId}",
                MatchEnded me => $"Match ended: winner={me.WinnerId}, matchId={me.MatchId}",
                EntityJoined ej => $"Entity joined: entityId={ej.EntityId}, playerId={ej.PlayerId}, x={ej.X}, y={ej.Y}",
                EntityRemoved er => $"Entity removed: entityId={er.EntityId}",
                EntityDeathEvent ed => $"Entity death: victimId={ed.VictimId}, killerIds=[{string.Join(',', ed.KillerIds)}]",
                EntityRespawned er => $"Entity respawned: entityId={er.EntityId}, x={er.X}, y={er.Y}",
                ActionCancelled ac => $"Action cancelled: entityId={ac.EntityId}, commandType={ac.CommandType}, reason={ac.Reason}",
                _ => "-"
            }
            ,
            Category: ev switch
            {
                MatchStarted => EventFeedCategory.Match,
                MatchEnded => EventFeedCategory.Match,
                EntityJoined => EventFeedCategory.Info,
                EntityRemoved => EventFeedCategory.Info,
                EntityDeathEvent => EventFeedCategory.Kill,
                EntityRespawned => EventFeedCategory.Info,
                ActionCancelled => EventFeedCategory.Cancelled,
                _ => EventFeedCategory.Info
            }
            ,
            IsMine: ev switch
            {
                EntityJoined ej => ej.PlayerId == localPlayerId,
                EntityRemoved er => _ownedEntityIds.Contains(er.EntityId),
                EntityDeathEvent ed => ed.VictimPlayerId == localPlayerId || ed.KillerPlayerIds.Contains(localPlayerId),
                EntityRespawned er => _ownedEntityIds.Contains(er.EntityId),
                ActionCancelled ac => _ownedEntityIds.Contains(ac.EntityId),
                _ => false
            });
    }

    /// <summary>
    /// Appends <paramref name="item"/> to <see cref="Items"/> and removes oldest entries while <c>Items.Count &gt; MaxFeedItems</c>.
    /// </summary>
    private void AddItem(EventFeedItem item)
    {
        if (Items.Count >= MaxFeedItems)
        {
            Items.RemoveAt(0);
        }
        Items.Add(item);
    }

    /// <summary>
    /// Predicate for <see cref="FilteredItems"/> based on <see cref="ActiveFilter"/>:
    /// <see cref="EventFeedFilter.All"/>, <see cref="EventFeedFilter.Mine"/>,
    /// <see cref="EventFeedFilter.KillsAndMatches"/>, <see cref="EventFeedFilter.Warnings"/>.
    /// </summary>
    private bool MatchesFilter(object obj)
    {
        if (obj is not EventFeedItem item)
        {
            return false;
        }

        return ActiveFilter switch
        {
            EventFeedFilter.All => item.Category != EventFeedCategory.Cancelled,
            EventFeedFilter.Mine => item.IsMine && item.Category != EventFeedCategory.Cancelled,
            EventFeedFilter.KillsAndMatches => item.Category is EventFeedCategory.Kill or EventFeedCategory.Match,
            EventFeedFilter.Warnings => item.Category is EventFeedCategory.Warning or EventFeedCategory.Cancelled,
            _ => false
        };
    }

    /// <summary>
    /// Parses the <c>CommandParameter</c> string from <c>EventFeedView.xaml</c> into <see cref="EventFeedFilter"/>,
    /// updates <see cref="ActiveFilter"/>, and refreshes <see cref="FilteredItems"/>.
    /// </summary>
    [RelayCommand]
    private void SetFilter(string? filter)
    {
        if (Enum.TryParse<EventFeedFilter>(filter, ignoreCase: true, out var parsed))
        {
            ActiveFilter = parsed;
            FilteredItems.Refresh();
        }
    }

    /// <summary>
    /// Clears all items from the feed.
    /// </summary>
    [RelayCommand]
    private void Clear()
    {
        Items.Clear();
    }

    /// <summary>
    /// Resets feed state on logout (clears <see cref="Items"/>, <see cref="_ownedEntityIds"/>, and <see cref="_lastKnownTick"/>).
    /// </summary>
    public void ClearForLogout()
    {
        Items.Clear();
        _ownedEntityIds.Clear();
        _lastKnownTick = 0;
    }

    /// <summary>
    /// Unsubscribes from <see cref="ArenaViewModel.TickReceived"/>, <see cref="IArenaConnectionService.MessageReceived"/>,
    /// and <see cref="BotRunnerService.StrategyFaulted"/>.
    /// </summary>
    public void Dispose()
    {
        _arena.TickReceived -= OnTickReceived;
        _arenaService.MessageReceived -= OnMessageReceived;
        _botRunnerService.StrategyFaulted -= OnStrategyFaulted;
    }
}
