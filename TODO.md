# Auth Setup TODO (`HeadlessArena`)

All server-side Identity, `AppUserManager`, `PlayerId`, `/me`, and `[Authorize]` on `ArenaHub` are done. Only the bot client and `.gitignore` remain.

---

## Checklist

1. [ ] Add `src/Arena.Bot.Worker/BotAuth.cs`
2. [ ] Wire `BotAuth` + `AccessTokenProvider` in `src/Arena.Bot.Worker/Worker.cs`
3. [ ] Add `*.db` files to `.gitignore`

---

## 1. Bot Client (`src/Arena.Bot.Worker`)

SignalR's `AccessTokenProvider` handles `Authorization: Bearer <token>` on connect and every automatic reconnect. Since the worker already has `email` and `password` in config, it doesn't need `/refresh`—just re-login when the cached token is close to expiring (and auto-register on `401`).

### A. Add `src/Arena.Bot.Worker/BotAuth.cs`

```csharp
using System.Net;
using System.Net.Http.Json;

namespace Arena.Bot.Worker;

public sealed class BotAuth(HttpClient http, string email, string password)
{
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string?> GetTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _expiresAt.AddSeconds(-60))
            return _token;

        var resp = await http.PostAsJsonAsync("/login", new { email, password }, ct);
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            (await http.PostAsJsonAsync("/register", new { email, password }, ct)).EnsureSuccessStatusCode();
            resp = await http.PostAsJsonAsync("/login", new { email, password }, ct);
        }

        resp.EnsureSuccessStatusCode();
        var auth = (await resp.Content.ReadFromJsonAsync<LoginResponse>(ct))!;
        _token = auth.AccessToken;
        _expiresAt = DateTimeOffset.UtcNow.AddSeconds(auth.ExpiresIn);
        return _token;
    }

    public async Task<int> GetPlayerIdAsync(CancellationToken ct)
    {
        http.DefaultRequestHeaders.Authorization = new("Bearer", await GetTokenAsync(ct));
        return (await http.GetFromJsonAsync<MeResponse>("/me", ct))!.PlayerId;
    }

    private sealed record LoginResponse(string AccessToken, int ExpiresIn);
    private sealed record MeResponse(int PlayerId);
}
```

### B. Wire `BotAuth` into `src/Arena.Bot.Worker/Worker.cs`

Replace the `?playerId=` setup in `Worker.ExecuteAsync` with:

```csharp
string serverUrl = (config["ServerUrl"] ?? "http://localhost:5030").TrimEnd('/');
string hubUrl = $"{serverUrl}/ArenaHub";
string email = config["Auth:Email"] ?? "bot1@arena.local";
string password = config["Auth:Password"] ?? "Passw0rd!";

using var http = new HttpClient { BaseAddress = new Uri(serverUrl) };
var auth = new BotAuth(http, email, password);
int playerId = await auth.GetPlayerIdAsync(stoppingToken);

var signalRLogLevel = config.GetValue("SignalRLogLevel", LogLevel.Warning);
var connection = new HubConnectionBuilder()
    .WithUrl(hubUrl, o => o.AccessTokenProvider = () => auth.GetTokenAsync(stoppingToken))
    .ConfigureLogging(logging =>
    {
        logging.AddConsole();
        logging.SetMinimumLevel(signalRLogLevel);
    })
    .WithAutomaticReconnect()
    .Build();
```

### Bot credentials for multiple bots
Pass via CLI args (or `dotnet user-secrets set "Auth:Password" "..." --project src/Arena.Bot.Worker`):

```powershell
dotnet run --project src/Arena.Bot.Worker -- --Auth:Email=bot1@arena.local --Auth:Password=Passw0rd!
dotnet run --project src/Arena.Bot.Worker -- --Auth:Email=bot2@arena.local --Auth:Password=Passw0rd!
```

---

## 2. Ignore SQLite DB in `.gitignore`

Add to `.gitignore` so `src/Arena.Server/app.db` isn't committed:

```gitignore
*.db
*.db-shm
*.db-wal
```

---

## 3. Quick Smoke Test

```powershell
# Terminal 1
dotnet run --project src/Arena.Server

# Terminal 2 (auto-registers if needed, logs in, fetches /me, connects to /ArenaHub)
dotnet run --project src/Arena.Bot.Worker
```

---

## Gotchas

- **Existing users with `PlayerId = 0`**: If any accounts were registered before `AddUserManager<AppUserManager>()` was added, `ArenaHub.GetPlayerId()` rejects `<= 0`—delete `src/Arena.Server/app.db` and rerun `dotnet ef database update --project src/Arena.Server`.
- **Password rules**: Minimum 8 chars with upper, lower, digit, and symbol (e.g. `Passw0rd!`).
- **Opaque tokens**: `MapIdentityApi<AppUser>()` issues opaque Data Protection tokens, not JWTs—use `/me` to inspect `playerId`.
- **Browser clients later**: Browsers can't set `Authorization` headers on `WebSocket`, so if you add a web client later, hook `BearerTokenEvents.OnMessageReceived` for `/ArenaHub` to read `?access_token=`.
