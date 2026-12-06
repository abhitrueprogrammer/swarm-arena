# Phase 0.1: `EntityOrchestrator` Hardening (`Arena.Bot.Core`)

## Files to Modify / Create
- Modify: `src/Arena.Bot.Core/EntityOrchestrator.cs`
- Create: `tests/Arena.Desktop.Tests/EntityOrchestratorTests.cs` (runs once Phase 0 creates `Arena.Desktop.Tests`)

## Tasks

1. **Remove 50 ms console spam for unassigned entities**
   - In `EntityOrchestrator.NextDecisions`, remove `Console.WriteLine($"No strategy assigned for entity {entity.Id}");` — `Manual` and `Paused` entities having no assigned strategy is a normal state, not a warning.

2. **Fix `RemoveStrategy` signature**
   - Change `public void RemoveStrategy(int entityId, IEntityStrategy strategy)` → `public bool RemoveStrategy(int entityId)` (or `void RemoveStrategy(int entityId)`); currently nothing calls it, and the `strategy` argument is unused.

3. **Make `_strategies` thread-safe**
   - Replace `private readonly Dictionary<int, IEntityStrategy> _strategies = new();` with `ConcurrentDictionary<int, IEntityStrategy>` so UI-thread strategy swaps (`AssignStrategy` / `RemoveStrategy`) cannot race with `BotRunnerService`'s background tick loop (`NextDecisions`).

4. **Add per-entity `try/catch` fault isolation**
   - Add an optional error callback without breaking `Arena.Bot.Worker` (`new EntityOrchestrator(playerId)`):
     ```csharp
     public sealed class EntityOrchestrator(
         int playerId,
         Action<int, Exception>? onStrategyError = null)
     ```
   - Wrap `strategy.Decide(entity, context)` in `try/catch (Exception ex)` inside `NextDecisions`:
     - On exception, invoke `onStrategyError?.Invoke(entity.Id, ex)` and `continue` to the next entity so one buggy strategy never aborts or freezes decisions for the rest of the swarm.

5. **Unit Tests (`tests/Arena.Desktop.Tests/EntityOrchestratorTests.cs`)**
   - Unassigned entity produces no decision and does not throw.
   - `RemoveStrategy(entityId)` stops decisions for that entity.
   - Throwing `IEntityStrategy` invokes `onStrategyError` for that entity while other assigned entities still return their decisions on the same tick.
   - Concurrent `AssignStrategy` / `RemoveStrategy` + `NextDecisions` calls do not throw `InvalidOperationException`.

## Verification
- `dotnet build HeadlessArena.slnx` succeeds (`Arena.Bot.Worker` compiles unchanged).
- `dotnet test tests/Arena.Desktop.Tests` passes `EntityOrchestratorTests`.
