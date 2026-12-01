using System.Threading.Channels;

class PersistenceWorker(
    [FromKeyedServices("persistence")] ChannelReader<IReadOnlyList<Event>> eventReader
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await eventReader.WaitToReadAsync(stoppingToken))
        {
           while(eventReader.TryRead(out var events))
            {
                // Persist the events to the database or any other storage mechanism.
                // await PersistEventsAsync(events, stoppingToken);
            }
        }
    }
}