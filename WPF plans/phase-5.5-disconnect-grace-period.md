# Phase 5.5: Disconnect Grace Period & Player Cleanup (`Arena.Server` / `Arena.Core`)

Implements the 10-second rejoin window already specified in `ROADMAP.md` so brief network drops keep a player's entities alive while abandoned clients no longer stay on the board match after match.

## Files to Create/Update
- `src/Arena.Contracts/Command.cs` (add `DisconnectPlayerCommand : LifecycleCommand`)
- `src/Arena.Core/Arena.cs` (handle `DisconnectPlayerCommand` in lifecycle command switch)
- `src/Arena.Server/Services/PlayerConnectionTracker.cs` (new singleton tracking active connections & grace-period timers)
- `src/Arena.Server/Services/ArenaHub.cs` (call tracker in `OnConnectedAsync` / `OnDisconnectedAsync`)
- `src/Arena.Server/Program.cs` (register `PlayerConnectionTracker`)
- `tests/Arena.Core.Tests/` (unit test for `DisconnectPlayerCommand`)
- `tests/Arena.Server.Tests/` (optional unit tests for connection counting, reconnect cancel, and timer expiry)

## Implementation Steps

1. **`DisconnectPlayerCommand` in `src/Arena.Contracts/Command.cs` & `src/Arena.Core/Arena.cs`**
   - Add `public sealed class DisconnectPlayerCommand(int playerId) : LifecycleCommand(playerId);` (following the existing `LifecycleCommand` pattern used by `DisconnectCommand`).
   - In `ArenaObject.ProcessLifecycleCommand`, handle `DisconnectPlayerCommand`:
     - Iterate `_entities.Where(e => e.PlayerId == cmd.PlayerId).ToList()`.
     - Call the existing `RemoveEntity(entity)` for each — removes from `_entities` and `_grid` and emits `EntityRemoved(tick, entity.Id)`.
   - Because removal happens on the simulation thread, no locks are added to `Arena.Core`.

2. **`PlayerConnectionTracker` (Singleton) in `src/Arena.Server/Services/PlayerConnectionTracker.cs`**
   - Track active SignalR `ConnectionId`s per `PlayerId` (e.g., `HashSet<string>` or ref count under a short lock) so multiple clients on the same account (such as `Arena.Desktop` + `Arena.Bot.Worker`) do not trigger cleanup when only one disconnects.
   - Maintain a per-`PlayerId` `CancellationTokenSource` for any pending grace-period timer, linked to `IHostApplicationLifetime.ApplicationStopping` so timers abort cleanly on shutdown.
   - Configurable grace period defaulting to **10 seconds** (matching `ROADMAP.md`).
   - `OnConnected(int playerId, string connectionId)`:
     - Add connection for `playerId`.
     - Cancel and dispose any pending grace-period timer for `playerId`.
   - `OnDisconnected(int playerId, string connectionId)`:
     - Remove connection for `playerId`.
     - If the player still has `> 0` active connections, do nothing.
     - Otherwise, start the 10-second timer; when it completes uncancelled (and the player still has `0` active connections under the lock), write `new DisconnectPlayerCommand(playerId)` to `ChannelWriter<Command>`.
   - Guard against the race where a player reconnects right as the timer fires by re-checking active connection count under the lock immediately before enqueueing.

3. **Wire into `ArenaHub.cs` & `Program.cs`**
   - Register `PlayerConnectionTracker` as a singleton in `Program.cs` (and dispose pending CTS instances on shutdown).
   - Call `tracker.OnConnected(playerId.Value, Context.ConnectionId)` in `ArenaHub.OnConnectedAsync`.
   - Call `tracker.OnDisconnected(playerId.Value, Context.ConnectionId)` in `ArenaHub.OnDisconnectedAsync`.

4. **Client Compatibility**
   - `ArenaViewModel` already clears `SelectedEntityId` when `EntityRemoved` arrives.
   - Phase 3's `EntityRosterViewModel` already removes entities and calls `BotRunnerService.RemoveEntity(e.EntityId)` on `EntityRemoved`.
   - Reconnecting within 10 seconds preserves all owned entities and IDs; `Reconnected` reconciliation re-syncs from the first `GridSnapshot`.

5. **Unit Tests**
   - `DisconnectPlayerCommand` removes only that player's entities (leaving others untouched), clears them from `_grid`, and emits `EntityRemoved` for each.
   - `PlayerConnectionTracker`:
     - Second connection closing does not start the timer while the first remains open.
     - Reconnecting before 10s cancels removal.
     - Staying disconnected past the grace window enqueues `DisconnectPlayerCommand(playerId)` once.
     - `ApplicationStopping` cancels pending timers cleanly with no unhandled exceptions.

## Verification
- `dotnet test HeadlessArena.slnx` passes all unit tests.
- Live test: connect a client and spawn bots, disconnect for `< 10s` and reconnect — confirm entities remain intact.
- Disconnect for `> 10s` — confirm `EntityRemoved` fires for each owned entity and they no longer appear in the current or next match.
- Connect two clients on the same account, close one — confirm entities stay alive while the second client remains connected.

## Follow-up Notes
- Optionally add an explicit hub call later so intentional logout can enqueue `DisconnectPlayerCommand` immediately instead of waiting for the 10-second disconnect grace period.
