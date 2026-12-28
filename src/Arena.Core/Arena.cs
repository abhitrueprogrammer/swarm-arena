using Arena.Contracts;

namespace Arena.Core;

public class ArenaObject
{

    private readonly Grid _grid;
    private readonly Random _random;

    private int _nextEntityId;
    private int _matchId = 0;

    private readonly Dictionary<int, Entity> _entities = new();
    // entities remember their positions, and the grid is a 2D array of entities. The arena is responsible for processing commands and updating the grid and entities accordingly.
    private int tick = 0;

    private int _seed = 0;
    private const int MaxEntitiesPerPlayer = 10;
    private int _matchDurationTicks = 1;

    const int RespawnTicks = 60; // number of ticks before an entity can respawn
    private readonly List<Event> _tickEvents = new();

    private void Emit(Event e) => _tickEvents.Add(e);
    public ArenaObject(int? seed = null, int matchDurationTicks = 6000)
    {
        _matchDurationTicks = matchDurationTicks;
        _seed = seed ?? new Random().Next();
        _random = new Random(_seed);
        _grid = new Grid(32, 32);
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
        tick++;
        _tickEvents.Clear();


        // if match is not started, start the match. By starting, means entities are placed randomly on the a spot

        if (tick == 1)
        {
            StartMatch();
            Emit(new MatchStarted(_seed, ++_matchId));
        }

        // check if match ended. If yes, emit Winner event and cleanup
        if (tick == _matchDurationTicks)
        {
            var winner = GetWinner();
            Emit(new MatchEnded(tick, winner ?? 0, _matchId));
            ResetBoard(); //btw this is why functions matter, I don't care here how the board is reset, it is reset that info is enough for me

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
                    Emit(new ActionCancelled(tick, command.EntityId, nameof(MoveCommand), "Movement contested by another entity."));
                    continue;
                }
                ProcessActionCommand(command);
            }
            // Combat
            foreach (var command in commands.Actions.Values.OfType<AttackCommand>())
            {
                ProcessActionCommand(command);
            }
            // Death

            Mark0HealthEntitiesAsDead();

            // Respawns and power-ups
            foreach (var entity in _entities.Values.Where(e => !e.IsAlive).ToList())
            {
                if (entity.CanRespawn(tick, RespawnTicks)) // respawn after 60 ticks
                {
                    RespawnEntity(entity);
                }
            }
        }

        // After 100 ticks, put power-ups on the grid
        // Publish
        return (_grid.CreateSnapshot() with { Tick = tick, MatchId = _matchId }, _tickEvents.ToArray());
    }

    public void StartMatch()
    {
        foreach (var entity in _entities.Values.OrderBy(e => e.Id))
        {
            if (!_grid.TryGetRandomFreeCell(_random, out var x, out var y))
            {
                Emit(new ActionCancelled(tick, entity.Id, "Join", "No free cells available for joining."));
                continue;
            }

            _grid.TryPlace(x, y, entity);
        }
    }

    public void ResetBoard()
    {
        tick = 0;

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

    private HashSet<MoveCommand> FindContestedTiles(List<MoveCommand> validMovementCommands)
    {
        return validMovementCommands.GroupBy(m =>
        {
            var e = _entities[m.EntityId];
            return DirectionExtensions.GetDestinationCoords(e.Position.X, e.Position.Y, m.Direction);
        })
                .Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
    }

    private bool IsValidMovementCommand(MoveCommand command)
    {
        if (!_entities.TryGetValue(command.EntityId, out var entity))
        {
            Emit(new ActionCancelled(tick, command.EntityId, nameof(MoveCommand), "Entity does not exist."));
            return false;
        }
        if (entity.PlayerId != command.PlayerId)
        {
            Emit(new ActionCancelled(tick, command.EntityId, nameof(MoveCommand), "Player doesn't own entity"));
            return false;
        }


        if (!entity.IsAlive)
        {
            Emit(new ActionCancelled(tick, command.EntityId, nameof(MoveCommand), "Entity is dead."));
            return false;
        }

        var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(
            entity.Position.X, entity.Position.Y, command.Direction);
        if (targetX < 0 || targetX >= _grid.Width || targetY < 0 || targetY >= _grid.Height)
        {
            Emit(new ActionCancelled(tick, entity.Id, nameof(MoveCommand), $"Target position ({targetX}, {targetY}) is out of bounds."));
            return false;
        }

        if (_grid.IsFree(targetX, targetY) == false)
        {
            Emit(new ActionCancelled(tick, entity.Id, nameof(MoveCommand), $"Target position ({targetX}, {targetY}) is already occupied."));
            return false;
        }

        return true;
    }

    private void ProcessLifeCycleCommand(LifecycleCommand command)
    {
        switch (command)
        {
            case JoinCommand joinCommand:
                var ownedEntityCount = _entities.Values.Count(
                    entity => entity.PlayerId == joinCommand.PlayerId);

                if (ownedEntityCount >= MaxEntitiesPerPlayer)
                {
                    Emit(new ActionCancelled(tick, -1, command.GetType().Name, "Player owns maximum number of entities allowed"));
                    return;
                }

                var newEntity = new Entity(getNextEntityId(), 0, 0, joinCommand.PlayerId);
                AddEntity(newEntity);
                break;
            case DisconnectCommand disconnectCommand:
                if (_entities.TryGetValue(disconnectCommand.EntityId, out var entityToRemove))
                {
                    if (!entityToRemove.CheckPlayerOwnership(disconnectCommand.PlayerId))
                    {
                        Emit(new ActionCancelled(tick, disconnectCommand.EntityId, command.GetType().Name, "Player doesn't own entity"));
                        return;
                    }
                    RemoveEntity(entityToRemove);
                }
                break;
            case DisconnectPlayerCommand disconnectPlayerCommand:
                foreach (var entity in _entities.Values
                    .Where(e => e.PlayerId == disconnectPlayerCommand.PlayerId)
                    .ToList())
                {
                    RemoveEntity(entity);
                }
                break;
            default:
                throw new ArgumentException($"Unknown lifecycle command type: {command.GetType().Name}");
        }
    }
    private void ProcessActionCommand(ActionCommand command)
    {
        // Cancel instead of throwing, so one stale command doesn't abort the whole tick
        if (!_entities.TryGetValue(command.EntityId, out var entity))
        {
            Emit(new ActionCancelled(tick, command.EntityId, command.GetType().Name, "Entity does not exist."));
            return;
        }
        if (!entity.CheckPlayerOwnership(command.PlayerId))
        {
            Emit(new ActionCancelled(tick, command.EntityId, command.GetType().Name, "Player doesn't own entity"));
            return;
        }

        if (!entity.IsAlive)
        {
            Emit(new ActionCancelled(tick, command.EntityId, command.GetType().Name, "Entity is dead."));
            return;
        }
        var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(
            entity.Position.X, entity.Position.Y, command.Direction);


        switch (command)
        {
            case MoveCommand moveCommand:
                {
                    try
                    {
                        MoveEntity(entity, targetX, targetY);
                    }
                    catch (ArgumentException ex)
                    {
                        Emit(new ActionCancelled(tick, entity.Id, nameof(MoveCommand), ex.Message));
                    }
                    break;
                }
            case AttackCommand attackCommand:
                {

                    try
                    {
                        var targetEntity = _grid.GetEntityAt(targetX, targetY);
                        if (targetEntity == null)
                        {
                            Emit(new ActionCancelled(tick, entity.Id, nameof(AttackCommand), "No target entity at the specified direction."));
                            return;
                        }
                        AttackAction(entity, targetEntity);
                    }
                    catch (ArgumentException ex)
                    {
                        throw new ArgumentException($"Error processing attack command for entity {entity.Id}: {ex.Message}", ex);
                    }
                    break;
                }
            default:
                throw new ArgumentException($"Unknown command type: {command.GetType().Name}");
        }

    }
    private void Mark0HealthEntitiesAsDead()
    {
        var dyingEntities = _entities.Values.Where(e => e.Health <= 0 && e.IsAlive).ToList();
        if (dyingEntities.Count == 0)
            return;

        var hitsByVictim = _tickEvents.OfType<EntityHitEvent>().ToLookup(h => h.VictimId);

        // Pass 1: credit kills before MarkDead so mutual kills don't throw on dead attackers
        foreach (var entity in dyingEntities)
        {
            List<int> killerIds = new List<int>();
            List<int> killerPlayerIds = new List<int>();
            HashSet<int> creditedPlayerIds = new HashSet<int>();

            foreach (var hit in hitsByVictim[entity.Id])
            {
                if (hit.AttackerPlayerId == entity.PlayerId)
                    continue;

                if (!creditedPlayerIds.Add(hit.AttackerPlayerId))
                    continue;

                if (_entities.TryGetValue(hit.AttackerId, out var attacker) && attacker.IsAlive)
                {
                    attacker.RecordKill();
                    killerIds.Add(hit.AttackerId);
                    killerPlayerIds.Add(hit.AttackerPlayerId);
                }
            }

            Emit(new EntityDeathEvent(tick, entity.Id, killerIds.ToArray(), entity.PlayerId, killerPlayerIds.ToArray()));
        }

        // Pass 2: remove from grid and mark dead
        foreach (var entity in dyingEntities)
        {
            _grid.Remove(entity);
            entity.MarkDead(tick);
        }
    }

    private void RespawnEntity(Entity entity)
    {
        if (!_grid.TryGetRandomFreeCell(_random, out var x, out var y))
        {
            Emit(new ActionCancelled(tick, entity.Id, "Respawn", "No free cells available for respawn."));
            return;
        }

        _grid.TryPlace(x, y, entity);
        entity.Respawn();
        Emit(new EntityRespawned(tick, entity.Id, x, y));
    }
    private void AddEntity(Entity entity)
    {
        if (!_grid.TryGetRandomFreeCell(_random, out var x, out var y))
        {
            Emit(new ActionCancelled(tick, entity.Id, "Join", "No free cells available for joining."));
            return;
        }

        _grid.TryPlace(x, y, entity);
        _entities.Add(entity.Id, entity);

        Emit(new EntityJoined(tick, entity.Id, entity.PlayerId, x, y));
        // Console.WriteLine($"Entity {entity.Id} has joined the arena at ({x}, {y}).");
    }

    private void RemoveEntity(Entity entity)
    {
        // Remove idempotent, cz it can happen player is already disconnected or entity is already dead
        _entities.Remove(entity.Id);
        if (_grid.Contains(entity))
        {
            _grid.Remove(entity);
        }
        Emit(new EntityRemoved(tick, entity.Id));
        // Console.WriteLine($"Entity {entity.Id} has been removed from the arena.");
    }

    private void MoveEntity(Entity entity, int targetX, int targetY)
    {

        // maybe use the direction one to avoid moving unnecessarily
        if (!_grid.TryMove(targetX, targetY, entity))
        {
            throw new ArgumentException($"Failed to move entity {entity.Id} to ({targetX}, {targetY}). The target cell may be occupied or out of bounds.");
        }

    }

    private void AttackAction(Entity attacker, Entity? target)
    {
        if (attacker == null || target == null)
        {
            Emit(new ActionCancelled(tick, attacker?.Id ?? -1, "Attack", "Attacker or target entity is null."));
            return;
        }

        if (target.IsAlive)
        {
            target.TakeDamage(attacker.AttackPower);

        }


        Console.WriteLine($"Entity {attacker.Id} attacked Entity {target.Id}. Target's health is now {target.Health}.");

        Emit(new EntityHitEvent(tick, attacker.Id, target.Id, attacker.AttackPower, attacker.PlayerId, target.PlayerId));

    }


}

// How to 
