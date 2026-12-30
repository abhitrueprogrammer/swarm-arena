# Desktop Performance TODO

Issues found by profiling `Arena.Desktop` controls against pre-generated `Arena.Core` + `BuiltInStrategies` combat ticks (`RenderCapability.Tier = 2`, hardware-accelerated WPF).

## Already Done

- [x] **Replace VFX `dc.PushOpacity` with pre-frozen alpha-bucketed brushes/pens**
  - Files: `src/Arena.Desktop/Controls/ArenaGridCanvas.Brushes.cs` (L38–49), `src/Arena.Desktop/Controls/ArenaGridCanvas.Effects.cs` (L199–329)
  - Impact: SW raster (300 fx) **679.6 ms → 26.0 ms/frame** (26× faster); live HW (40 fx) **1797 ms → 266 ms CPU** (6.8× less); live HW (300 fx) **33.3 ms → 16.1 ms frame gap** (~24–30 → ~60 FPS).
- [x] **Add `SequenceEqual` guard on `LeaderboardViewModel.Standings`**
  - File: `src/Arena.Desktop/ViewModel/LeaderboardViewModel.cs` (L92–95)
  - Impact (`2p × 10b`, 4 s): **6000 ms → 3359 ms CPU** (−44%), **65.7 MB → 8.0 MB** alloc (−88%). Still rebuilds whenever any kill/death/alive count changes (see below).

## Remaining (Ranked by Impact)

- [ ] **1. Stop rebuilding `LeaderboardView` `DataGrid` on every kill/death/respawn** *(highest impact, medium effort)*
  - Files: `src/Arena.Desktop/ViewModel/LeaderboardViewModel.cs` (L79–95), `src/Arena.Desktop/Views/Controls/LeaderboardView.xaml` (L76)
  - Problem: `Standings = standings;` still replaces the array whenever kills/deaths/alive change (`12.5%` of ticks in `2p × 10b`, `41%` in `5p × 10b`). Each swap tears down and recreates the `DataGrid` rows. Solo `5p × 10b` (3 s): **4000 ms CPU / 32 MB alloc / 116.6 ms max input lag** (the LINQ itself is only ~0.6 ms/tick). Even throttling to 2 Hz cut total full-window CPU **6859 → 2797 ms** (−59%), alloc **97.3 → 44.9 MB** (−54%), and input ping p95 **230.6 → 44.2 ms**, while single rebuilds still hit **117 ms**.
  - Fix: Update rows in place via an `ObservableCollection` of observable row items (or switch to a lighter `ItemsControl`/`ListView`), and optionally throttle updates to ~2–4 Hz.

- [ ] **2. Fix `EventFeedView` scrolling & batching** *(high ROI, tiny effort)*
  - Files: `src/Arena.Desktop/Views/Controls/EventFeedView.xaml` (L37–49), `src/Arena.Desktop/Views/Controls/EventFeedView.xaml.cs` (L49–61), `src/Arena.Desktop/ViewModel/EventFeedViewModel.cs` (L197–204)
  - Problem: `VirtualizingPanel.ScrollUnit="Pixel"` combined with `TextWrapping="Wrap"` causes expensive layout/scroll work. Solo 3 s CPU: **2188 ms → 562 ms** (3.9× faster) with `ScrollUnit="Item"`. Full window (`5p × 10b`): **7578 → 6859 ms CPU**, frame gap p95 **82.6 → 52.8 ms**, input ping p50 **47.3 → 26.1 ms**.
  - Fix:
    - Change `VirtualizingPanel.ScrollUnit="Pixel"` to `ScrollUnit="Item"`.
    - Coalesce `ScrollToLatest()` with a `_scrollPending` guard so bursts schedule a single `ScrollIntoView`.
    - Optionally batch `Items.RemoveAt(0)` / `Items.Add` mutations on the filtered `ListCollectionView`.

- [ ] **3. Stop `_fxTimer` from starving the dispatcher and remove redundant invalidation** *(medium impact, small effort)*
  - Files: `src/Arena.Desktop/Controls/ArenaGridCanvas.Effects.cs` (L13–16, L69), `src/Arena.Desktop/ViewModel/ArenaViewModel.cs` (L73)
  - Problem: Both `_fxTimer` (`33 ms`) and `DrainPendingTicks` run at `DispatcherPriority.Render` (higher than `Input` and `Background`). `AddEffects` also calls `InvalidateVisual()` right after `LatestSnapshot` already invalidated via `AffectsRender`. Canvas-only (300 fx): **844 ms → 172 ms CPU** (4.9× less) and max input ping **38.5 → 16.3 ms** without `_fxTimer`. Full window (`5p × 10b`, on top of LB@2Hz + `ScrollUnit="Item"`): **2797 → 2000 ms CPU** and max input ping **122.1 → 33.5 ms**.
  - Fix:
    - Lower `_fxTimer` priority from `DispatcherPriority.Render` to `Background`/`Normal` (or sync redraws to `CompositionTarget.Rendering` / tick rate).
    - Skip the extra `InvalidateVisual()` when the snapshot update already triggers `AffectsRender`.

- [ ] **4. Reduce `EntityRosterView` `PropertyChanged` churn** *(medium impact, small effort)*
  - Files: `src/Arena.Desktop/ViewModel/EntityRosterViewModel.cs` (L115–134), `src/Arena.Desktop/Models/OwnedEntityState.cs` (L56–61), `src/Arena.Desktop/Views/Controls/EntityRosterView.xaml` (L217–223)
  - Problem: With 10 owned bots, solo CPU was **1547 ms** (4 s, `2p × 10b`) / **2531 ms** (3 s, `5p × 10b`), firing **672 `PropertyChanged` events in 4 s** — **305** just from `RespawnSecondsRemaining` ticking every 50 ms even though the UI displays `0.1s` precision.
  - Fix: Round/quantize `RespawnSecondsRemaining` and `BuffSecondsRemaining` to displayed precision (`0.1s`) so `PropertyChanged` only fires when visible text changes (note: `X`/`Y`/`Health` already skip unchanged values via `[ObservableProperty]`; consider throttling roster updates slightly if still noisy).

- [ ] **5. Minor `ArenaGridCanvas` polish** *(low impact, small effort)*
  - Files: `src/Arena.Desktop/Controls/ArenaGridCanvas.Brushes.cs` (L32–33), `src/Arena.Desktop/Controls/ArenaGridCanvas.PowerUps.cs` (L36–47, L58–191)
  - Problem:
    - `DashStyles.Dash` pens on shockwave danger zones added **+1.46 ms** in SW raster for 5 zones (`2.72 → 4.18 ms`).
    - Power-up icons and buff rings allocate new `StreamGeometry` objects every `OnRender` (baseline 0-fx `OnRender` record is ~0.15 ms / 27 KB).
  - Fix: Consider solid translucent pens for shockwave zones, and cache static power-up geometries if desired.

## Notes

- Built-in bot strategies are **not** the cause of stutter (~0.72 ms/tick total for 50 bots, and `BotRunnerService` runs on a background thread via `Task.Run`).
- Re-profile after applying #1–#4 to confirm real-world improvement in `Arena.Desktop`.
