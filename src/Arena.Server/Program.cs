using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Arena.Contracts;
using Arena.Core;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

var commandChannel = Channel.CreateUnbounded<Command>();
builder.Services.AddSignalR();
//register for auth by m$ id
builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddAuthorization();
builder.Services.AddScoped<
    IUserClaimsPrincipalFactory<AppUser>,
     AppUserClaimsPrincipalFactory>();

builder.Services
    .AddIdentityApiEndpoints<AppUser>(opt =>
    {
        opt.Password.RequiredLength = 8;
        opt.User.RequireUniqueEmail = true;
        opt.Lockout.MaxFailedAccessAttempts = 5;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddUserManager<AppUserManager>();

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var connectionString = builder.Configuration.GetConnectionString("Redis")!;
    try
    {
        return ConnectionMultiplexer.Connect(connectionString);
    }
    catch (RedisConnectionException ex)
    {
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Redis");
        log.LogCritical(ex, "Could not connect to Redis at {Redis}. Make sure Redis is running.", connectionString);
        throw;
    }
});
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
builder.Services.AddSingleton<PlayerConnectionTracker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PlayerConnectionTracker>());

// boardcasters
builder.Services.AddHostedService<ArenaBroadcaster>();
builder.Services.AddHostedService<LeaderboardBroadcaster>();

builder.Services.AddHostedService<ArenaWorker>();
builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter()); //needed to convert Right to 1,2,3,4
    });
var eventPublicationChannel =
    Channel.CreateUnbounded<IReadOnlyList<Event>>(
        new UnboundedChannelOptions()
        {
            SingleWriter = true,
            SingleReader = true
        });
var gridPublicationChannel =
    Channel.CreateBounded<GridSnapshot>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = true,
            SingleReader = true
        });
// channel with cap 1
var persistenceEventChannel =
    Channel.CreateUnbounded<IReadOnlyList<Event>>(
        new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });

builder.Services.AddKeyedSingleton("broadcast", eventPublicationChannel.Writer);
builder.Services.AddKeyedSingleton("broadcast", eventPublicationChannel.Reader);
builder.Services.AddKeyedSingleton("persistence", persistenceEventChannel.Writer);
builder.Services.AddKeyedSingleton("persistence", persistenceEventChannel.Reader);

builder.Services.AddHostedService<PersistenceWorker>();
builder.Services.AddSingleton(gridPublicationChannel.Writer);
builder.Services.AddSingleton(gridPublicationChannel.Reader);
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
}

app.UseAuthentication(); //used to get user
app.UseAuthorization(); // used to know if the user is allowed here

app.MapGet("/ping", () => "pong");
app.MapControllers();
app.MapHub<ArenaHub>("/ArenaHub");


app.MapIdentityApi<AppUser>();

app.MapGet("/me", (ClaimsPrincipal user) =>
    new
    {
        username = user.Identity?.Name,
        playerId = int.Parse(user.FindFirstValue("player_id")!)
    })
.RequireAuthorization();

app.Run();
