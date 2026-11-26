using System.Text.Json.Serialization;
using System.Threading.Channels;
using Arena.Contracts;
using Arena.Core;

var builder = WebApplication.CreateBuilder(args);

var commandChannel = Channel.CreateUnbounded<Command>();
builder.Services.AddSignalR();
builder.Services.AddSingleton(commandChannel);
builder.Services.AddSingleton<ArenaStateStore>();
// Register the channel reader used by ArenaWorker.
builder.Services.AddSingleton(
    commandChannel.Reader);

// Register the writer for controllers, hubs, or other producers.
builder.Services.AddSingleton(
    commandChannel.Writer);

// One shared mutable arena instance.
builder.Services.AddSingleton<ArenaObject>();
builder.Services.AddHostedService<ArenaBroadcaster>();

builder.Services.AddHostedService<ArenaWorker>();
builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter()); //needed to convert Right to 1,2,3,4
    });

var publicationChannel =
    Channel.CreateBounded<ArenaPublication>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = true,
            SingleReader = true
        });
// channel with cap 1

builder.Services.AddSingleton(publicationChannel.Writer);
builder.Services.AddSingleton(publicationChannel.Reader);
var app = builder.Build();

app.MapGet("/", () => "Hello World!");
app.MapControllers();
app.MapHub<ArenaHub>("/ArenaHub");
app.Run();
