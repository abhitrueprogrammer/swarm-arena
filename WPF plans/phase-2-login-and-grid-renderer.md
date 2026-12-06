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
   - Top status bar: connection badge (`ConnectionState`), `ServerUrl`, `Username` & `PlayerId`, current `MatchId` + tick label (`"Live (awaiting event)"` until first event with `Tick` arrives, then `~Tick N`), `[Connect / Logout]`, `[Pause All Bots]`, `[Spectator Only]` toggle, grid display toggles (coordinates, HP bars, FX).
   - 3-column body (`*` / `2*` / `*` or fixed sidebars `280px` | `*` | `320px`):
     - Left: placeholder `ContentControl` / panel for Phase 3 `EntityRosterView`.
     - Center: `Viewbox` or aspect-preserving container hosting `ArenaGridCanvas`.
     - Right: top/bottom split placeholders for Phase 4 `LeaderboardView` and `EventFeedView`.
   - Bottom bar: basic selected-entity stats readout (expanded with optional D-pad in Phase 6).

3. **`ArenaGridCanvas` (`FrameworkElement` overriding `OnRender`)**
   - Pre-create and `.Freeze()` all static `Pen`, `Brush`, `Typeface`, and deterministic 16–32 color player `Brush[]` indexed by `PlayerId % Palette.Length` (zero per-frame brush allocations, no LINQ inside `OnRender`).
   - Dependency properties: `Snapshot` (`GridSnapshot?`), `LocalPlayerId` (`int`), `SelectedEntityId` (`int?`), `ShowCoordinates` (`bool`), `ShowHealthBars` (`bool`), plus `EntitySelected` / `EntityHovered` events or commands.
   - Render order:
     1. Light-mode board background (`#F8FAFC`) + crisp 1px grid lines (`#CBD5E1`) using `GridSnapshot.Width` x `GridSnapshot.Height` (default `32x32` when disconnected) with `SnapsToDevicePixels="True"`.
     2. Optional `0..Width-1` / `0..Height-1` coordinate labels (`#475569`) along top/left margins.
     3. Living entities from `GridSnapshot.Entities`:
        - Tile fill colored by `PlayerId` (medium/saturated palette colors that stay legible against both light board tiles and `#Id` labels).
        - High-contrast ownership ring/corner pip (`#0F172A` or `#0284C7`) when `entity.PlayerId == LocalPlayerId`.
        - Selection reticle around `entity.Id == SelectedEntityId`.
        - 3px HP bar at tile bottom (`>60` green, `25..60` amber, `<25` red).
        - Cached label (`#Id`) when rendered tile size >= `18px`.
   - `OnMouseLeftButtonDown` / `OnMouseMove`: map pixel `(x, y)` to grid `(tileX, tileY)` in O(1), lookup entity via `GridSnapshot.GetEntityAt(tileX, tileY)`, set `SelectedEntityId` on click, update hover tooltip (`Id`, `PlayerId`, `Health`, `Kills`, `Deaths`, `AttackPower`).

4. **UI Frame Pump (`ArenaViewModel` + `TickStateCoalescer`)**
   - Wire `TickStateCoalescer` callback to `Dispatcher.BeginInvoke(DispatcherPriority.Render, ...)` (or `CompositionTarget.Rendering` dirty flag capped at `60 FPS`) to call `TryConsume`, update `ArenaViewModel.LatestSnapshot`, track estimated tick (`+1` per tick consumed, synced whenever an `Event.Tick > 0` arrives), and trigger `ArenaGridCanvas.InvalidateVisual()`.
   - Reconnect button / logout flow cleanly disconnects SignalR and re-opens `LoginDialog`.

## Verification
- Launch Redis + `Arena.Server` + `Arena.Bot.Worker`.
- Launch `Arena.Desktop`, test `/ping`, register/login, confirm `Username` + `PlayerId` appear in top bar.
- Verify live `Arena.Bot.Worker` entities render and move smoothly on the 32x32 canvas, clicking an entity updates selection, hovering shows stats, and dragging/resizing the window for 10 seconds causes zero UI freeze.
- Stop and restart `Arena.Server` to verify `Reconnecting` / `Disconnected` UI states transition without exceptions.
