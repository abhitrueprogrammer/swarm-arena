using Arena.Contracts;

namespace Arena.Core;

public class Arena
{

    private readonly Grid _grid;

    private readonly List<Entity> _entities;
    // entities remember their positions, and the grid is a 2D array of entities. The arena is responsible for processing commands and updating the grid and entities accordingly.
    private int tick = 0;
    public Arena(List<Entity> entities)
    {

        _entities = entities;

        foreach (var entity in _entities)
        {
            if (entity.X < 0 || entity.X >= _grid.Width || entity.Y < 0 || entity.Y >= _grid.Height)
            {
                throw new ArgumentException($"Entity {entity.Id} is out of bounds.");
            }

        }
        _grid = new Grid(32, 32, entities);

    }

    public Entity? GetWinner()
    {
        return _entities
            .OrderByDescending(e => e.Kills)
            .ThenBy(e => e.Deaths)
            .ThenBy(e => e.Id)
            .FirstOrDefault();
    }

    public Grid Step(List<Command> commands)
    {
        tick++;
        // Drain
        // Happens on the server
        // Movement
        foreach (var command in commands.Where(c => c.Type == CommandType.Move))
        {
            ProcessCommand(command);
        }
        // Combat
        foreach (var command in commands.Where(c => c.Type == CommandType.Attack))
        {
            ProcessCommand(command);
        }
        // Death

        RemoveDeadEntities();

        // Respawns and power-ups
        if (tick % 60 == 0)
        {
            foreach (var entity in _entities.Where(e => e.Health <= 0))
            {
                RespawnEntity(entity);
            }
        }
        return _grid;

        // After 100 ticks, put power-ups on the grid
        // Publish
    }

    public void RemoveDeadEntities()
    {
        foreach (var entity in _entities.Where(e => e.Health <= 0).ToList())
        {
            _entities.Remove(entity);
            entity.Deaths++;
            Console.WriteLine($"Entity {entity.Id} has been removed from the arena.");
        }
    }
    public void RespawnEntity(Entity entity)
    {
        // if entity is dead, respawn it at a random unoccupied location on the grid with full health

        var random = new Random();
        int x, y;
        do
        {
            x = random.Next(0, _grid.Width);
            y = random.Next(0, _grid.Height);
        } while (_entities.Any(e => e.X == x && e.Y == y && e.Health > 0));
        entity.X = x;
        entity.Y = y;
        entity.Health = 100;
        Console.WriteLine($"Entity {entity.Id} has respawned at ({x}, {y}).");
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
                try
                {
                    MoveEntity(entity, command.TargetX, command.TargetY);
                }
                catch (ArgumentException ex)
                {
                    Console.WriteLine($"Error processing move command for entity {entity.Id}: {ex.Message}");
                }
                break;
            case CommandType.Attack:
                if (command is not AttackCommand attackCommand)
                {
                    throw new ArgumentException("Invalid command type for attack.");
                }
                var (targetX, targetY) = GetAttackDirection(entity, attackCommand.Direction);
                AttackAction(entity, _entities.FirstOrDefault(e => e.X == targetX && e.Y == targetY));
                break;
            default:
                throw new ArgumentException($"Unknown command type: {command.Type}");
        }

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

        entity.X = targetX;
        entity.Y = targetY;
    }
    public (int, int) GetAttackDirection(Entity attacker, Direction direction)
    {
        int targetX = attacker.X;
        int targetY = attacker.Y;

        switch (direction)
        {
            case Direction.Up:
                targetY -= 1;
                break;
            case Direction.Down:
                targetY += 1;
                break;
            case Direction.Left:
                targetX -= 1;
                break;
            case Direction.Right:
                targetX += 1;
                break;
            default:
                throw new ArgumentException($"Invalid direction: {direction}");
        }

        return (targetX, targetY);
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

        // For simplicity, let's say each attack reduces the target's health by 10.
        target.Health -= 10;
        
        if (target.Health <= 0)
        {
            target.Health = 0;
            attacker.Kills++;
            Console.WriteLine($"Entity {attacker.Id} killed Entity {target.Id}.");
        }
        else
        {
            Console.WriteLine($"Entity {attacker.Id} attacked Entity {target.Id}. Target's health is now {target.Health}.");
        }

    }


}

// How to 
