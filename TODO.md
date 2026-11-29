# Auth Setup Guide (`HeadlessArena`)

This guide documents what is left to finish wiring ASP.NET Core Identity token authentication between **`Arena.Server`** and **`Arena.Bot.Worker`** (and other SignalR/HTTP clients).

---

## Current State in This Repo

The core server-side Identity and `PlayerId` plumbing is already in place:

- **`src/Arena.Server/db/Data.cs`**: defines `AppUser : IdentityUser` with a unique `int PlayerId` and `AppDbContext : IdentityDbContext<AppUser>`.
- **`src/Arena.Server/Migrations/`**: includes `InitialIdentity` and `AddPlayerId`.
- **`src/Arena.Server/Services/AppUserClaimsPrincipalFactory.cs`**: embeds the `"player_id"` claim into bearer tokens on `/login` and `/refresh`.
- **`src/Arena.Server/Services/AppUserManager.cs`**: assigns sequential `PlayerId` values (`max + 1`) in `CreateAsync` under a lock.
- **`src/Arena.Server/Program.cs`**: registers `AppDbContext`, `AppUserClaimsPrincipalFactory`, `AddIdentityApiEndpoints<AppUser>`, runs `UseAuthentication()` and `UseAuthorization()` before endpoints/hubs, and maps `MapIdentityApi<AppUser>()` + `/me` (returning `{ username, playerId }`).
- **`src/Arena.Server/Services/ArenaHub.cs`**: decorated with `[Authorize]` and reads `playerId` from the `"player_id"` claim on `Context.User`.

What is **not** wired up yet:

1. **Register `AppUserManager` & update DB (`src/Arena.Server`)**: `AppUserManager` is not registered in `Program.cs` yet, so `POST /register` still uses the default `UserManager<AppUser>` (leaving `PlayerId = 0`).
2. **Client login & bearer token flow (`src/Arena.Bot.Worker`)**: the bot worker still connects with `?playerId={playerId}` instead of logging in, reading `/me`, and passing an `AccessTokenProvider`.
3. **`.gitignore`**: SQLite database files (`*.db`, `*.db-shm`, `*.db-wal`) are not ignored yet.

---

## 1. Remaining Server Setup (`src/Arena.Server`)

### A. Register `AppUserManager` in `src/Arena.Server/Program.cs`

Chain `.AddUserManager<AppUserManager>()` onto the Identity builder so `MapIdentityApi<AppUser>()`'s `/register` endpoint assigns `PlayerId`:

```csharp
builder.Services
    .AddIdentityApiEndpoints<AppUser>(opt =>
    {
        opt.Password.RequiredLength = 8;
        opt.User.RequireUniqueEmail = true;
        opt.Lockout.MaxFailedAccessAttempts = 5;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddUserManager<AppUserManager>();
```

### B. Apply the `AddPlayerId` migration to SQLite

The `AddPlayerId` migration file already exists—apply it to `src/Arena.Server/app.db` if you haven't already:

```powershell
# One-time global tool install (if not already installed)
dotnet tool install --global dotnet-ef

# From repo root (d:\git\sexy_sexy_arena)
dotnet ef database update --project src/Arena.Server
```

*(Optional for local dev)*: To auto-apply migrations on server startup, add this right after `var app = builder.Build();` in `src/Arena.Server/Program.cs`:

```csharp
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}
```

*(Note for future browser clients)*: `AddIdentityApiEndpoints` uses ASP.NET Core's **opaque** Bearer Token handler (`IdentityConstants.BearerScheme`). .NET SignalR clients send `Authorization: Bearer <accessToken>` automatically, whereas browser `WebSocket` APIs cannot set custom headers and send `?access_token=...` instead. If you add a browser client later, configure `BearerTokenEvents.OnMessageReceived` for `/ArenaHub` to copy `Request.Query["access_token"]` into `context.Token`.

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

Store the password **outside git** using User Secrets (`src/Arena.Bot.Worker/Arena.Bot.Worker.csproj` already has `<UserSecretsId>` configured):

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

- **Ignore SQLite files in `.gitignore`**: `.gitignore` currently does **not** ignore `*.db`. Add these lines to `.gitignore` so `src/Arena.Server/app.db` (which stores user accounts and password hashes) isn't committed:
  ```gitignore
  *.db
  *.db-shm
  *.db-wal
  ```
- **Existing users with `PlayerId = 0`**: If any accounts were registered before `AddUserManager<AppUserManager>()` was wired up, they'll have `PlayerId = 0`—either delete/recreate `app.db` or update their `PlayerId` to a positive integer (`ArenaHub.GetPlayerId()` rejects `<= 0`).
- **Opaque tokens vs JWT**: `MapIdentityApi<AppUser>()` issues ASP.NET Core Data Protection bearer tokens, not JWTs—so don't try to base64-decode `accessToken` on the client. Call `/me` for user info/claims.
- **Password rules**: `src/Arena.Server/Program.cs` sets `RequiredLength = 8`, `RequireUniqueEmail = true`, and Identity's defaults require uppercase, lowercase, digit, and non-alphanumeric symbol (e.g., `Passw0rd!`).
- **`dotnet ef` & SDK version**: Both `Arena.Server` and `Arena.Bot.Worker` target `net10.0`. Make sure `dotnet --version` resolves to a .NET 10 SDK (or pin via `global.json`).
