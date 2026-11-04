


// use dependancy injection to put logger into the worker class

using System.Threading.Channels;
using Arena.Contracts;
using Arena.Core;

public sealed class ArenaWorker(
ChannelReader<Command> commandReader,
ArenaObject _arenaState,
ILogger<ArenaWorker> _logger

) : BackgroundService
{

    private readonly ArenaObject _arena = new(seed: 1234);


    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        var tick = 0;

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var commands = new List<Command>();

            while (commandReader.TryRead(out var command))
            {
                commands.Add(command);
            }
            var collapsedCommands = TickCommands.Collapse(commands);
            _arena.Step(collapsedCommands);
            _logger.LogInformation("Arena Worker running at: {time}", DateTimeOffset.Now);
        }

    }
}