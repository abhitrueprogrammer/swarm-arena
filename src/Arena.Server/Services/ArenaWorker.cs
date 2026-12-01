


// use dependancy injection to put logger into the worker class

using System.Threading.Channels;
using Arena.Contracts;
using Arena.Core;
using Microsoft.AspNetCore.Mvc;
public sealed class ArenaWorker(
[FromServices] ChannelReader<Command> commandReader,
[FromServices] ArenaObject arenaState,
[FromServices] ChannelWriter<GridSnapshot> gridPublicationWriter,
[FromKeyedServices("persistence")] ChannelWriter<IReadOnlyList<Event>> persistenceEventWriter,
    [FromKeyedServices("broadcast")] ChannelWriter<IReadOnlyList<Event>> broadcastEventReader,

[FromServices] ArenaStateStore ArenaStore
) : BackgroundService
{



    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50)); //convert to a shared option rather than literal
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var commands = new List<Command>();

            while (commandReader.TryRead(out var command))
            {
                commands.Add(command);
            }
            var collapsedCommands = TickCommands.Collapse(commands);
            var res = arenaState.Step(collapsedCommands);
            var publication = new ArenaPublication(
                res.Grid,
                res.Events
            );
            if (res.Events.Count > 0)
            {
                broadcastEventReader.TryWrite(res.Events);
                persistenceEventWriter.TryWrite(res.Events);
            }

            gridPublicationWriter.TryWrite(publication.Grid);
            ArenaStore.Set(publication);
            // logger.LogInformation("Arena Worker running at: {time}", DateTimeOffset.Now);
        }

    }
}