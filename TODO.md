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
   - `[ObservableProperty]` fields: `LatestSnapshot` (`GridSnapshot?`), `LocalPlayerId` (`int`), `SelectedEntityId` (`int?`), `SelectedEntity` (`EntitySnapshot?`), `EstimatedTick` (`long`), `MatchId` / tick label (`"Live (awaiting event)"` → `~Tick N`), `ShowCoordinates`, `ShowHealthBars`, `ShowEffects`.
   - Subscribes to `IArenaConnectionService.TickReceived` → calls `TickStateCoalescer.Publish(grid, events)`.
   - When `Publish` returns `true`, schedules one UI drain via `Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Render, ...)` (calling `ResetDrainFlag()` if aborted/failed) to call `TryConsume(...)` and update `LatestSnapshot` + `EstimatedTick`.

2. **`src/Arena.Desktop/ViewModel/MainViewModel.cs`**
   - `[ObservableProperty]` fields: `Arena` (`ArenaViewModel`), `ConnectionState`, `ServerUrl`, `Username`, `PlayerId`, `IsSpectatorOnly`.
   - Subscribes to `IArenaConnectionService.StateChanged` (marshaling updates to the UI thread).
   - `[RelayCommand]` commands: `ConnectOrLogoutCommand` (disconnects SignalR, calls `IArenaAuthService.Logout()`, clears session info, re-opens `LoginDialog`), `PauseAllBotsCommand` (placeholder until Phase 3).
   - Helper method (e.g., `ApplyLogin(string serverUrl, string username, int playerId)`) that sets `MainViewModel` status bar fields and `Arena.LocalPlayerId`.

3. **`src/Arena.Desktop/MainWindow.xaml` & `MainWindow.xaml.cs`**
   - 3-column tactical shell (`MinWidth="1180"`, `MinHeight="760"`):
     - Top status bar: connection badge (`ConnectionState`), `ServerUrl`, `Username`, `PlayerId`, `MatchId` + tick label, `[Connect / Logout]`, `[Pause All Bots]`, `[Spectator Only]` toggle, grid display toggles.
     - 3-column body: Left placeholder (Phase 3 `EntityRosterView`), Center `Viewbox` placeholder for `ArenaGridCanvas`, Right top/bottom placeholders (Phase 4 `LeaderboardView` & `EventFeedView`).
     - Bottom bar: selected entity stats bound to `Arena.SelectedEntity`.
   - Register `AddSingleton<ArenaViewModel>()` and `AddSingleton<MainViewModel>()` in `App.xaml.cs`.

### Stage 2 Manual Verification
- [ ] Log in via `LoginDialog` → `MainWindow` top bar updates with `Connected`, `ServerUrl`, `Username`, and `PlayerId`.
- [ ] Run `Arena.Bot.Worker` → tick label transitions from `"Live (awaiting event)"` to incrementing `~Tick N`.
- [ ] Stop/restart `Arena.Server` → `ConnectionState` transitions `Reconnecting` / `Disconnected` without exceptions.
- [ ] Click `[Connect / Logout]` → disconnects cleanly and re-opens `LoginDialog`.

---

## Stage 3: Live 32×32 Grid Renderer

### Files to Create / Update
1. **`src/Arena.Desktop/Controls/ArenaGridCanvas.cs`** *(custom `FrameworkElement` overriding `OnRender`)*
   - Pre-create and `.Freeze()` all static `Pen`, `Brush`, `Typeface`, and 16–32 color player `Brush[]` palette (no allocations or LINQ inside `OnRender`).
   - Dependency Properties: `Snapshot`, `LocalPlayerId`, `SelectedEntityId`, `ShowCoordinates`, `ShowHealthBars`.
   - Render order: light board (`#F8FAFC`) + 1px grid (`#CBD5E1`) → optional coordinate labels → entities (colored by `PlayerId`, local ownership ring, selection reticle, 3px HP bar, `#Id` label when tile >= `18px`).
   - Mouse handling: `OnMouseLeftButtonDown` / `OnMouseMove` maps pixel `(x, y)` → `(tileX, tileY)` in O(1), looks up `GridSnapshot.GetEntityAt(tileX, tileY)`, updates `SelectedEntityId`, and shows hover tooltip.

2. **`src/Arena.Desktop/MainWindow.xaml`**
   - Place `<controls:ArenaGridCanvas ... />` inside the center `Viewbox` and bind its Dependency Properties to `Arena.*` (`SelectedEntityId` as `Mode=TwoWay`).

### Stage 3 Manual Verification
- [ ] Entities from `Arena.Bot.Worker` render and move smoothly on the 32×32 grid.
- [ ] Clicking an entity draws the selection reticle and updates bottom-bar stats.
- [ ] Hovering an entity shows `Id`, `PlayerId`, `Health`, `Kills`, `Deaths`, `AttackPower`.
- [ ] Resizing/dragging `MainWindow` for 10 seconds causes zero UI freeze.

---

## Key WPF Rules to Remember
- **UI Thread vs Background Thread:** SignalR's `TickReceived` and `StateChanged` fire off the UI thread — always route updates through `TickStateCoalescer` / `Dispatcher.BeginInvoke`.
- **`PasswordBox` Security:** Never bind `PasswordBox.Password` directly in XAML; pass it from code-behind into `SubmitCommand` at submit time.
- **`.Freeze()` Brushes/Pens:** Always freeze static drawing resources in `ArenaGridCanvas` so 60 FPS rendering doesn't churn memory.
- **DI Lifetimes:** `ArenaAuthService`, `ArenaConnectionService`, `TickStateCoalescer`, `ArenaViewModel`, and `MainViewModel` are **Singletons**; `LoginViewModel` and `LoginDialog` are **Transient** so each login prompt starts fresh.
