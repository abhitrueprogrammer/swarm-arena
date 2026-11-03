


// use dependancy injection to put logger into the worker class

using System.Threading.Channels;
using Arena.Contracts;
using Arena.Core;

public sealed class ArenaWorker(
ChannelReader<Command> _commandReader,
ArenaObject _arenaState,
ILogger<ArenaWorker> _logger

) : BackgroundService
{


    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Arena Worker running at: {time}", DateTimeOffset.Now);
            await Task.Delay(1000, stoppingToken);
        }
    }
}