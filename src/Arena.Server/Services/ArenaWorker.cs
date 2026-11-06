


// use dependancy injection to put logger into the worker class

using System.Threading.Channels;
using Arena.Contracts;
using Arena.Core;
using Microsoft.AspNetCore.Mvc;
public sealed class ArenaWorker(
[FromServices] ChannelReader<Command> commandReader,
[FromServices] ArenaObject arenaState,
[FromServices] ChannelWriter<ArenaPublication> publicationWriter
) : BackgroundService
{



    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100)); //convert to a shared option rather than literal
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var commands = new List<Command>();

            while (commandReader.TryRead(out var command))
            {
                commands.Add(command);
            }
            var collapsedCommands = TickCommands.Collapse(commands);
            var res = arenaState.Step(collapsedCommands);
            publicationWriter.TryWrite(new ArenaPublication(
                res.Grid,
                res.Events
            ));
            // logger.LogInformation("Arena Worker running at: {time}", DateTimeOffset.Now);
        }

    }
}