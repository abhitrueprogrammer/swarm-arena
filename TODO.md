# Phase 2 Implementation Plan & TODO (`Arena.Desktop`)

Ordered so **Stage 1 (Login Flow)** can be run and manually verified end-to-end first, before building `MainWindow` and the 32×32 grid renderer.

---

## Already Built (Phases 0–1 Model & Services)
Do not recreate these — inject and call them from your ViewModels:

- **Models (`Arena.Client` / `Arena.Contracts`)**
  - `src/Arena.Client/Models/AuthSession.cs` (`AccessToken`, `RefreshToken`, `ExpiresAtUtc`)
  - `src/Arena.Client/Models/ConnectionState.cs` (`Disconnected`, `Authenticating`, `Connecting`, `Connected`, `Disconnecting`, `Reconnecting`)
  - `src/Arena.Contracts/GridSnapshot.cs` (`Width`, `Height`, `Entities`, `GetEntityAt(x, y)`)
- **Services**
  - `src/Arena.Client/Services/IArenaAuthService.cs` (`PingAsync`, `RegisterAsync`, `LoginAsync`, `GetMeAsync`, `Logout`)
  - `src/Arena.Client/Services/IArenaConnectionService.cs` (`State`, `StateChanged`, `TickReceived`, `ConnectAsync`, `DisconnectAsync`)
  - `src/Arena.Desktop/Services/TickStateCoalescer.cs` (thread-safe buffer between SignalR and the WPF UI thread)

---

## Stage 1: Login Flow *(Build & Test First)*

### Files to Create / Update
1. **`src/Arena.Desktop/ViewModel/LoginViewModel.cs`** *(include `enum PingStatus { Unknown, Reachable, Unreachable }` here or in `Models/PingStatus.cs`)*
   - `[ObservableProperty]` fields:
     - `ServerUrl` (default `"http://localhost:5030"`)
     - `Email`
     - `IsRegisterMode` (`bool`)
     - `PingStatus` (`Unknown | Reachable | Unreachable`)
     - `ErrorMessage` (`string?`)
     - `IsBusy` (`bool`)
   - Outputs / result on success: `Username`, `PlayerId`, and a callback/event (e.g., `LoginSucceeded`) or `LoginResult` so the dialog closes with `DialogResult = true`.
   - `[RelayCommand]` commands (disabled when `IsBusy` is `true`):
     - `CheckServerCommand` → calls `IArenaAuthService.PingAsync(ServerUrl.Trim())` and sets `PingStatus`.
     - `SubmitCommand(string password)` → trims `ServerUrl`/`Email`, validates `Email` non-empty and `password.Length >= 8` when `IsRegisterMode` is `true`, then runs:
       `RegisterAsync` (if registering) → `LoginAsync` → `GetMeAsync` → `IArenaConnectionService.ConnectAsync(ServerUrl)`.
     - Catches HTTP/validation errors (401, 403, 423 lockout, `ValidationProblemDetails`) into `ErrorMessage`.

2. **`src/Arena.Desktop/Views/LoginDialog.xaml` & `Views/LoginDialog.xaml.cs`**
   - **XAML:** `ServerUrl` `TextBox`, **Check Server** button + `PingStatus` indicator, `Email` `TextBox`, `PasswordBox` *(not `{Binding}` — read in code-behind)*, `IsRegisterMode` toggle, **Submit** button, `ErrorMessage` banner, `IsBusy` indicator.
   - **Code-behind:**
     - Receives `LoginViewModel` via constructor and sets `DataContext = viewModel`.
     - Passes `PasswordBox.Password` into `SubmitCommand` on click (never stored long-term in the ViewModel).
     - Sets `DialogResult = true` when login succeeds so the modal window closes cleanly.

3. **`src/Arena.Desktop/App.xaml.cs` & `src/Arena.Desktop/MainWindow.xaml.cs` (Minimal Wiring to Run Stage 1)**
   - Register in `ConfigureServices`:
     - `services.AddTransient<LoginViewModel>();`
     - `services.AddTransient<LoginDialog>();`
   - Temporarily open `LoginDialog` from `MainWindow` on `Loaded` (with `Owner = this` and `ShowDialog()`) so `Arena.Desktop` launches and lets you test the login flow right away.

### Stage 1 Manual Verification
- [ ] Start Redis + `Arena.Server`.
- [ ] Run `Arena.Desktop` → `LoginDialog` opens automatically.
- [ ] Click **Check Server** with server running → `PingStatus` becomes `Reachable`; stop server and retry → `Unreachable`.
- [ ] Test **Register** with `< 8` char password → client-side `ErrorMessage` appears without calling server.
- [ ] **Register** a new user → logs in, fetches `/me`, connects SignalR, and closes `LoginDialog` cleanly.
- [ ] Test **Login** with wrong password → shows HTTP 401/error message; test 5 failed attempts → shows 423 lockout message.

---

## Stage 2: Main Window Shell & Live Tick Pump

### Files to Create / Update
1. **`src/Arena.Desktop/ViewModel/ArenaViewModel.cs`**
   - `[ObservableProperty]` fields: `LatestSnapshot` (`GridSnapshot?`), `LocalPlayerId` (`int`), `SelectedEntityId` (`int?`), `SelectedEntity` (`EntitySnapshot?`), `MatchId`, `ShowCoordinates`, `ShowHealthBars`, `ShowEffects`.
   - Subscribes to `IArenaConnectionService.TickReceived` → calls `TickStateCoalescer.Publish(grid, events)`.
   - When `Publish` returns `true`, schedules one UI drain via `Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Render, ...)` (calling `ResetDrainFlag()` if aborted/failed) to call `TryConsume(...)`, update `LatestSnapshot`, and refresh `SelectedEntity` (clearing `SelectedEntityId`/`SelectedEntity` if the entity dies or disappears).
   - `OnSelectedEntityIdChanged` resolves `SelectedEntity` immediately from `LatestSnapshot` on click instead of waiting for the next tick.

2. **`src/Arena.Desktop/ViewModel/MainViewModel.cs`**
   - `[ObservableProperty]` fields: `Arena` (`ArenaViewModel`), `ConnectionState`, `ServerUrl`, `Username`, `PlayerId`, `IsSpectatorOnly`.
   - Subscribes to `IArenaConnectionService.StateChanged` (marshaling updates to the UI thread).
   - `[RelayCommand]` commands: `ConnectOrLogoutCommand` (disconnects SignalR, calls `IArenaAuthService.Logout()`, clears session info, re-opens `LoginDialog`), `PauseAllBotsCommand` (placeholder until Phase 3).
   - Helper method (e.g., `ApplyLogin(string serverUrl, string username, int playerId)`) that sets `MainViewModel` status bar fields and `Arena.LocalPlayerId`.

3. **`src/Arena.Desktop/MainWindow.xaml` & `MainWindow.xaml.cs`**
   - 3-column tactical shell (`MinWidth="1180"`, `MinHeight="760"`):
     - Top status bar: connection badge (`ConnectionState`), `ServerUrl`, `Username`, `PlayerId`, `MatchId`, `[Connect / Logout]`, `[Pause All Bots]`, `[Spectator Only]` toggle, grid display toggles.
     - 3-column body: Left placeholder (Phase 3 `EntityRosterView`), Center `ArenaGridCanvas` filling the column directly (no `Viewbox`), Right top/bottom placeholders (Phase 4 `LeaderboardView` & `EventFeedView`).
     - Bottom bar: selected entity stats bound to `Arena.SelectedEntity`.
   - Register `AddSingleton<ArenaViewModel>()` and `AddSingleton<MainViewModel>()` in `App.xaml.cs`.

### Stage 2 Manual Verification
- [ ] Log in via `LoginDialog` → `MainWindow` top bar updates with `Connected`, `ServerUrl`, `Username`, and `PlayerId`.
- [ ] Run `Arena.Bot.Worker` → `LatestSnapshot` updates live as ticks arrive from the server.
- [ ] Stop/restart `Arena.Server` → `ConnectionState` transitions `Reconnecting` / `Disconnected` without exceptions.
- [ ] Click `[Connect / Logout]` → disconnects cleanly and re-opens `LoginDialog`.

---

## Stage 3: Live 32×32 Grid Renderer

### Files to Create / Update
1. **`src/Arena.Desktop/Controls/ArenaGridCanvas.cs`** *(custom `FrameworkElement` overriding `OnRender`)*
   - Pre-create and `.Freeze()` all static `Pen`, `Brush`, `Typeface`, and 16–32 color player `Brush[]` palette (no allocations or LINQ inside `OnRender`).
   - Dependency Properties (all registered with `FrameworkPropertyMetadataOptions.AffectsRender`): `Snapshot`, `LocalPlayerId`, `SelectedEntityId` (`BindsTwoWayByDefault`), `ShowCoordinates`, `ShowHealthBars`.
   - Compute tile size and board origin directly from `ActualWidth` / `ActualHeight` (no `Viewbox`, so 1px lines and the `>= 18px` label threshold match rendered pixels).
   - Pixel snapping: use a `GuidelineSet` plus DPI-aware half-pixel offset (`0.5 / dpiScale`) for 1px grid lines (`SnapsToDevicePixels` does not apply to manual `DrawingContext` calls).
   - Render order: transparent hit-test fill → light board (`#F8FAFC`) + 1px grid (`#CBD5E1`) → optional cached coordinate labels → living entities (`if (!entity.IsAlive) continue;`, colored by `PlayerId`, local ownership ring, 3px HP bar using `DefaultMaxHealth = 100` ratio thresholds, cached `#Id` label when tile >= `18px`, selection reticle).
   - Cache `FormattedText` for `#Id` labels per entity ID and coordinate labels per grid dimension/DPI (invalidate in `OnDpiChanged`).
   - Mouse handling: `OnMouseLeftButtonDown` / `OnMouseMove` maps pixel `(x, y)` → `(tileX, tileY)` in O(1), looks up `GridSnapshot.GetEntityAt(tileX, tileY)`, updates `SelectedEntityId` (clearing on empty click), and reuses a single `ToolTip` updated only when the hovered tile or entity snapshot changes.

2. **`src/Arena.Desktop/MainWindow.xaml`**
   - Place `<controls:ArenaGridCanvas ... />` directly in `Grid.Column="2"` (no `Viewbox`) and bind its Dependency Properties to `Arena.*` (`SelectedEntityId` as `Mode=TwoWay`).

### Deferred / Out of Scope for v1
- **Movement interpolation:** server ticks at 50 ms (~20 Hz), so discrete tile-to-tile updates are fine for v1. Revisit later only if visual smoothing is needed.
- **`MaxHealth` on `GridSnapshot`:** HP bar currently assumes `DefaultMaxHealth = 100` with ratio thresholds (`> 0.6`, `>= 0.25`). Don't change `Arena.Contracts` unless variable max health is introduced.

### Stage 3 Manual Verification
- [ ] Entities from `Arena.Bot.Worker` render clearly and update tile-to-tile on the 32×32 grid.
- [ ] Clicking an entity draws the selection reticle and immediately updates bottom-bar stats; clicking empty space or entity death/removal clears selection.
- [ ] Hovering an entity shows `Id`, `PlayerId`, `Health`, `Kills`, `Deaths`, `AttackPower` (and updates live while hovering if HP changes).
- [ ] Resizing/dragging `MainWindow` for 10 seconds causes zero UI freeze and keeps grid lines crisp.

---

## Key WPF Rules to Remember
- **UI Thread vs Background Thread:** SignalR's `TickReceived` and `StateChanged` fire off the UI thread — always route updates through `TickStateCoalescer` / `Dispatcher.BeginInvoke`.
- **`PasswordBox` Security:** Never bind `PasswordBox.Password` directly in XAML; pass it from code-behind into `SubmitCommand` at submit time.
- **`.Freeze()` Brushes/Pens:** Always freeze static drawing resources in `ArenaGridCanvas` so rendering doesn't churn memory.
- **No `Viewbox` + Explicit `AffectsRender`:** Let `ArenaGridCanvas` compute tile size from `ActualWidth`/`ActualHeight`, snap 1px lines with a `GuidelineSet` + half-pixel offset, and register every visual `DependencyProperty` with `FrameworkPropertyMetadataOptions.AffectsRender`.
- **DI Lifetimes:** `ArenaAuthService`, `ArenaConnectionService`, `TickStateCoalescer`, `ArenaViewModel`, and `MainViewModel` are **Singletons**; `LoginViewModel` and `LoginDialog` are **Transient** so each login prompt starts fresh.




**What's left, in order:**

1. **Local-player border** (now)
2. **Click selection.** A third property, `SelectedEntityId`, two-way. Mouse position to tile to entity, a selection highlight that looks different from the border, and the view model turning that ID into the live entity on every tick. Then the bottom stats bar shows it.
3. **Hover tooltip** with the entity's details.
4. **Optional:** the display toggles from the plan (like hiding health bars), ID labels, smooth movement, and fixing blurry lines if they ever bother you.
5. **Run the plan's manual checks** for Stage 2 and Stage 3, including resizing the window for ten seconds with no freeze.

Done already: board, grid, snapshot property, colored tiles, dead fade, inset, health bars.

**Right now, the border:**

1. **Add `LocalPlayerId`.** Copy your Snapshot template and change four things: the name, the type (`int`), the default (`0`), and keep `AffectsRender`. The wrapper's getter casts to `int`. Try this yourself, since it's the same template.

2. **Bind it in XAML**, next to the Snapshot binding:

```xml
LocalPlayerId="{Binding Arena.LocalPlayerId}"
```

3. **Check that something actually sets `Arena.LocalPlayerId` after login.** The plan puts that in the method that applies the login. If nothing sets it, it stays 0 and the border either never shows or marks the wrong player. This is the most likely reason for a missing border.

4. **Add a frozen pen** with your other static fields:

```csharp
private static readonly Pen _ownerPen = MakePen(Color.FromRgb(0xF8, 0xFA, 0xFC), 2.0); // #F8FAFC near-white, 2 thick
```

5. **Draw it** in the living branch, right after the tile's rectangle and before the health bar:

```csharp
if (entity.PlayerId == LocalPlayerId && rect.Width > 2 * _ownerPen.Thickness)
{
    double half = _ownerPen.Thickness / 2;
    dc.DrawRectangle(null, _ownerPen,
        new Rect(rect.X + half, rect.Y + half, rect.Width - 2 * half, rect.Height - 2 * half));
}
```

The `half` pulls the border inside the tile, since a line spreads half its thickness to each side. The width check stops a tiny tile from producing a negative size, which throws an error.

Dead entities don't get a border, since the code sits in the living branch. That's a fine default.

**Check:**
- Only your entities have the border.
- Log in as a different player and the border moves to that player's entities.
- If you see nothing, look at step 3 first, then the Output window for a binding error.

One visual catch: the light gray and yellow palette colors are the weak spots for a white border. If it's hard to see on those, swap those palette entries for something darker.

Tell me when it works, and we'll start selection.