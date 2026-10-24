using Arena.Contracts;

namespace Arena.Core;

public class Arena
{

    private readonly Grid _grid;
    private readonly Random _random;

    private readonly List<Entity> _entities = new List<Entity>();
    // entities remember their positions, and the grid is a 2D array of entities. The arena is responsible for processing commands and updating the grid and entities accordingly.
    private int tick = 0;
    private readonly List<Event> _tickEvents = new();

    private void Emit(Event e) => _tickEvents.Add(e);
    public Arena(int? seed = null)
    {
        _random = seed.HasValue ? new Random(seed.Value) : new Random();
        _grid = new Grid(32, 32);
    }

    public Entity? GetWinner()
    {
        return _entities
            .OrderByDescending(e => e.Kills)
            .ThenBy(e => e.Deaths)
            .ThenBy(e => e.Id)
            .FirstOrDefault();
    }

    public (Grid, List<Event>) Step(TickCommands commands)
    {
        tick++;
        _tickEvents.Clear();
        // Drain
        // Happens on the server
        // Join and disconnect check first
        foreach (var command in commands.Lifecycle)
        {
            ProcessCommand(command);
        }
        // Movement
        foreach (var command in commands.Actions.Values.Where(c => c.Type == CommandType.Move))
        {
            ProcessCommand(command);
        }
        // Combat
        foreach (var command in commands.Actions.Values.Where(c => c.Type == CommandType.Attack))
        {
            ProcessCommand(command);
        }
        // Death

        Mark0HealthEntitiesAsDead();

        // Respawns and power-ups
        foreach (var entity in _entities.Where(e => !e.IsAlive).ToList())
        {

            if (tick - entity.DiedAtTick >= 5) // respawn after 5 ticks
            {
                RespawnEntity(entity);
                entity.DiedAtTick = -1; // reset death tick
            }
        }

        // After 100 ticks, put power-ups on the grid
        // Publish
        return (_grid, _tickEvents.ToList());
    }

    public void ProcessCommand(Command command)
    {
        var entity = _entities.FirstOrDefault(e => e.Id == command.EntityId);
        if (entity == null)
        {
            throw new ArgumentException($"Entity {command.EntityId} does not exist.");
        }

        switch (command.Type)
        {
            case CommandType.Move:
                {
                    try
                    {
                        if (command is not MoveCommand moveCommand)
                        {
                            throw new ArgumentException("Invalid command type for move.");
                        }
                        var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, moveCommand.Direction);
                        MoveEntity(entity, targetX, targetY);
                    }
                    catch (ArgumentException ex)
                    {
                        Console.WriteLine($"Error processing move command for entity {entity.Id}: {ex.Message}");
                    }
                    break;
                }
            case CommandType.Attack:
                {
                    if (command is not AttackCommand attackCommand)
                    {
                        throw new ArgumentException("Invalid command type for attack.");
                    }
                    var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(entity.X, entity.Y, attackCommand.Direction);
                    AttackAction(entity, _entities.FirstOrDefault(e => e.X == targetX && e.Y == targetY));
                    break;
                }
            case CommandType.Join:
                {
                    AddEntity(entity);
                    break;
                }
            case CommandType.Disconnect:
                {
                    RemoveEntity(entity);
                    break;
                }
            default:
                throw new ArgumentException($"Unknown command type: {command.Type}");
        }

    }
    public void Mark0HealthEntitiesAsDead()
    {
        foreach (var entity in _entities.Where(e => e.Health <= 0).ToList())
        {
            entity.IsAlive = false;
            entity.Deaths++;
            Console.WriteLine($"Entity {entity.Id} has been removed from the arena.");
        }
    }

    public void RespawnEntity(Entity entity)
    {
        if (!_grid.TryGetRandomFreeCell(_random, out var x, out var y))
        {
            throw new InvalidOperationException("No free cells available for respawn.");
        }

        _grid.TryPlace(x, y, entity);
        entity.Health = 100;
        entity.IsAlive = true;
        Console.WriteLine($"Entity {entity.Id} has respawned at ({x}, {y}).");
    }
    public void AddEntity(Entity entity)
    {
        if (!_grid.TryGetRandomFreeCell(_random, out var x, out var y))
        {
            throw new InvalidOperationException("No free cells available for respawn.");
        }

        _grid.TryPlace(x, y, entity);
        _entities.Add(entity);

        Emit(new EntityJoined(tick, entity.Id, entity.PlayerId, x, y));
        // Console.WriteLine($"Entity {entity.Id} has joined the arena at ({x}, {y}).");
    }

    public void RemoveEntity(Entity entity)
    {
        _entities.Remove(entity);
        _grid.Remove(entity);
        Emit(new EntityRemoved(tick, entity.Id));
        // Console.WriteLine($"Entity {entity.Id} has been removed from the arena.");
    }

    public void MoveEntity(Entity entity, int targetX, int targetY)
    {
        if (targetX < 0 || targetX >= _grid.Width || targetY < 0 || targetY >= _grid.Height)
        {
            throw new ArgumentException($"Target position ({targetX}, {targetY}) is out of bounds.");
        }

        var targetEntity = _entities.FirstOrDefault(e => e.X == targetX && e.Y == targetY);
        if (targetEntity != null)
        {
            throw new ArgumentException($"Target position ({targetX}, {targetY}) is already occupied by entity {targetEntity.Id}.");
        }


        _grid.TryPlace(targetX, targetY, entity);
    }

    public void AttackLocation(Entity attacker, int targetX, int targetY)
    {
        var targetEntity = _entities.FirstOrDefault(e => e.X == targetX && e.Y == targetY);
        if (targetEntity == null)
        {
            Console.WriteLine($"No entity found at position ({targetX}, {targetY}) to attack, attacking empty space.");
        }

        AttackAction(attacker, targetEntity);
    }

    public void AttackAction(Entity attacker, Entity? target)
    {
        if (attacker == null || target == null)
        {
            throw new ArgumentException("Attacker or target entity is null.");
        }

        if (target.IsAlive)
        {
            target.Health -= attacker.AttackPower;

        }

        if (target.Health <= 0)
        {
            target.Health = 0;
            attacker.Kills++;
            Emit(new EntityDeathEvent(tick, target.Id, new int[] { attacker.Id }));
        }
        else
        {
            Console.WriteLine($"Entity {attacker.Id} attacked Entity {target.Id}. Target's health is now {target.Health}.");
        }

    }


}

// How to 
