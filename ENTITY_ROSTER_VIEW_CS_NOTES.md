# `EntityRosterView.xaml.cs` — Review & Implementation Notes

Companion to `src/Arena.Desktop/Views/Controls/EntityRosterView.xaml`.

`SlotList` binds directly to `EntityRosterViewModel.OwnedEntities` (no `SlotNumber`, no `RosterSlot` wrapper, no manual row syncing). Card hint/visibility, respawn countdown, row state icons, and the Pause/Resume button are all handled in XAML via `DataTrigger`s and `Command`.

## The 3 Jobs in Code-Behind

1. **`SelectedEntityId` `DependencyProperty`** *(same pattern as `ArenaGridCanvas`, minus `AffectsRender`)*
   - `int?`, registered with `BindsTwoWayByDefault` and change callback → `SyncSelection()`.

2. **Two-way selection sync (`_syncing` guard prevents feedback loops)**
   - `SyncSelection()` *(DP → UI)*: finds matching `OwnedEntityState` in `vm.OwnedEntities` by `EntityId`, sets `SlotList.SelectedItem = match` and `CardHost.DataContext = match` inside `_syncing = true; try { ... } finally { _syncing = false; }`.
   - `OnSlotSelectionChanged()` *(UI → DP)*: if `!_syncing` and `SlotList.SelectedItem is OwnedEntityState bot`, calls `SetCurrentValue(SelectedEntityIdProperty, (int?)bot.EntityId)`. *(Ignores cleared highlight so clicking an enemy on the grid never wipes selection.)*

3. **Card strategy handler**
   - `OnCardStrategyChanged`: checks `if (_syncing) return;` *(prevents overwriting the new bot's strategy during a switch)*, then calls `vm.SetEntityStrategy(bot, id)` when `id != bot.StrategyId`.

## Reminder for `MainWindow.xaml`
- Add `xmlns:viewControls="clr-namespace:Arena.Desktop.Views.Controls"` (the existing `xmlns:controls` points to `Arena.Desktop.Controls`).
- Place `<viewControls:EntityRosterView Grid.Column="0" Grid.ColumnSpan="2" DataContext="{Binding Roster}" SelectedEntityId="{Binding Arena.SelectedEntityId}"/>` in the left column.
- Fix top-bar bindings: `{Binding Arena.LocalPlayerId}` and `{Binding Arena.MatchId}`.
