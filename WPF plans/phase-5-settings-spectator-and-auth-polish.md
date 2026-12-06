# Phase 5: Settings Persistence, Spectator Mode & Auth Polish

## Files to Create/Update in `src/Arena.Desktop/`
- `Models/UserSettings.cs`
- `Services/UserSettingsService.cs`
- Update `Services/ArenaAuthService.cs` & `ViewModels/LoginViewModel.cs`
- Spectator mode wiring in `MainViewModel` / `EntityRosterViewModel`

## Implementation Steps

1. **Auth Polish in `ArenaAuthService` & `LoginViewModel`**
   - Upgrade `GetAccessTokenAsync` to `SemaphoreSlim(1, 1)`-guarded token renewal: if `DateTimeOffset.UtcNow >= _expiresAt.AddSeconds(-60)`, call `POST /refresh` with `{ refreshToken }` and update cached tokens.
   - Parse ASP.NET Core Identity `ValidationProblemDetails` (`errors` dictionary) on `/register` failures and surface HTTP 423 lockout errors clearly in `LoginViewModel.ErrorMessage`.

2. **`UserSettingsService`**
   - Persist non-sensitive JSON settings to `%LocalAppData%\HeadlessArena\settings.json` (atomic write via temp file + `File.Move(..., overwrite: true)`; fall back to defaults if corrupt):
     - `LastServerUrl`
     - `LastEmail` (**never** persist password or refresh tokens in plain text)
     - `DefaultStrategyId` (e.g., `"hunter"`)
     - `ShowCoordinates`, `ShowHealthBars`, `ShowVisualEffects`, `AutoScrollEventFeed`
   - Load on startup in `App.xaml.cs` / `LoginViewModel`; save on preference change and clean shutdown.

3. **Read-Only Spectator Mode**
   - Add `IsSpectatorMode` toggle in top bar (or login option):
     - Connects to `/ArenaHub` after auth without spawning entities.
     - Disables `Spawn 1`, `Fill to 10`, and any manual control inputs while active.
     - Still renders live `GridSnapshot`, Standings, Global Top 5, Event Feed, and entity inspection.

4. **Unit Tests in `tests/Arena.Desktop.Tests/`**
   - `ArenaAuthServiceTests`: `/refresh` triggered within 60s of expiry; `ValidationProblemDetails` error extraction.
   - `UserSettingsServiceTests` (temp directory): round-trip save/load, fallback on corrupt JSON, password never serialized.

## Verification
- `dotnet test HeadlessArena.slnx` passes all unit tests.
- Close and reopen `Arena.Desktop`: verify `LastServerUrl`, `LastEmail`, and display toggles restore from `%LocalAppData%\HeadlessArena\settings.json`, with no passwords stored on disk.
- Run Spectator mode against an active `Arena.Server` + `Arena.Bot.Worker` match and confirm spawn controls stay disabled while live telemetry renders.
