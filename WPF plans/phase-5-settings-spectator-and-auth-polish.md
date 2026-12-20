# Phase 5: Settings Persistence, Spectator Mode & Auth Polish

## Files to Create/Update
- `src/Arena.Client/Services/ArenaAuthService.cs` (update)
- `src/Arena.Client/Services/ArenaConnectionService.cs` (update)
- `src/Arena.Desktop/Models/UserSettings.cs`
- `src/Arena.Desktop/Services/UserSettingsService.cs`
- `src/Arena.Desktop/ViewModels/LoginViewModel.cs` (update)
- Spectator mode wiring in `src/Arena.Desktop/ViewModel/MainWindowViewModel.cs` & `EntityRosterViewModel.cs`

## Implementation Steps

1. **Auth Polish in `src/Arena.Client/Services/ArenaAuthService.cs` & `LoginViewModel`**
   - Upgrade `GetAccessTokenAsync` to `SemaphoreSlim(1, 1)`-guarded token renewal: if `DateTimeOffset.UtcNow >= _session.ExpiresAtUtc.AddSeconds(-60)`, call `POST {serverUrl}/refresh` with `{ refreshToken }` and update cached tokens (benefits both `Arena.Desktop` and `Arena.Bot.Worker`).
   - Update `ArenaConnectionService` to use a connection-scoped `CancellationTokenSource` (created in `ConnectAsync`, passed into `AccessTokenProvider` -> `GetAccessTokenAsync`, and cancelled/disposed in `DisconnectAsync` / `DisposeAsync`) so in-flight `/refresh` requests abort immediately on disconnect or shutdown rather than waiting for `HttpClient` timeout.
   - Parse ASP.NET Core Identity `ValidationProblemDetails` (`errors` dictionary) on `/register` failures and surface HTTP 423 lockout errors clearly in `LoginViewModel.ErrorMessage`.

2. **`UserSettingsService`**
   - Persist non-sensitive JSON settings to `%LocalAppData%\HeadlessArena\settings.json` (atomic write via temp file + `File.Move(..., overwrite: true)`; fall back to defaults if corrupt):
     - `LastServerUrl`
     - `LastEmail` (**never** persist password or refresh tokens in plain text)
     - `DefaultStrategyId` (e.g., `"hunter"`)
     - `ShowHealthBars`, `ShowVisualEffects`, `AutoScrollEventFeed`
   - Load on startup in `App.xaml.cs` / `LoginViewModel`; save on preference change and clean shutdown.

3. **Read-Only Spectator Mode**
   - Wire `IsSpectatorOnly` toggle in top bar (already defined on `MainWindowViewModel` and bound in `MainWindow.xaml`):
     - Connects to `/ArenaHub` after auth without spawning entities.
     - Disables `Spawn 1`, `Fill to 10`, and any manual control inputs while active.
     - If toggled **on** after bots are already spawned, keeps existing bots running (does not auto-despawn or auto-pause them); only locks spawn and manual controls, keeping `Pause All Bots` available (with a visual indicator that owned bots are still active).
     - Still renders live `GridSnapshot`, Standings, Global Top 5, Event Feed, and entity inspection.
     - *(Unauthenticated live spectating without login is handled via a separate read-only `/SpectatorHub` SignalR hub in Phase 6—not HTTP polling.)*

4. **Unit Tests**
   - `tests/Arena.Client.Tests/ArenaAuthServiceTests.cs`: `/refresh` triggered within 60s of expiry; `ValidationProblemDetails` error extraction.
   - `tests/Arena.Desktop.Tests/UserSettingsServiceTests.cs` (temp directory): round-trip save/load, fallback on corrupt JSON, password never serialized.

## Verification
- `dotnet test HeadlessArena.slnx` passes all unit tests.
- Close and reopen `Arena.Desktop`: verify `LastServerUrl`, `LastEmail`, and display toggles restore from `%LocalAppData%\HeadlessArena\settings.json`, with no passwords stored on disk.
- Run Spectator mode against an active `Arena.Server` + `Arena.Bot.Worker` match and confirm spawn controls stay disabled while live telemetry renders.
