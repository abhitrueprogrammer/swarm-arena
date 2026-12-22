
using System.Runtime.Intrinsics.Arm;
using Arena.Bot.Core;
using Arena.Contracts;
using Arena.Desktop.Models;
using Arena.Desktop.Services;

namespace Arena.Desktop.Services;

public sealed class BotRunnerService : IAsyncDisposable
{
    private readonly Task _loopTask;
    private volatile EntityOrchestrator? _entityOrchestrator; //volatile to stop it from working when logout
    private volatile bool _isSuppressed;
    private readonly CancellationTokenSource _cts = new();
    // Single background loop + SemaphoreSlim(0, 1) instead of an async void TickReceived handler:
    // async command sends can take >50 ms and overlap across ticks, whereas one loop processes
    // coalesced frames sequentially without overlap or async void exception/shutdown hazards.
    private SemaphoreSlim _tickAvailableSemaphore = new SemaphoreSlim(0, 1);
    private readonly IArenaConnectionService _arenaService;
    private readonly StrategyRegistry _strategyRegistry;
    private readonly TickStateCoalescer _coalescer = new TickStateCoalescer();

    /// <summary>
    /// Raised on the background loop thread when an entity's strategy throws and is auto-paused.
    /// Subscribers must marshal onto the UI thread before updating observable state.
    /// </summary>
    public event Action<int, Exception>? StrategyFaulted;

    /// <summary>
    /// When <see langword="true"/>, suppresses decision evaluation and outgoing commands without
    /// modifying per-entity strategies.
    /// </summary>
    public bool IsSuppressed
    {
        get => _isSuppressed;
        set => _isSuppressed = value;
    }

    public BotRunnerService(IArenaConnectionService arenaService, StrategyRegistry strategyRegistry)
    {
        ArgumentNullException.ThrowIfNull(arenaService);
        ArgumentNullException.ThrowIfNull(strategyRegistry);
        _arenaService = arenaService;
        _strategyRegistry = strategyRegistry;
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
        _arenaService.TickReceived += OnTickReceived;
    }

    private void OnTickReceived(GridSnapshot grid, IReadOnlyList<Event> events)
    {
        if (_coalescer.Publish(grid, events))
        {
            _tickAvailableSemaphore.Release();
        }
    }
    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _tickAvailableSemaphore.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            if(_coalescer.TryConsume(out var grid, out var eventsk, out var droppedEvents))
            {
                await ProcessFrameAsync(grid, eventsk, cancellationToken);
            }
        }
    }

    private async Task ProcessFrameAsync(GridSnapshot? grid, IReadOnlyList<Event> events, CancellationToken cancellationToken)
    {
        var entityOrchestrator = _entityOrchestrator;
        if (entityOrchestrator is null || grid is null || _isSuppressed) return;

        var decisions = entityOrchestrator.NextDecisions(grid, events);

        foreach (var decision in decisions)
        {
            if (_isSuppressed)
            {
                break;
            }

            try
            {
                switch (decision)
                {
                    case MoveDecision moveDecision:
                        await _arenaService.MoveAsync(moveDecision.EntityId, moveDecision.Direction, cancellationToken);
                        break;
                    case AttackDecision attackDecision:
                        await _arenaService.AttackAsync(attackDecision.EntityId, attackDecision.Direction, cancellationToken);
                        break;
                    case SkipDecision skipDecision:
                        await _arenaService.SkipAsync(skipDecision.EntityId, cancellationToken);
                        break;
                    default:
                        throw new NotSupportedException($"Unknown decision type: {decision.GetType().FullName}");
                }
            }
            catch (InvalidOperationException)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }


    /// <summary>
    /// Creates a fresh strategy instance via <see cref="StrategyRegistry"/> and assigns it to the entity.
    /// </summary>
    public void SetStrategy(int entityId, string strategyId)
    {
        ArgumentNullException.ThrowIfNull(strategyId);
        if (entityId <= 0) throw new ArgumentOutOfRangeException(nameof(entityId));
        var entityStrategy = _strategyRegistry.CreateInstance(strategyId);
        var entityOrchestrator = _entityOrchestrator;
        if (entityOrchestrator == null)
        {
            throw new InvalidOperationException("Cannot set strategy when not logged in");
        }
        entityOrchestrator.AssignStrategy(entityId, entityStrategy);
    }

    /// <summary>
    /// Removes the entity's strategy so it stops producing decisions without emitting errors.
    /// </summary>
    public void PauseEntity(int entityId)
    {
        _entityOrchestrator?.RemoveStrategy(entityId);
    }

    /// <summary>
    /// Replaces <see cref="_entityOrchestrator"/> (or sets it to <see langword="null"/> when <paramref name="playerId"/> &lt;= 0)
    /// and flushes buffered ticks via <c>_coalescer.TryConsume(out _, out _, out _)</c>.
    /// </summary>
    public void Reset(int playerId)
    {
        if (playerId > 0)
        {
            _entityOrchestrator = new EntityOrchestrator(playerId, OnStrategyError);
        }
        else
        {
            _entityOrchestrator = null;
        }
        _coalescer.TryConsume(out _, out _, out _);
    }

    /// <summary>
    /// Callback passed to <see cref="EntityOrchestrator"/>: auto-pauses only the faulting entity
    /// and raises <see cref="StrategyFaulted"/>.
    /// </summary>
    private void OnStrategyError(int entityId, Exception exception)
    {
        _entityOrchestrator?.RemoveStrategy(entityId);
        StrategyFaulted?.Invoke(entityId, exception);
    }

    public async ValueTask DisposeAsync()
    {
        _arenaService.TickReceived -= OnTickReceived;
        await _cts.CancelAsync();

        try
        {
            await _loopTask;
        }
        catch (OperationCanceledException)
        {
        }

        _cts.Dispose();
        _tickAvailableSemaphore.Dispose();
    }
}