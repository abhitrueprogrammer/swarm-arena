using Arena.Contracts;

namespace Arena.Core;

public partial class ArenaObject
{
    private readonly Grid _grid;
    private readonly Random _random;

    private int _nextEntityId;
    private int _matchId = 0;

    private readonly Dictionary<int, Entity> _entities = new();
    // entities remember their positions, and the grid is a 2D array of entities. The arena is responsible for processing commands and updating the grid and entities accordingly.
    private int _tick = 0;

    private int _seed = 0;
    private int _matchDurationTicks = 1;
    private readonly List<Event> _tickEvents = new();

    private void Emit(Event gameEvent) => _tickEvents.Add(gameEvent);

    public ArenaObject(int? seed = null, int matchDurationTicks = GameRules.MatchDurationTicks)
    {
        _matchDurationTicks = matchDurationTicks;
        _seed = seed ?? new Random().Next();
        _random = new Random(_seed);
        _grid = new Grid(GameRules.GridWidth, GameRules.GridHeight);
        Emit(new MatchStarted(_seed, _matchId));
    }

    public int? GetWinner()
    {
        return _entities.Values
            .GroupBy(e => e.PlayerId)
            .Select(g => new
            {
                PlayerId = g.Key,
                Kills = g.Sum(e => e.Kills),
                Deaths = g.Sum(e => e.Deaths)
            })
            .OrderByDescending(p => p.Kills)
            .ThenBy(p => p.Deaths)
            .ThenBy(p => p.PlayerId)
            .Select(p => (int?)p.PlayerId)
            .FirstOrDefault();
    }

    public (GridSnapshot Grid, IReadOnlyList<Event> Events) Step(TickCommands commands)
    {
        _tick++;
        _tickEvents.Clear();

        // if match is not started, start the match. By starting, means entities are placed randomly on the a spot
        if (_tick == 1)
        {
            StartMatch();
            Emit(new MatchStarted(_seed, ++_matchId));
        }

        // check if match ended. If yes, emit Winner event and cleanup
        if (_tick == _matchDurationTicks)
        {
            var winner = GetWinner();
            Emit(new MatchEnded(_tick, winner ?? 0, _matchId));
            ResetBoard();
        }
        else
        {
            // Drain
            // Happens on the server
            // Join and disconnect check first
            foreach (var command in commands.Lifecycle)
            {
                ProcessLifeCycleCommand(command);
            }

            var validMovementCommands = new List<MoveCommand>();

            // can put a recursive/tree check later to make sure that swaps, rotations and chain movements are allowed
            foreach (var command in commands.Actions.Values.OfType<MoveCommand>().ToList())
            {
                if (IsValidMovementCommand(command))
                {
                    validMovementCommands.Add(command);
                }
            }
            HashSet<MoveCommand> contested = FindContestedTiles(validMovementCommands);

            // Movement
            foreach (var command in validMovementCommands)
            {
                if (contested.Contains(command))
                {
                    Emit(new ActionCancelled(_tick, command.EntityId, command.PlayerId, nameof(MoveCommand), "Movement contested by another entity."));
                    continue;
                }
                ProcessActionCommand(command);
            }
            // Collect power-ups
            var pendingShockwaves = CollectPowerUps();

            // Combat
            foreach (var command in commands.Actions.Values.OfType<AttackCommand>())
            {
                ProcessActionCommand(command);
            }
            ResolvePendingShockwaves(pendingShockwaves);
            // Death
            Mark0HealthEntitiesAsDead();

            // Respawns
            foreach (var entity in _entities.Values.Where(e => !e.IsAlive).ToList())
            {
                if (entity.CanRespawn(_tick, GameRules.RespawnTicks))
                {
                    RespawnEntity(entity);
                }

            }

            // power up expire and respawn
            foreach (var entity in _entities.Values)
            {
                if (entity.IsAlive && entity.TickBuff() is { } expiredType)
                {
                    Emit(new BuffExpired(_tick, entity.Id, entity.PlayerId, expiredType));
                }
            }
            UpdatePowerUps();
        }

        // Publish

        return (_grid.CreateSnapshot() with { Tick = _tick, MatchId = _matchId, PowerUps = _powerUps.ToArray() }, _tickEvents.ToArray());
    }

    public void StartMatch()
    {
        foreach (var entity in _entities.Values.OrderBy(e => e.Id))
        {
            if (!TryGetRandomFreeCellExcludingPowerUps(out var spawnX, out var spawnY))
            {
                Emit(new ActionCancelled(_tick, entity.Id, entity.PlayerId, nameof(JoinCommand), "No free cells available for joining."));
                continue;
            }

            _grid.TryPlace(spawnX, spawnY, entity);
        }
    }

    public void ResetBoard()
    {
        _tick = 0;
        ResetPowerUps();
        _grid.Reset();
        foreach (var entity in _entities.Values)
        {
            entity.ResetEntityStats();
        }
    }

    private int getNextEntityId()
    {
        return _nextEntityId++;
    }
}
