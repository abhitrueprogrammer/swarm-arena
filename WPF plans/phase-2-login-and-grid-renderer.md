# Phase 2: Login Flow & Live 32x32 Grid Renderer

## Files to Create/Update in `src/Arena.Desktop/`
- `ViewModels/LoginViewModel.cs` & `Views/LoginDialog.xaml` / `.cs`
- `ViewModels/ArenaViewModel.cs`
- `ViewModels/MainViewModel.cs` & `MainWindow.xaml` / `.cs`
- `Controls/ArenaGridCanvas.cs`

## Implementation Steps

1. **`LoginViewModel` + `LoginDialog.xaml`**
   - Fields: `ServerUrl` (default `http://localhost:5030`, trimmed), `Email`, `Password` (passed securely from `PasswordBox` at submit time, never stored in ViewModel property long-term), `IsRegisterMode` toggle, `PingStatus` (`Unknown | Reachable | Unreachable`), `ErrorMessage`, `IsBusy`.
   - Commands:
     - `CheckServerCommand` → calls `IArenaAuthService.PingAsync(ServerUrl)`.
     - `SubmitCommand`:
       - Validate `Email` non-empty; if `IsRegisterMode`, enforce `password.Length >= 8` client-side (matching `Arena.Server` `Program.cs` Identity config) before POSTing.
       - Call `RegisterAsync` (if registering) then `LoginAsync`, then `GetMeAsync`, then `IArenaConnectionService.ConnectAsync(ServerUrl)`.
       - Surface HTTP 401/403/423 (lockout after 5 failed attempts) and `ValidationProblemDetails` errors cleanly in `ErrorMessage`.

2. **3-Column Tactical `MainWindow.xaml` Shell**
   - `MinWidth="1180"`, `MinHeight="760"`.
   - Top status bar: connection badge (`ConnectionState`), `ServerUrl`, `Username` & `PlayerId`, current `MatchId`, `[Connect / Logout]`, `[Pause All Bots]`, `[Spectator Only]` toggle, grid display toggles (coordinates, HP bars, FX).
   - 3-column body (`*` / `2*` / `*` or fixed sidebars `280px` | `*` | `320px`):
     - Left: placeholder `ContentControl` / panel for Phase 3 `EntityRosterView`.
     - Center: `ArenaGridCanvas` filling the column directly (no `Viewbox`, so grid lines stay crisp and tile-size thresholds reflect rendered pixels).
     - Right: top/bottom split placeholders for Phase 4 `LeaderboardView` and `EventFeedView`.
   - Bottom bar: basic selected-entity stats readout (expanded with optional D-pad in Phase 6).

3. **`ArenaGridCanvas` (`FrameworkElement` overriding `OnRender`)**
   - Pre-create and `.Freeze()` all static `Pen`, `Brush`, `Typeface`, and deterministic 16–32 color player `Brush[]` indexed by `PlayerId % Palette.Length` (zero per-frame brush allocations, no LINQ inside `OnRender`).
   - Dependency properties (all registered with `FrameworkPropertyMetadataOptions.AffectsRender`): `Snapshot` (`GridSnapshot?`), `LocalPlayerId` (`int`), `SelectedEntityId` (`int?`, `BindsTwoWayByDefault`), `ShowCoordinates` (`bool`), `ShowHealthBars` (`bool`).
   - Compute tile size and centered board origin directly from `ActualWidth` / `ActualHeight` (no `Viewbox`).
   - Snap 1px grid lines with a `GuidelineSet` and DPI-aware half-pixel offset (`0.5 / dpiScale`), since `SnapsToDevicePixels` does not affect manual `DrawingContext` calls.
   - Cache `FormattedText` for `#Id` labels per entity ID and coordinate labels per grid dimension/DPI (invalidate on `OnDpiChanged`).
   - Render order:
     1. Transparent hit-test surface + light-mode board background (`#F8FAFC`) + crisp 1px grid lines (`#CBD5E1`) using `GridSnapshot.Width` x `GridSnapshot.Height` (default `32x32` when disconnected).
     2. Optional cached `0..Width-1` / `0..Height-1` coordinate labels (`#475569`) along top/left margins.
     3. Living entities from `GridSnapshot.Entities` (explicit `if (!entity.IsAlive) continue;` guard; server currently omits dead entities from snapshots):
        - Tile fill colored by `PlayerId` (medium/saturated palette colors that stay legible against both light board tiles and `#Id` labels).
        - High-contrast ownership ring (`#0F172A`) when `entity.PlayerId == LocalPlayerId`.
        - 3px HP bar at tile bottom using `DefaultMaxHealth = 100` assumption with ratio thresholds (`> 0.6` green, `>= 0.25` amber, `< 0.25` red).
        - Cached label (`#Id`) when rendered tile size >= `18px`.
        - Selection reticle (`#0284C7`) around `entity.Id == SelectedEntityId`.
   - `OnMouseLeftButtonDown` / `OnMouseMove`: map pixel `(x, y)` to grid `(tileX, tileY)` in O(1) using the shared layout math, lookup entity via `GridSnapshot.GetEntityAt(tileX, tileY)`, set `SelectedEntityId` on click (clearing on empty click), and reuse a single `ToolTip` updated only when the hovered tile or entity snapshot changes.

4. **UI Frame Pump (`ArenaViewModel` + `TickStateCoalescer`)**
   - Wire `TickStateCoalescer` callback to `Dispatcher.BeginInvoke(DispatcherPriority.Render, ...)` to call `TryConsume` and update `ArenaViewModel.LatestSnapshot` (`AffectsRender` triggers `ArenaGridCanvas` repaint automatically).
   - Refresh `SelectedEntity` on every drained tick (clearing both `SelectedEntity` and `SelectedEntityId` if the entity dies or vanishes) and immediately in `OnSelectedEntityIdChanged` when clicked.
   - Reconnect button / logout flow cleanly disconnects SignalR and re-opens `LoginDialog`.

## Deferred (Not in v1)
- Smooth movement interpolation between snapshots (server ticks at 50 ms / ~20 Hz; discrete tile updates are fine for v1).
- Adding `MaxHealth` to `GridSnapshot` (keep `DefaultMaxHealth = 100` constant in renderer until max health can vary).

## Verification
- Launch Redis + `Arena.Server` + `Arena.Bot.Worker`.
- Launch `Arena.Desktop`, test `/ping`, register/login, confirm `Username` + `PlayerId` appear in top bar.
- Verify live `Arena.Bot.Worker` entities render clearly and update tile-to-tile on the 32x32 canvas, clicking an entity immediately updates selection and bottom bar (and clears on death/removal or empty click), hovering shows live stats, and dragging/resizing the window for 10 seconds causes zero UI freeze with crisp grid lines.
- Stop and restart `Arena.Server` to verify `Reconnecting` / `Disconnected` UI states transition without exceptions.
