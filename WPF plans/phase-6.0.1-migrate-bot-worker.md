# Phase 6.0.1: Migrate `Arena.Bot.Worker` onto `Arena.Client`

## Files to Update / Remove in `src/Arena.Bot.Worker/`
- Update `Arena.Bot.Worker.csproj` (reference `Arena.Client`)
- Update `Program.cs` & `Worker.cs`
- Remove `BotAuth.cs`

## Implementation Steps

1. **Add `Arena.Client` reference**
   ```powershell
   dotnet add src/Arena.Bot.Worker/Arena.Bot.Worker.csproj reference src/Arena.Client/Arena.Client.csproj
   ```

2. **Wire `Arena.Client` in `Program.cs` & `Worker.cs`**
   - Register `AddHttpClient<IArenaAuthService, ArenaAuthService>()` and `IArenaConnectionService` (`ArenaConnectionService`) in `Program.cs`.
   - Keep bot-specific headless auto-register-on-`401` policy inside `Worker.cs`: call `LoginAsync(serverUrl, email, password, stoppingToken)`; if `HttpRequestException` has `HttpStatusCode.Unauthorized`, call `RegisterAsync` then `LoginAsync`, then `GetMeAsync` for `playerId` and `ConnectAsync`.
   - Subscribe `IArenaConnectionService.TickReceived` into **two separate channels** (matching `Arena.Server` and `TickStateCoalescer` so slow ticks never drop events like `EntityJoined`): `Channel.CreateBounded<GridSnapshot>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true })` for the latest snapshot, and `Channel.CreateUnbounded<IReadOnlyList<Event>>(new UnboundedChannelOptions { SingleReader = true })` (or bounded `500` with `DropOldest` for a hard cap) for events drained together in the worker loop (never awaiting hub `InvokeAsync` inside SignalR's callback).
   - Subscribe `IArenaConnectionService.Closed` to call `lifetime.StopApplication()` when `!stoppingToken.IsCancellationRequested`.
   - Delete `src/Arena.Bot.Worker/BotAuth.cs`:
     ```powershell
     Remove-Item src/Arena.Bot.Worker/BotAuth.cs
     ```

## Verification
- `dotnet build HeadlessArena.slnx` succeeds with 0 errors.
- Smoke-test `Arena.Bot.Worker` against running Redis + `Arena.Server`: auto-registers/logs in, resolves `PlayerId` via `/me`, connects to `/ArenaHub`, spawns 10 entities, and executes ticks cleanly via `Arena.Client`.
