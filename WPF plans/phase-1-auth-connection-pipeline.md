# Phase 1: Minimal Auth, SignalR Connection & State Pipeline

## Files to Create in `src/Arena.Client/`
- `Models/ConnectionState.cs`: `enum ConnectionState { Disconnected, Authenticating, Connecting, Connected, Reconnecting }`
- `Models/AuthSession.cs`: `sealed record AuthSession(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAtUtc)`
- `Services/IArenaAuthService.cs` & `Services/ArenaAuthService.cs`
- `Services/IArenaConnectionService.cs` & `Services/ArenaConnectionService.cs`

## Files to Create / Update in `src/Arena.Desktop/`
- Create `Services/TickStateCoalescer.cs`
- Update `App.xaml.cs`: register `ArenaAuthService` (`AddHttpClient<IArenaAuthService, ArenaAuthService>()`), `IArenaConnectionService` (`ArenaConnectionService`), and `TickStateCoalescer` in DI.

## Implementation Steps

1. **`ArenaAuthService` in `src/Arena.Client/` (typed `HttpClient`)**
   - Store active `_serverUrl` and `_session` (`AuthSession`) in memory only; **never** store plaintext password.
   - Methods for Phase 1 (token `/refresh` rotation and `ValidationProblemDetails` formatting are deferred to Phase 5):
     - `Task<bool> PingAsync(string serverUrl, CancellationToken ct)` → `GET {serverUrl}/ping` expecting `"pong"`.
     - `Task RegisterAsync(string serverUrl, string email, string password, CancellationToken ct)` → `POST {serverUrl}/register` (surface response status/body on failure, including `HttpRequestException` with `StatusCode`).
     - `Task<AuthSession> LoginAsync(string serverUrl, string email, string password, CancellationToken ct)` → `POST {serverUrl}/login` returning `accessToken`, `refreshToken`, `expiresIn`. Store active `serverUrl` and tokens in memory only.
     - `Task<string?> GetAccessTokenAsync(CancellationToken ct)` → returns cached token (upgraded with `/refresh` check in Phase 5).
     - `Task<(string Username, int PlayerId)> GetMeAsync(CancellationToken ct)` → `GET {serverUrl}/me` with `Bearer` token; parse `{ username, playerId }` (`playerId > 0`).
     - `void Logout()` → clear cached tokens, active `serverUrl`, and session state.

2. **`ArenaConnectionService` in `src/Arena.Client/` (SignalR `/ArenaHub`)**
   - Expose `ConnectionState State`, `event Action<ConnectionState>? StateChanged`, `event Action<Exception?>? Closed`, `event Action<GridSnapshot, IReadOnlyList<Event>>? TickReceived`, `event Action<LeaderboardEntry[]>? LeaderboardReceived`, and `event Action<string>? MessageReceived`.
   - `ConnectAsync(string serverUrl, CancellationToken ct)` builds `HubConnection` with `.WithUrl($"{serverUrl.TrimEnd('/')}/ArenaHub", o => o.AccessTokenProvider = () => auth.GetAccessTokenAsync(CancellationToken.None))` and `.WithAutomaticReconnect([TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)])`.
   - Use default `System.Text.Json` hub protocol (matches `Arena.Server` `AddSignalR()`, required for `[JsonPolymorphic]` `Event` deserialization).
   - Register handlers matching `IArenaClient`:
     - `On<GridSnapshot, IReadOnlyList<Event>>("OnTick", ...)` → synchronously invoke `TickReceived?.Invoke(grid, events)` and return `Task.CompletedTask` immediately (never await hub invocations inside the callback).
     - `On<LeaderboardEntry[]>("OnLeaderboard", ...)` → invoke `LeaderboardReceived`.
     - `On<string>("ReceiveMessage", ...)` → invoke `MessageReceived`.
   - Subscribe `Reconnecting`, `Reconnected`, `Closed` to update `ConnectionState` and raise `StateChanged` / `Closed` so Desktop updates its badge and `Arena.Bot.Worker` can exit on unexpected disconnect.
   - Expose server hub methods matching `ArenaHub` plus disconnect: `SpawnEntityAsync(CancellationToken ct = default)`, `MoveAsync(int entityId, Direction, CancellationToken ct = default)`, `AttackAsync(int entityId, Direction, CancellationToken ct = default)`, `SkipAsync(int entityId, CancellationToken ct = default)`, and `DisconnectAsync(CancellationToken ct = default)`.

3. **`TickStateCoalescer` in `src/Arena.Desktop/`**
   - Hold latest `GridSnapshot?` and bounded pending `List<Event>` (max 500 events if UI stalls) under a short `lock`.
   - `Publish(GridSnapshot grid, IReadOnlyList<Event> events)` overwrites latest snapshot, appends events (dropping oldest if over cap), and returns whether a UI drain is already scheduled (`Interlocked.Exchange(ref _drainScheduled, 1) == 0`).
   - `TryConsume(out GridSnapshot? grid, out IReadOnlyList<Event> events)` atomically resets `_drainScheduled = 0`, takes the latest snapshot and drains accumulated events.

4. **Unit Tests**
   - `tests/Arena.Client.Tests/ArenaAuthServiceTests.cs` (mocked `HttpMessageHandler`): `/ping`, `/register`, `/login`, `/me` parsing, error status handling, `Logout` clearing tokens.
   - `tests/Arena.Desktop.Tests/TickStateCoalescerTests.cs`: multiple rapid `Publish` calls coalesce to latest `GridSnapshot` while preserving all `Event`s in order.

## Verification
- `dotnet test HeadlessArena.slnx` passes `Arena.Core.Tests`, `Arena.Client.Tests`, and `Arena.Desktop.Tests`.
- Smoke-test against running Redis + `Arena.Server`: `/ping` returns true, `/register` + `/login` + `/me` returns valid `PlayerId`, and SignalR `OnTick` stream receives deserialized `GridSnapshot` + `Event` objects.
