using Arena.Contracts;

namespace Arena.Core;

public class Arena
{

    private readonly Grid _grid;

    private readonly List<Entity> _entities;
    // entities remember their positions, and the grid is a 2D array of entities. The arena is responsible for processing commands and updating the grid and entities accordingly.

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
                AttackEntity(entity, command.TargetX, command.TargetY);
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

    public void AttackAction(Entity attacker, Entity target)
    {
        if (target.Health <= 0)
        {
            throw new ArgumentException($"Target entity {target.Id} is already defeated.");
        }

        target.Health -= 25;

        if (target.Health <= 0)
        {
            Console.WriteLine($"Entity {target.Id} has been defeated.");
            _entities.Remove(target);
        }
    }
    public void AttackEntity(Entity attacker, int targetX, int targetY)
    {
        var targetEntity = _entities.FirstOrDefault(e => e.X == targetX && e.Y == targetY);
        if (targetEntity == null)
        {
            throw new ArgumentException($"No entity found at position ({targetX}, {targetY}) to attack.");
        }
        AttackAction(attacker, targetEntity);

    }
}

// How to 
