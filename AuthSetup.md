# Auth Setup Guide (`HeadlessArena`)

This guide documents how ASP.NET Core Identity token authentication is wired into **`Arena.Server`** and how to configure **`Arena.Bot.Worker`** (and other SignalR/HTTP clients) to authenticate against it.

---

## Current State in This Repo

Parts of the server-side Identity setup are already in place:

- **`src/Arena.Server/Arena.Server.csproj`** (`net10.0`) already includes:
  - `Microsoft.AspNetCore.Identity.EntityFrameworkCore`
  - `Microsoft.EntityFrameworkCore.Sqlite`
  - `Microsoft.EntityFrameworkCore.Design`
- **`src/Arena.Server/db/Data.cs`** defines `AppUser : IdentityUser` and `AppDbContext : IdentityDbContext<AppUser>`.
- **`src/Arena.Server/appsettings.json`** configures `"ConnectionStrings": { "Default": "Data Source=app.db" }`.
- **`src/Arena.Server/Migrations/`** already has `InitialIdentity`, and `src/Arena.Server/app.db` exists.
- **`src/Arena.Server/Program.cs`** registers `AddDbContext<AppDbContext>`, `AddAuthorization()`, `AddIdentityApiEndpoints<AppUser>`, and maps `MapIdentityApi<AppUser>()` + `/me`.

What is **not** wired up yet for real end-to-end auth:

1. **Middleware order in `src/Arena.Server/Program.cs`**: `MapControllers()` and `MapHub<ArenaHub>("/ArenaHub")` are currently called *before* `UseAuthentication()` and `UseAuthorization()`.
2. **Hub authorization & `PlayerId` mapping in `src/Arena.Server/Services/ArenaHub.cs`**: `ArenaHub` does not have `[Authorize]` yet and still reads `?playerId=` from the query string.
3. **Client login & bearer token flow in `src/Arena.Bot.Worker/Worker.cs`**: the bot worker still connects with `?playerId={playerId}` instead of logging in and passing an `AccessTokenProvider`.

---

## 1. Server Setup (`src/Arena.Server`)

### A. User class & `PlayerId` bridge (`src/Arena.Server/db/Data.cs`)

`IdentityUser.Id` is a `string` (GUID), whereas `Arena.Contracts` (`JoinCommand`, `MoveCommand`, `AttackCommand`, `Entity`, `EntityJoined`) expects an `int PlayerId` (`>= 0`).

Add an integer `PlayerId` property to `AppUser` (with a unique index in `AppDbContext`) so each account maps cleanly to an arena player:

```csharp
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

public class AppUser : IdentityUser
{
    public int PlayerId { get; set; }
}

public class AppDbContext : IdentityDbContext<AppUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>()
            .HasIndex(u => u.PlayerId)
            .IsUnique();
    }
}
```

- **Why do this before adding features?** `MapIdentityApi` creates users via `UserManager<AppUser>`. You can assign `PlayerId` when creating/confirming users (or lazily on first `/me` or hub connect if `PlayerId == 0`, using a DB-backed counter/max+1).
- **Putting `PlayerId` into the token claims:** Implement a small `UserClaimsPrincipalFactory<AppUser>` so `"player_id"` is embedded directly into the bearer token issued by `POST /login`—that way `ArenaHub` doesn't need a database query on every `Move`/`Attack` call:

```csharp
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

public sealed class AppUserClaimsPrincipalFactory(
    UserManager<AppUser> userManager,
    IOptions<IdentityOptions> optionsAccessor)
    : UserClaimsPrincipalFactory<AppUser>(userManager, optionsAccessor)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim("player_id", user.PlayerId.ToString()));
        return identity;
    }
}
```

Register it in `Program.cs` before `AddIdentityApiEndpoints<AppUser>`:

```csharp
builder.Services.AddScoped<IUserClaimsPrincipalFactory<AppUser>, AppUserClaimsPrincipalFactory>();
```

### B. Fix middleware order & `/me` in `src/Arena.Server/Program.cs`

In ASP.NET Core, `UseAuthentication()` and `UseAuthorization()` **must** run **before** `MapControllers()`, `MapHub<ArenaHub>(...)`, and minimal API endpoints so `HttpContext.User` is populated when requests hit your controllers and hub.

Update the bottom half of `src/Arena.Server/Program.cs` so the pipeline order is:

```csharp
var app = builder.Build();

app.UseAuthentication(); // 1. Decode bearer token / cookie into HttpContext.User
app.UseAuthorization();  // 2. Enforce [Authorize] / RequireAuthorization()

app.MapGet("/ping", () => "pong");
app.MapIdentityApi<AppUser>(); // Exposes /register, /login, /refresh, etc.

app.MapGet("/me", (ClaimsPrincipal user) => new
{
    username = user.Identity?.Name,
    userId = user.FindFirstValue(ClaimTypes.NameIdentifier),
    playerId = int.TryParse(user.FindFirstValue("player_id"), out var pid) ? pid : (int?)null
})
.RequireAuthorization();

app.MapControllers();
app.MapHub<ArenaHub>("/ArenaHub");

app.Run();
```

- **`/ping`**: stays public for quick health checks.
- **`/me`**: returns the authenticated user's `username`, `userId`, and `playerId` so clients like `Arena.Bot.Worker` can discover their assigned `PlayerId` after logging in.
- **`StateController` (`GET /api/state`) & `DebugController` (`POST /api/debug/commands`)**: remain anonymous unless you add `[Authorize]` to those controllers.

### C. Protect `ArenaHub` (`src/Arena.Server/Services/ArenaHub.cs`)

Add `[Authorize]` to `ArenaHub` and read `playerId` from `Context.User` instead of `Request.Query["playerId"]`:

```csharp
using System.Security.Claims;
using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

[Authorize]
public sealed class ArenaHub(
    ChannelWriter<Command> commandWriter,
    ILogger<ArenaHub> logger
) : Hub<IArenaClient>
{
    // ... OnConnectedAsync, SpawnEntity, Move, Attack stay the same ...

    private int? GetPlayerId()
    {
        var value = Context.User?.FindFirstValue("player_id");
        return int.TryParse(value, out var playerId) && playerId > 0
            ? playerId
            : null;
    }
}
```

- **How `AddIdentityApiEndpoints` tokens work with SignalR:**
  - `AddIdentityApiEndpoints` registers `IdentityConstants.BearerScheme` (ASP.NET Core's **opaque** Bearer Token handler, protected by Data Protection—not a JWT).
  - .NET SignalR clients (`Arena.Bot.Worker`) automatically send `Authorization: Bearer <accessToken>` on both `/negotiate` and the WebSocket upgrade request, so `[Authorize]` works out of the box.
  - *(Note for future browser clients)*: Browser `WebSocket` APIs cannot set custom HTTP headers, so a JS client sends `?access_token=...` in the query string. If you add a browser client later, configure `BearerTokenEvents.OnMessageReceived` for `/ArenaHub` to copy `Request.Query["access_token"]` into `context.Token`.

### D. Apply database migrations (`src/Arena.Server`)

Whenever you modify `AppUser` or `AppDbContext` (for example, adding `PlayerId`), run EF Core commands targeting `src/Arena.Server`:

```powershell
# One-time global tool install (if not already installed)
dotnet tool install --global dotnet-ef

# From repo root (d:\git\sexy_sexy_arena)
dotnet ef migrations add AddPlayerId --project src/Arena.Server
dotnet ef database update --project src/Arena.Server
```

*(Optional for local dev)*: To auto-apply migrations on server startup, add this right after `var app = builder.Build();` in `src/Arena.Server/Program.cs`:

```csharp
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}
```

---

## 2. Client Setup (`src/Arena.Bot.Worker`)

`Arena.Bot.Worker` is a .NET 10 Worker Service (`Microsoft.AspNetCore.SignalR.Client`). No extra NuGet packages are needed—`HttpClient` and `System.Net.Http.Json` are built into `net10.0`.

### A. Configure settings & secrets

`src/Arena.Server/Properties/launchSettings.json` listens on:
- `http://localhost:5030` (`http` profile)
- `https://localhost:7251;http://localhost:5030` (`https` profile)

Update `src/Arena.Bot.Worker/appsettings.json` (and/or `appsettings.Development.json`) with non-secret defaults:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.Hosting.Lifetime": "Information"
    }
  },
  "ServerUrl": "http://localhost:5030",
  "SignalRLogLevel": "Warning",
  "Auth": {
    "Email": "bot1@arena.local"
  }
}
```

Store the password **outside git** using User Secrets (`src/Arena.Bot.Worker/Arena.Bot.Worker.csproj` already has `<UserSecretsId>` configured!):

```powershell
dotnet user-secrets set "Auth:Password" "Passw0rd!" --project src/Arena.Bot.Worker
```

Or pass credentials via environment variables / CLI arguments when running multiple bots:

```powershell
dotnet run --project src/Arena.Bot.Worker -- --Auth:Email=bot2@arena.local --Auth:Password=Passw0rd!
```

### B. Add an Auth / Token Provider (`src/Arena.Bot.Worker/ArenaAuthClient.cs`)

`POST /login` returns an `accessToken`, `expiresIn` (seconds, default `3600`), and `refreshToken`. Because `HubConnection` with `.WithAutomaticReconnect()` may reconnect hours later, wrap login and refresh in a helper that SignalR's `AccessTokenProvider` can call whenever it needs a fresh token:

```csharp
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Arena.Bot.Worker;

public sealed class ArenaAuthClient(HttpClient httpClient, string email, string password)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _accessToken;
    private string? _refreshToken;
    private DateTimeOffset _expiresAtUtc;

    public async Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            // Return cached token if still valid for at least 60s
            if (_accessToken is not null && DateTimeOffset.UtcNow < _expiresAtUtc.AddSeconds(-60))
            {
                return _accessToken;
            }

            // Try refresh first if we already have a refreshToken
            if (_refreshToken is not null)
            {
                var refreshed = await TryPostAuthAsync("/refresh", new { refreshToken = _refreshToken }, ct);
                if (refreshed)
                {
                    return _accessToken;
                }
            }

            // Otherwise log in with email + password
            await LoginAsync(ct);
            return _accessToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<int> GetMyPlayerIdAsync(CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(ct)
            ?? throw new InvalidOperationException("Failed to obtain access token.");

        using var req = new HttpRequestMessage(HttpMethod.Get, "/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await httpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        var me = await resp.Content.ReadFromJsonAsync<MeResponse>(ct)
            ?? throw new InvalidOperationException("Empty /me response.");

        return me.PlayerId
            ?? throw new InvalidOperationException("Server did not return a playerId for this user.");
    }

    private async Task LoginAsync(CancellationToken ct)
    {
        var ok = await TryPostAuthAsync("/login", new { email, password }, ct);
        if (!ok)
        {
            throw new InvalidOperationException($"Login failed for {email}. Check credentials or register the user first.");
        }
    }

    private async Task<bool> TryPostAuthAsync(string path, object body, CancellationToken ct)
    {
        using var resp = await httpClient.PostAsJsonAsync(path, body, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return false;
        }

        var token = await resp.Content.ReadFromJsonAsync<TokenResponse>(ct);
        if (token is null || string.IsNullOrWhiteSpace(token.AccessToken))
        {
            return false;
        }

        _accessToken = token.AccessToken;
        _refreshToken = token.RefreshToken;
        _expiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn);
        return true;
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("tokenType")] string TokenType,
        [property: JsonPropertyName("accessToken")] string AccessToken,
        [property: JsonPropertyName("expiresIn")] int ExpiresIn,
        [property: JsonPropertyName("refreshToken")] string RefreshToken);

    private sealed record MeResponse(
        [property: JsonPropertyName("username")] string? Username,
        [property: JsonPropertyName("playerId")] int? PlayerId);
}
```

### C. Wire `AccessTokenProvider` into `src/Arena.Bot.Worker/Worker.cs`

In `Worker.ExecuteAsync`:

1. Read `ServerUrl`, `Auth:Email`, and `Auth:Password` from `IConfiguration`.
2. Create `HttpClient` + `ArenaAuthClient`, log in, and fetch `playerId` from `/me`.
3. Point `hubUrl` at `/ArenaHub` (**no** `?playerId=` query string) and pass `options.AccessTokenProvider`:

```csharp
string serverUrl = (config["ServerUrl"] ?? "http://localhost:5030").TrimEnd('/');
string email = config["Auth:Email"]
    ?? throw new InvalidOperationException("Auth:Email is required.");
string password = config["Auth:Password"]
    ?? throw new InvalidOperationException("Auth:Password is required.");

using var httpClient = new HttpClient { BaseAddress = new Uri(serverUrl) };
var authClient = new ArenaAuthClient(httpClient, email, password);

// Authenticate up front and discover the server-assigned PlayerId
int playerId = await authClient.GetMyPlayerIdAsync(stoppingToken);
string hubUrl = $"{serverUrl}/ArenaHub";

var signalRLogLevel = config.GetValue("SignalRLogLevel", LogLevel.Warning);
var connection = new HubConnectionBuilder()
    .WithUrl(hubUrl, options =>
    {
        options.AccessTokenProvider = () => authClient.GetAccessTokenAsync(stoppingToken);
    })
    .ConfigureLogging(logging =>
    {
        logging.AddConsole();
        logging.SetMinimumLevel(signalRLogLevel);
    })
    .WithAutomaticReconnect()
    .Build();
```

- **Why `AccessTokenProvider`?** SignalR invokes this delegate before `/negotiate`, on WebSocket connect, and on every automatic reconnect, keeping the bearer token fresh via `/refresh` automatically.
- **Why fetch `playerId` from `/me`?** `Worker.cs` passes `playerId` into `new EntityOrchestrator(playerId)` and filters `EntityJoined` events by `joined.PlayerId == playerId`. Reading it from `/me` guarantees the client's `playerId` matches the server's `Context.User` claim.

---

## 3. Run and Test Locally

Start the server in one terminal:

```powershell
dotnet run --project src/Arena.Server
```

Register a bot account and test the endpoints in PowerShell:

```powershell
# 1. Register user (needs upper, lower, digit, symbol, >= 8 chars)
Invoke-RestMethod -Method Post -Uri "http://localhost:5030/register" `
  -ContentType "application/json" `
  -Body '{"email":"bot1@arena.local","password":"Passw0rd!"}'

# 2. Login and capture tokens
$login = Invoke-RestMethod -Method Post -Uri "http://localhost:5030/login" `
  -ContentType "application/json" `
  -Body '{"email":"bot1@arena.local","password":"Passw0rd!"}'

$login.accessToken

# 3. Verify /me with Bearer token
Invoke-RestMethod -Method Get -Uri "http://localhost:5030/me" `
  -Headers @{ Authorization = "Bearer $($login.accessToken)" }

# 4. Refresh token test
Invoke-RestMethod -Method Post -Uri "http://localhost:5030/refresh" `
  -ContentType "application/json" `
  -Body (@{ refreshToken = $login.refreshToken } | ConvertTo-Json)
```

Then run the bot worker in another terminal:

```powershell
dotnet run --project src/Arena.Bot.Worker
```

---

## 4. Gotchas for This Repo

- **Ignore SQLite files in `.gitignore`**: `.gitignore` currently does **not** ignore `*.db`. Add these lines to `.gitignore` so `src/Arena.Server/app.db` (which stores real user accounts and password hashes) isn't committed:
  ```gitignore
  *.db
  *.db-shm
  *.db-wal
  ```
- **Middleware order**: If `/me` or `ArenaHub` returns `401` even with a valid `Authorization: Bearer ...` header, verify `app.UseAuthentication()` and `app.UseAuthorization()` appear **before** `app.MapHub<ArenaHub>("/ArenaHub")` and `app.MapControllers()` in `src/Arena.Server/Program.cs`.
- **Opaque tokens vs JWT**: `MapIdentityApi<AppUser>()` issues ASP.NET Core Data Protection bearer tokens, not JWTs—so don't try to base64-decode `accessToken` on the client. Call `/me` for user info/claims.
- **Password rules**: `Arena.Server/Program.cs` sets `RequiredLength = 8`, `RequireUniqueEmail = true`, and Identity's defaults require uppercase, lowercase, digit, and non-alphanumeric symbol (e.g., `Passw0rd!`).
- **`dotnet ef` & SDK version**: Both `Arena.Server` and `Arena.Bot.Worker` target `net10.0`. Make sure `dotnet --version` resolves to a .NET 10 SDK (or pin via `global.json`).
