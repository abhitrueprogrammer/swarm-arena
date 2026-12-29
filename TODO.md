# Transient Visual Effects (FX) TODO (`Arena.Desktop`)

Fading combat, cast, death, and spawn effects on `ArenaGridCanvas`, driven by drained tick events in `ArenaViewModel`.

**Render order inside `ArenaGridCanvas.OnRender` (after `ShockwaveCore` loop):**
1. Area pass: `SpawnPulse`, `RespawnPulse`, `Sweep`, `Blast`, `HitFlash`, `DeathBurst`
2. Line/beam pass: `LanceBeam`, `ShieldReflect`, `StrikeLine`

---

## Stage 1: Build & Wire FX in `ArenaViewModel`

- [ ] In [ArenaViewModel.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/ViewModel/ArenaViewModel.cs):
  - Add events:
    ```csharp
    public event Action<IReadOnlyList<TransientVisualEffect>>? EffectsSpawned;
    public event Action? EffectsCleared;
    ```
  - Add `partial void OnShowEffectsChanged(bool value)` — if `!value`, invoke `EffectsCleared?.Invoke()`.
  - In `ClearTrackedEntities()` ([ArenaViewModel.cs:101](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/ViewModel/ArenaViewModel.cs#L101)): invoke `EffectsCleared?.Invoke()` so logout clears stale FX.
  - In `DrainPendingTicks()` ([ArenaViewModel.cs:106](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/ViewModel/ArenaViewModel.cs#L106)):
    - If `ShowEffects && events.Count > 0`, call `BuildEffects(events, DateTime.UtcNow)`.
    - If `effects.Count > 0`, invoke `EffectsSpawned?.Invoke(effects)`.
  - **Do not clear on `MatchEnded` or `MatchStarted`:** `ArenaWorker` ticks continuously at 50 ms with no inter-match pause, so clearing on either wipes out the final kill's `1200 ms` `DeathBurst` after 50–100 ms. Let active FX fade out naturally; clear only on logout and `ShowEffects = false`.
  - Add `internal static List<TransientVisualEffect> BuildEffects(IReadOnlyList<Event> events, DateTime nowUtc)` (return empty fast when `events.Count == 0`):
    - `PiercingLanceFired` → `LanceBeam` `(OriginX, OriginY)` → `(EndX, EndY)` (`350 ms`) — emit even on 0 hits.
    - `WhirlwindSwung` → `Sweep` `(X, Y)`, `Radius = 1` (`300 ms`) — emit even on 0 hits.
    - `ShockwaveDetonated` → `Blast` `(X, Y)`, `Radius = ev.Radius` (`450 ms`) — emit even on 0 hits.
    - `EntityHitEvent` *(route on `ev.Source`, never snapshot `Buff`)*:
      - `Melee` → `HitFlash` at `(VictimX, VictimY)` (`250 ms`), plus `StrikeLine` at `(VictimX, VictimY)` with target `(AttackerX, AttackerY)` (`250 ms`).
      - `Reflect` → `ShieldReflect` at `(AttackerX, AttackerY)` (shield owner) with target `(VictimX, VictimY)` (original attacker) (`300 ms`).
      - `Whirlwind`, `PiercingLance`, `Shockwave` → `HitFlash` at `(VictimX, VictimY)` only (`250 ms`).
    - `EntityDeathEvent` → `DeathBurst` at `(VictimX, VictimY)` (`1200 ms`).
    - `EntityJoined` → `SpawnPulse` at `((int)ev.X, (int)ev.Y)` (`400 ms`).
    - `EntityRespawned` → `RespawnPulse` at `((int)ev.X, (int)ev.Y)` (`400 ms`).

- [ ] Verify: `dotnet build src\Arena.Desktop\Arena.Desktop.csproj` and existing `ArenaViewModelTests` passes untouched.

---

## Stage 2: Render & Animate in `ArenaGridCanvas` + `MainWindow`

- [ ] **Update [ArenaGridCanvas.Brushes.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/Controls/ArenaGridCanvas.Brushes.cs)** (all frozen, zero per-frame allocations):
  - Reuse existing: `_whirlwindRingPen` (line 29) for `Sweep`, `_reflectShieldPen` (line 28) for `RespawnPulse`.
  - Add:
    - `_fxHitFillBrush = MakeBrush(Color.FromArgb(0x73, 0xEF, 0x44, 0x44))` *(~45% alpha red so victim + health bar stay visible)*
    - `_fxStrikePen = MakePen(_healthLowBrush, 2.0)` *(reused for both `StrikeLine` and `DeathBurst`)*
    - `_fxJoinPen = MakePen(_healthHighBrush, 2.0)`
    - `_fxLanceGlowPen = MakePen(Color.FromArgb(0x66, 0xA8, 0x55, 0xF7), 8.0)`
    - `_fxLanceCorePen = MakePen(Color.FromRgb(0xE9, 0xD5, 0xFF), 2.5)`
    - `_fxSweepFillBrush = MakeBrush(Color.FromArgb(0x33, 0xF9, 0x73, 0x16))`
    - `_fxBlastFillBrush = MakeBrush(Color.FromArgb(0x33, 0xEF, 0x44, 0x44))`
    - `_fxBlastPen = MakePen(_shockwaveBrush, 2.5)`
    - `_fxReflectPen = MakePen(ReflectShieldBrush, 2.5)`

- [ ] **Create `src/Arena.Desktop/Controls/ArenaGridCanvas.Effects.cs`**:
  - `public const int MaxActiveEffects = 300;`
  - `_activeEffects` list + `_fxTimer` (`DispatcherTimer`, `33 ms` interval, `DispatcherPriority.Render`), running **only** while `_activeEffects.Count > 0 && IsLoaded`.
  - `AddEffects(IReadOnlyList<TransientVisualEffect> effects)` — no-op if empty; call `PruneExpiredAndCap`, append, trim oldest past `MaxActiveEffects`, ensure `_fxTimer.Start()`, `InvalidateVisual()`.
  - `ClearEffects()` — clear list, stop timer, `InvalidateVisual()`.
  - `internal static void PruneExpiredAndCap(List<TransientVisualEffect> effects, DateTime nowUtc, int maxCount = MaxActiveEffects)` — **prune expired first**, then trim oldest overflow.
  - `internal static double ComputeProgress(TransientVisualEffect fx, DateTime nowUtc)` — `Math.Clamp((nowUtc - fx.CreatedUtc).TotalMilliseconds / fx.DurationMs, 0, 1)`.
  - Timer tick: prune expired, stop timer if empty, `InvalidateVisual()`.
  - `Unloaded` stops `_fxTimer`; `Loaded` restarts it if `_activeEffects.Count > 0`.
  - `DrawEffects(DrawingContext dc, DateTime nowUtc)`:
    - Prune expired first; fade each item with `dc.PushOpacity(alpha)` / `dc.Pop()` (`alpha = 1.0 - progress`).
    - Area pass:
      - `SpawnPulse` / `RespawnPulse`: expanding ellipse (`0.25 → 0.95 * tile`) with `_fxJoinPen` (green) or `_reflectShieldPen` (cyan).
      - `Sweep`: 3×3 `_fxSweepFillBrush` + expanding ellipse (`0.5 → 1.6 * tile`) with `_whirlwindRingPen`.
      - `Blast`: `(2r+1)×(2r+1)` `_fxBlastFillBrush` + `_fxBlastPen` + expanding ring (`0.3 → (r + 0.6) * tile`).
      - `HitFlash`: `TileRect(fx.X, fx.Y, inset)` filled with `_fxHitFillBrush`.
      - `DeathBurst`: expanding ring (`0.2 → 1.1 * tile`) + `X` inside `TileRect(fx.X, fx.Y)` with `_fxStrikePen`.
    - Line/beam pass:
      - `LanceBeam`: `_fxLanceGlowPen` + `_fxLanceCorePen` between tile centers.
      - `ShieldReflect`: shield circle at `(X, Y)` + line to `(TargetX, TargetY)` with `_fxReflectPen` (skip line if same tile).
      - `StrikeLine`: line from `(TargetX, TargetY)` → `(X, Y)` with `_fxStrikePen`.

- [ ] **Update [ArenaGridCanvas.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/Controls/ArenaGridCanvas.cs)**: call `DrawEffects(dc, DateTime.UtcNow);` right after the `ShockwaveCore` loop (around line 153).

- [ ] **Update [MainWindow.xaml](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/MainWindow.xaml#L183) & [MainWindow.xaml.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/MainWindow.xaml.cs)**:
  - Add `x:Name="ArenaCanvas"` on `<controls:ArenaGridCanvas>`.
  - In `MainWindow` constructor (both are singletons — no `Closed` unsubscribe needed):
    ```csharp
    _viewModel.Arena.EffectsSpawned += ArenaCanvas.AddEffects;
    _viewModel.Arena.EffectsCleared += ArenaCanvas.ClearEffects;
    ```

- [ ] Verify: `dotnet build src\Arena.Desktop\Arena.Desktop.csproj`

---

## Stage 3: Unit Tests (`tests/Arena.Desktop.Tests/VisualEffectTests.cs`)

- [ ] Cast events (`PiercingLanceFired`, `WhirlwindSwung`, `ShockwaveDetonated`) emit once on 0 hits.
- [ ] `EntityHitEvent` routing:
  - `Melee` → `HitFlash` at `(VictimX, VictimY)` + `StrikeLine` to `(AttackerX, AttackerY)`.
  - `Reflect` → `ShieldReflect` anchored at `(AttackerX, AttackerY)` targeting `(VictimX, VictimY)` (including long-range reflects).
  - `Whirlwind`, `PiercingLance`, `Shockwave` → `HitFlash` at `(VictimX, VictimY)` only.
- [ ] `EntityDeathEvent` → `DeathBurst` at `(VictimX, VictimY)`.
- [ ] `EntityJoined` emits `SpawnPulse` and `EntityRespawned` emits `RespawnPulse`.
- [ ] `PruneExpiredAndCap` prunes expired before trimming oldest past `300`.
- [ ] `ComputeProgress` clamps to `[0, 1]`.
- [ ] `ArenaViewModel`: `ShowEffects = false` skips `EffectsSpawned` and raises `EffectsCleared`; `ClearTrackedEntities()` raises `EffectsCleared`; `MatchEnded` does **not** clear active effects.
- [ ] Run: `dotnet test tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj`

---

## Stage 4: Manual Verification

- [ ] Melee hit flashes victim transparently red (bot + health bar still readable) with short strike line (~250 ms).
- [ ] Whirlwind, Piercing Lance, and Shockwave shapes draw even on 0 hits; hits flash red without extra strike lines.
- [ ] Reflect Shield draws cyan flash + line back to attacker (including long-range `PiercingLance` reflects).
- [ ] Deaths show lingering red ring + `X` (~1.2 s) on the exact death tile (even if victim moved and died on the same tick).
- [ ] Joins pulse green, respawns pulse cyan (~400 ms).
- [ ] Final kill fades out at match end; logout clears live effects immediately.
- [ ] Minimize/restore during heavy brawl: flat memory, cap at 300, no stutter.
