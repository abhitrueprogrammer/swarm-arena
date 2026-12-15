# Phase 1: Minimal Auth, SignalR Connection & State Pipeline

## Files to Create in `src/Arena.Client/`
- `Models/ConnectionState.cs`: `enum ConnectionState { Disconnected, Authenticating, Connecting, Connected, Reconnecting }`
- `Models/AuthSession.cs`: `sealed record AuthSession(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAtUtc)`
- `Services/IArenaAuthService.cs` & `Services/ArenaAuthService.cs`
- `Services/IArenaConnectionService.cs` & `Services/ArenaConnectionService.cs`

## Files to Create / Update in `src/Arena.Desktop/`
- Create `Services/TickStateCoalescer.cs`
- Update `App.xaml.cs`: register `IArenaAuthService` (`ArenaAuthService` via `IHttpClientFactory` as a singleton so `_session` is shared), `IArenaConnectionService` (`ArenaConnectionService`), and `TickStateCoalescer` in DI.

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
   - Hold latest `GridSnapshot?` (immutable via `GridSnapshot` / `EntitySnapshot`), bounded pending `List<Event>` (max 500 events if UI stalls), `int _droppedEvents`, and `bool _drainScheduled` under a single short `lock`.
   - `bool Publish(GridSnapshot grid, IReadOnlyList<Event> events)` overwrites the latest snapshot, appends events (dropping oldest if over the 500-event cap and incrementing `_droppedEvents` by the number dropped), and under the same `lock` checks/sets `_drainScheduled = true`, returning `true` only if no drain is currently scheduled (`false` if already scheduled).
   - `bool TryConsume(out GridSnapshot? grid, out IReadOnlyList<Event> events, out int droppedEvents)` **always** resets `_drainScheduled = false` under the `lock` (even when nothing is pending and it returns `false`). It takes and clears `_latestSnapshot`, resets `_droppedEvents`, swaps `_pendingEvents` with a fresh empty `List<Event>` (or returns `Array.Empty<Event>()` when empty without mutating/sharing the internal list across threads), and returns whether there was a snapshot, events, or dropped count to process.
   - `void ResetDrainFlag()` resets `_drainScheduled = false` under the `lock` so callers that receive `true` from `Publish` can clear the flag if scheduling the UI callback throws or `DispatcherOperation.Aborted` fires.

4. **DI Wiring in `src/Arena.Desktop/App.xaml.cs`**
   - In `ConfigureServices(IServiceCollection services)` (alongside `services.AddSingleton<MainWindow>()`):
     - Call `services.AddLogging();` (satisfies `ILogger<ArenaAuthService>` and `ILogger<ArenaConnectionService>`).
     - Register a named `HttpClient` and `IArenaAuthService` as a **Singleton** (do **not** use `AddHttpClient<IArenaAuthService, ArenaAuthService>()` directly, because typed clients default to `Transient` and would give `ArenaConnectionService` and ViewModels separate `_session` instances):
       ```csharp
       services.AddHttpClient("ArenaAuth");
       services.AddSingleton<IArenaAuthService>(sp => new ArenaAuthService(
           sp.GetRequiredService<IHttpClientFactory>().CreateClient("ArenaAuth"),
           sp.GetRequiredService<ILogger<ArenaAuthService>>()));
       ```
     - Register `services.AddSingleton<IArenaConnectionService, ArenaConnectionService>();`.
     - Register `services.AddSingleton<TickStateCoalescer>();`.
   - Note: `App.OnExit` already calls `await _serviceProvider.DisposeAsync()`, which disposes `ArenaConnectionService` (`IAsyncDisposable`) on shutdown.

5. **Unit Tests**
   - `tests/Arena.Client.Tests/ArenaAuthServiceTests.cs` (mocked `HttpMessageHandler`): `/ping`, `/register`, `/login`, `/me` parsing, error status handling, `Logout` clearing tokens.
   - `tests/Arena.Desktop.Tests/TickStateCoalescerTests.cs`: multiple rapid `Publish` calls coalesce to latest `GridSnapshot` while preserving all `Event`s in order; list handoff isolates consumed list from subsequent `Publish`; overflow above 500 drops oldest and reports `droppedEvents`; `TryConsume` on empty state resets `_drainScheduled` when returning `false`; `ResetDrainFlag()` unblocks future scheduling.

## Verification
- `dotnet test HeadlessArena.slnx` passes `Arena.Core.Tests`, `Arena.Client.Tests`, and `Arena.Desktop.Tests`.
- Smoke-test against running Redis + `Arena.Server`: `/ping` returns true, `/register` + `/login` + `/me` returns valid `PlayerId`, and SignalR `OnTick` stream receives deserialized `GridSnapshot` + `Event` objects.
