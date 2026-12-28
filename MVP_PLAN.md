# MVP Plan

1. `WPF plans/phase-5.5-disconnect-grace-period.md` — 10s disconnect grace period & player cleanup (fixes ghost bots)
2. `WPF plans/phase-6.0.1-migrate-bot-worker.md` — finish migrating `Arena.Bot.Worker` onto `Arena.Client` (remove `BotAuth.cs`, use channels)
3. Quick wins:
   - Match-end countdown timer — `WPF plans/phase-4-telemetry-and-effects.md` (Step 5)
   - `MatchId` on `GridSnapshot` — `WPF plans/phase-6-manual-control-and-followups.md`
4. `WPF plans/phase-6.1-power-ups.md` — Power-ups (supersedes the power-ups line inside `phase-6-manual-control-and-followups.md`)
6. Transient visual FX (hit flash/line, death marker, spawn pulse) — `WPF plans/phase-4-telemetry-and-effects.md` (Step 3)
5. `WPF plans/phase-6.2-bot-strategies.md` — Bot strategies (Wave 0 kill-credit tests, Wave 1 solo, Wave 2 power-up solo, Wave 3 `IPlayerStrategy` squads)
7. `HeadlessArena.slnx` (run all tests + live smoke test)

## Nice to Have
- `UserSettingsService` — `WPF plans/phase-5-settings-spectator-and-auth-polish.md`
- JSON strategy presets — `WPF plans/phase-6-manual-control-and-followups.md`
- Manual control — `WPF plans/phase-6-manual-control-and-followups.md`

## Skipped
- `1–9` / `0` bot selection hotkeys — `TODO.md` (Phase 3 Stage 4)
