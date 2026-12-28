using System.Security.Claims;
using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

// sanitise input from clients to prevent injection attacks
[Authorize]
public sealed class ArenaHub(
    ChannelWriter<Command> commandWriter,
    ILogger<ArenaHub> logger,
    PlayerConnectionTracker connectionTracker
) : Hub<IArenaClient>
{
    public override async Task OnConnectedAsync()
    {
        var playerId = GetPlayerId();

        if (playerId is null)
        {
            logger.LogWarning("Connection attempt without a valid playerId.");
            Context.Abort();
            return;
        }

        connectionTracker.OnConnected(playerId.Value, Context.ConnectionId);
        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            playerId.Value.ToString());
        await Clients.Caller.ReceiveMessage(
            $"Connected to Arena as Player {playerId}");

        logger.LogInformation(
            "Player {PlayerId} connected with Connection ID {ConnectionId}.",
            playerId,
            Context.ConnectionId);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var playerId = GetPlayerId();

        if (playerId is not null)
        {
            connectionTracker.OnDisconnected(playerId.Value, Context.ConnectionId);
            await Groups.RemoveFromGroupAsync(
                Context.ConnectionId,
                playerId.Value.ToString());
            logger.LogInformation(
                "Player {PlayerId} disconnected.",
                playerId);
        }

        await base.OnDisconnectedAsync(exception);
    }

    public Task SpawnEntity()
    {
        var playerId = GetPlayerId()
            ?? throw new HubException("Invalid player.");

        EnqueueCommand(new JoinCommand(playerId));
        return Task.CompletedTask;
    }

    public Task Move(int entityId, Direction direction)
    {
        var playerId = GetPlayerId()
            ?? throw new HubException("Invalid player.");
        EnqueueCommand(new MoveCommand(playerId, entityId, direction));
        return Task.CompletedTask;
    }

    public Task Skip(int entityId)
    {
        // Skipping is effectively a no-op
        return Task.CompletedTask;
    }

    public Task Attack(int entityId, Direction direction)
    {
        var playerId = GetPlayerId()
            ?? throw new HubException("Invalid player.");
        EnqueueCommand(new AttackCommand(playerId, entityId, direction));
        return Task.CompletedTask;
    }

    private void EnqueueCommand(Command command)
    {
        if (!commandWriter.TryWrite(command))
        {
            throw new HubException("The arena command queue is unavailable.");
        }
    }

    // current implementation assumes playerId is passed as a query param
    // e.g., ws://localhost:5000/arenaHub?playerId=123
    // later auth will provide
    private int? GetPlayerId()
    {
        var value = Context.User?.FindFirstValue("player_id");
        return int.TryParse(value, out var playerId) && playerId > 0
            ? playerId
            : null;
    }
}