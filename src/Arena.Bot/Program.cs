using Arena.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

var playerId = args.Length > 0
    ? int.Parse(args[0])
    : 1;

var connection = new HubConnectionBuilder()
                .WithUrl($"http://localhost:5030/ArenaHub?playerId={playerId}")
                .WithAutomaticReconnect()
                .Build();

connection.On<string>("ReceiveMessage", message =>
{
    Console.WriteLine($"[server] {message}");
});

connection.On<GridSnapshot, IReadOnlyList<Event>>(
    "OnTick",
    async (grid, events) =>
    {
        // Decide and send actions here.
        await Task.CompletedTask;
    });