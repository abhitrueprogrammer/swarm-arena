using Arena.Contracts;

namespace Arena.Core;

public class Arena
{

    private readonly Grid _grid;
    
    private readonly List<Entity> _entities;
    // entities remember their positions, and the grid is a 2D array of entities. The arena is responsible for processing commands and updating the grid and entities accordingly.

    public Arena(List<Entity> entities)
    {

        _entities =  entities;
        
        foreach (var entity in _entities)
        {
            if (entity.X < 0 || entity.X >= _grid.Width || entity.Y < 0 || entity.Y >= _grid.Height)
            {
                throw new ArgumentException($"Entity {entity.Id} is out of bounds.");
            }

        }
        _grid = new Grid(32, 32, entities);
        
    }
}

// How to 
