using Arena.Contracts;

namespace Arena.Core;

public partial class ArenaObject
{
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
            Emit(new ActionCancelled(_tick, command.EntityId, command.PlayerId, nameof(MoveCommand), "Entity does not exist."));
            return false;
        }
        if (entity.PlayerId != command.PlayerId)
        {
            Emit(new ActionCancelled(_tick, command.EntityId, command.PlayerId, nameof(MoveCommand), "Player doesn't own entity"));
            return false;
        }

        if (!entity.IsAlive)
        {
            Emit(new ActionCancelled(_tick, command.EntityId, command.PlayerId, nameof(MoveCommand), "Entity is dead."));
            return false;
        }

        var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(
            entity.Position.X, entity.Position.Y, command.Direction);
        if (targetX < 0 || targetX >= _grid.Width || targetY < 0 || targetY >= _grid.Height)
        {
            Emit(new ActionCancelled(_tick, entity.Id, command.PlayerId, nameof(MoveCommand), $"Target position ({targetX}, {targetY}) is out of bounds."));
            return false;
        }

        if (_grid.IsFree(targetX, targetY) == false)
        {
            Emit(new ActionCancelled(_tick, entity.Id, command.PlayerId, nameof(MoveCommand), $"Target position ({targetX}, {targetY}) is already occupied."));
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

                if (ownedEntityCount >= GameRules.MaxEntitiesPerPlayer)
                {
                    Emit(new ActionCancelled(_tick, -1, joinCommand.PlayerId, nameof(JoinCommand), "Player owns maximum number of entities allowed"));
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
                        Emit(new ActionCancelled(_tick, disconnectCommand.EntityId, disconnectCommand.PlayerId, command.GetType().Name, "Player doesn't own entity"));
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
            Emit(new ActionCancelled(_tick, command.EntityId, command.PlayerId, command.GetType().Name, "Entity does not exist."));
            return;
        }
        if (!entity.CheckPlayerOwnership(command.PlayerId))
        {
            Emit(new ActionCancelled(_tick, command.EntityId, command.PlayerId, command.GetType().Name, "Player doesn't own entity"));
            return;
        }

        if (!entity.IsAlive)
        {
            Emit(new ActionCancelled(_tick, command.EntityId, command.PlayerId, command.GetType().Name, "Entity is dead."));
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
                        Emit(new ActionCancelled(_tick, entity.Id, command.PlayerId, nameof(MoveCommand), ex.Message));
                    }
                    break;
                }
            case AttackCommand attackCommand:
                {
                    try
                    {
                        ResolveAttack(entity, attackCommand.Direction);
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

    private void RespawnEntity(Entity entity)
    {
        if (!TryGetRandomFreeCellExcludingPowerUps(out var respawnX, out var respawnY))
        {
            Emit(new ActionCancelled(_tick, entity.Id, entity.PlayerId, "Respawn", "No free cells available for respawn."));
            return;
        }

        _grid.TryPlace(respawnX, respawnY, entity);
        entity.Respawn();
        Emit(new EntityRespawned(_tick, entity.Id, respawnX, respawnY));
    }

    private void AddEntity(Entity entity)
    {
        if (!TryGetRandomFreeCellExcludingPowerUps(out var spawnX, out var spawnY))
        {
            Emit(new ActionCancelled(_tick, entity.Id, entity.PlayerId, nameof(JoinCommand), "No free cells available for joining."));
            return;
        }

        _grid.TryPlace(spawnX, spawnY, entity);
        _entities.Add(entity.Id, entity);

        Emit(new EntityJoined(_tick, entity.Id, entity.PlayerId, spawnX, spawnY));
    }

    private void RemoveEntity(Entity entity)
    {
        // Remove idempotent, cz it can happen player is already disconnected or entity is already dead
        _entities.Remove(entity.Id);
        if (_grid.Contains(entity))
        {
            _grid.Remove(entity);
        }
        Emit(new EntityRemoved(_tick, entity.Id));
    }

    private void MoveEntity(Entity entity, int targetX, int targetY)
    {
        // maybe use the direction one to avoid moving unnecessarily
        if (!_grid.TryMove(targetX, targetY, entity))
        {
            throw new ArgumentException($"Failed to move entity {entity.Id} to ({targetX}, {targetY}). The target cell may be occupied or out of bounds.");
        }
    }
}
