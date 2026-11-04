using System.Threading.Channels;
using Arena.Contracts;
using Arena.Core;

var builder = WebApplication.CreateBuilder(args);

var commandChannel = Channel.CreateUnbounded<Command>();

builder.Services.AddSingleton(commandChannel);
builder.Services.AddSingleton<ArenaStateStore>();
// Register the channel reader used by ArenaWorker.
builder.Services.AddSingleton<ChannelReader<Command>>(
    commandChannel.Reader);

// Register the writer for controllers, hubs, or other producers.
builder.Services.AddSingleton<ChannelWriter<Command>>(
    commandChannel.Writer);

// One shared mutable arena instance.
builder.Services.AddSingleton<ArenaObject>();


builder.Services.AddHostedService<ArenaWorker>();
builder.Services.AddControllers();
var app = builder.Build();
app.MapGet("/", () => "Hello World!");
app.MapControllers();
app.Run();
