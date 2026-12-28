using Arena.Bot.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHttpClient("ArenaAuth");
builder.Services.AddSingleton<IArenaAuthService>(sp => new ArenaAuthService(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("ArenaAuth"),
    sp.GetRequiredService<ILogger<ArenaAuthService>>()));
builder.Services.AddSingleton<IArenaConnectionService, ArenaConnectionService>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
