using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR;

// sanitise input from clients to prevent injection attacks
public sealed class ArenaHub(
    ChannelWriter<Command> commandWriter,
    ChannelWriter<ArenaPublication> publicationWriter,
    ILogger<ArenaHub> logger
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
        EnqueueCommand(new MoveCommand(entityId, direction));
        return Task.CompletedTask;
    }

    public Task Attack(int entityId, Direction direction)
    {
        EnqueueCommand(new AttackCommand(entityId, direction));
        return Task.CompletedTask;
    }

    private void EnqueueCommand(Command command)
    {
        if (!commandWriter.TryWrite(command))
        {
            throw new HubException("The arena command queue is unavailable.");
        }
    }

    private int? GetPlayerId()
    {
        var value = Context.GetHttpContext()?
            .Request.Query["playerId"]
            .ToString();

        return int.TryParse(value, out var playerId)
            ? playerId
            : null;
    }
}