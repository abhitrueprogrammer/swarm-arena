using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR;

public class ArenaBroadcaster(
    ChannelReader<GridSnapshot> gridPublicationReader,
    [FromKeyedServices("broadcast")] ChannelReader<IReadOnlyList<Event>> eventPublicationReader,
    IHubContext<ArenaHub, IArenaClient> hubContext
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var grid in gridPublicationReader.ReadAllAsync(stoppingToken))
        {
            var toRead = eventPublicationReader.Count;
            var events = new List<Event>();

            for (var i = 0; i < toRead && eventPublicationReader.TryRead(out var ev); i++)
            {
                events.AddRange(ev);
            }
            await hubContext.Clients.All.OnTick(grid, events);
        }
    }
}