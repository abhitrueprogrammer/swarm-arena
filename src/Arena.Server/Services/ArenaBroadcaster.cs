using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;

public class ArenaBroadcaster(
    ChannelReader<ArenaPublication> publicationReader,
    IHubContext<ArenaHub, IArenaClient> hubContext
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var publication in publicationReader.ReadAllAsync(stoppingToken))
        {
            await hubContext.Clients.All.OnTick(publication.Grid, publication.Events);
        }
    }
}