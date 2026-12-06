# Phase 1: Minimal Auth, SignalR Connection & State Pipeline

## Files to Create in `src/Arena.Desktop/`
- `Models/ConnectionState.cs`: `enum ConnectionState { Disconnected, Authenticating, Connecting, Connected, Reconnecting }`
- `Services/IArenaAuthService.cs` & `Services/ArenaAuthService.cs`
- `Services/IArenaConnectionService.cs` & `Services/ArenaConnectionService.cs`
- `Services/TickStateCoalescer.cs`

## Implementation Steps

1. **`ArenaAuthService` (typed `HttpClient`)**
   - Methods for Phase 1 (token `/refresh` rotation and `ValidationProblemDetails` formatting are deferred to Phase 5):
     - `Task<bool> PingAsync(string serverUrl, CancellationToken ct)` → `GET /ping` expecting `"pong"`.
     - `Task RegisterAsync(string serverUrl, string email, string password, CancellationToken ct)` → `POST /register` (surface response status/body on failure).
     - `Task<AuthSession> LoginAsync(string serverUrl, string email, string password, CancellationToken ct)` → `POST /login` returning `accessToken`, `refreshToken`, `expiresIn`. Store tokens in memory only; **do not** store plaintext password.
     - `Task<string?> GetAccessTokenAsync(CancellationToken ct)` → returns cached token (upgraded with `/refresh` check in Phase 5).
     - `Task<(string Username, int PlayerId)> GetMeAsync(CancellationToken ct)` → `GET /me` with `Bearer` token; parse `{ username, playerId }` (`playerId > 0`).
     - `void Logout()` → clear cached tokens and session state.

2. **`ArenaConnectionService` (SignalR `/ArenaHub`)**
   - Build `HubConnection` with `.WithUrl($"{serverUrl}/ArenaHub", o => o.AccessTokenProvider = () => auth.GetAccessTokenAsync(CancellationToken.None))` and `.WithAutomaticReconnect([TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)])`.
   - Use default `System.Text.Json` hub protocol (matches `Arena.Server` `AddSignalR()`, required for `[JsonPolymorphic]` `Event` deserialization).
   - Register handlers matching `IArenaClient`:
     - `On<GridSnapshot, IReadOnlyList<Event>>("OnTick", ...)` → synchronously push to `TickStateCoalescer.Publish(grid, events)` (and forward to `TickReceived` event/hook for Phase 3 `BotRunnerService`) and return `Task.CompletedTask` immediately.
     - `On<LeaderboardEntry[]>("OnLeaderboard", ...)`
     - `On<string>("ReceiveMessage", ...)`
   - Subscribe `Reconnecting`, `Reconnected`, `Closed` to update `ConnectionState`.
   - Expose server hub methods matching `ArenaHub`: `SpawnEntityAsync()`, `MoveAsync(int entityId, Direction)`, `AttackAsync(int entityId, Direction)`, `SkipAsync(int entityId)`.

3. **`TickStateCoalescer`**
   - Hold latest `GridSnapshot?` and bounded pending `List<Event>` (max 500 events if UI stalls) under a short `lock`.
   - `Publish(GridSnapshot grid, IReadOnlyList<Event> events)` overwrites latest snapshot, appends events (dropping oldest if over cap), and returns whether a UI drain is already scheduled (`Interlocked.Exchange(ref _drainScheduled, 1) == 0`).
   - `TryConsume(out GridSnapshot? grid, out IReadOnlyList<Event> events)` atomically resets `_drainScheduled = 0`, takes the latest snapshot and drains accumulated events.

4. **Unit Tests in `tests/Arena.Desktop.Tests/`**
   - `ArenaAuthServiceTests` (mocked `HttpMessageHandler`): `/ping`, `/register`, `/login`, `/me` parsing, error status handling.
   - `TickStateCoalescerTests`: multiple rapid `Publish` calls coalesce to latest `GridSnapshot` while preserving all `Event`s in order.

## Verification
- `dotnet test tests/Arena.Desktop.Tests` passes all unit tests.
- Smoke-test against running Redis + `Arena.Server`: `/ping` returns true, `/register` + `/login` + `/me` returns valid `PlayerId`, and SignalR `OnTick` stream receives deserialized `GridSnapshot` + `Event` objects.
