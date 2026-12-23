# `EntityRosterView.xaml.cs` — Review & Implementation Notes

Companion to `src/Arena.Desktop/Views/Controls/EntityRosterView.xaml` (already created with `SpawnToMaxCommand`, `ApplyBulkStrategyCommand`, and readable dark-theme button/combobox foregrounds).

## The 5 Jobs

1. **`SelectedEntityId` `DependencyProperty`** *(same pattern as `ArenaGridCanvas`)*
   - Registered with `BindsTwoWayByDefault`.
   - Change callback calls `SyncSelection()`.
   - Add `public void SelectSlot(int number)` (`1–10`, where the `0` key passes `10`) that calls `SetCurrentValue(SelectedEntityIdProperty, (int?)bot.EntityId)` so `MainWindow`'s key handler selects a slot without breaking the two-way binding.
   - *(XAML has no syntax to declare a DP, so this has to live in `.xaml.cs`. It is still using `Arena.SelectedEntityId` directly via `MainWindow.xaml` — no duplicate copy on `EntityRosterViewModel`.)*

2. **Attach to `EntityRosterViewModel` & keep 10 `RosterSlot` rows in sync**
   - Constructor creates 10 `RosterSlot` objects (`1..10`) and sets `SlotList.ItemsSource = _slots`.
   - On `DataContextChanged`: unsubscribe old VM, subscribe new VM's `OwnedEntities.CollectionChanged` → `Rebuild()`.
   - `Rebuild()` keeps `PropertyChanged` hooked on the current `OwnedEntities` and calls `AssignSlots()` (matches each slot by `b.SlotNumber == slot.Number`).
   - On `OwnedEntityState.PropertyChanged`:
     - If `SlotNumber` changed → `AssignSlots()`.
     - If `StrategyId` changed → notify `StrategyName` only.
     - If `IsAlive` / `LastFaultMessage` / `ControlMode` / `Health` changed → notify `State` only.
     - *(Skips `string.Empty`, so `X`/`Y`/`Kills`/`Deaths` ticks don't repaint the whole row at 20 Hz.)*
     - If `sender == Card.DataContext` → `UpdateCard()`.

3. **Two-way selection sync (`_syncing` guard prevents feedback loops)**
   - `SyncSelection()` *(DP → UI)*: finds matching slot, sets `SlotList.SelectedItem = match` and `Card.DataContext = match?.Bot`, then calls `UpdateCard()` — all wrapped in `_syncing = true ... false`.
   - `OnSlotSelectionChanged()` *(UI → DP)*: if `!_syncing` and the picked item has a real `Bot`, calls `SetCurrentValue(SelectedEntityIdProperty, (int?)bot.EntityId)`. *(Ignores cleared highlight so clicking an enemy on the grid never wipes the selection.)*

4. **Row & card event handlers**
   - `OnRowMouseDown`: if the clicked row is empty (`Bot: null`), sets `e.Handled = true` (keeps current selection intact) and runs `_vm.SpawnOneCommand`.
   - `UpdateCard()`: shows `Card` vs `CardHint`, toggles `Countdown.Visibility` (`!bot.IsAlive`), sets `PauseButton.Content` to `"Resume"` when paused/faulted else `"Pause"`.
   - `OnPauseClick`: runs `_vm.TogglePauseCommand.Execute(bot)`.
   - `OnCardStrategyChanged`: checks **`if (_syncing) return;`** *(fixes the bot-switch overwrite bug where switching `Card.DataContext` could overwrite the new bot's strategy)*, then calls `_vm.SetEntityStrategy(bot, id)` when `id != bot.StrategyId`.

5. **`RosterSlot` helper class** *(at bottom of file)*
   - Holds `Number` (`1..10`), `KeyLabel` (`(Number % 10).ToString()`), `Bot?` *(skip refresh if `ReferenceEquals(_bot, value)`)*, `StrategyName`, and priority `State`:
     `Empty > Dead > Faulted > Paused > Critical (<= 25) > Low (<= 50) > Fine`.

## Reminder for `MainWindow.xaml` (Step 3)
- Place `<controls:EntityRosterView DataContext="{Binding Roster}" SelectedEntityId="{Binding Arena.SelectedEntityId, Mode=TwoWay}"/>` in the left column.
- Fix top-bar bindings: `{Binding Arena.LocalPlayerId}` and `{Binding Arena.MatchId}`.
- Add `1–9, 0` key handling in `MainWindow.xaml.cs` calling `RosterView.SelectSlot(1..10)` (ignoring input when focus is inside `TextBox` / `ComboBox`).
