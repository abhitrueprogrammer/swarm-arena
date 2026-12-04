```C#
using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.AspNetCore.SignalR;

public class ArenaBroadcaster(
    ChannelReader<GridSnapshot> gridPublicationReader,
    [FromKeyedServices("broadcast")] ChannelReader<IReadOnlyList<Event>> eventPublicationReader,
    IHubContext<ArenaHub, IArenaClient> hubContext,
    ILogger<ArenaBroadcaster> logger
) : BackgroundService
{
    private const int MaxEventsPerBroadcast = 300;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!eventPublicationReader.CanPeek)
            throw new InvalidOperationException(
                "The events channel must support peeking.");

        await foreach (var grid in gridPublicationReader.ReadAllAsync(stoppingToken))
        {
            try
            {
                var events = new List<Event>();

                while (eventPublicationReader.TryPeek(out var next))
                {
                    if (events.Count > 0 && events.Count + next.Count > MaxEventsPerBroadcast)
                        break;

                    if (!eventPublicationReader.TryRead(out var batch))
                        break;

                    events.AddRange(batch);
                }

                await hubContext.Clients.All.OnTick(grid, events);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Broadcast tick failed");
            }
        }
    }
}