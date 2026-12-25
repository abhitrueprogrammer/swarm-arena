# Entity Roster — Step-by-Step TODO (Dynamic List)

Implementation checklist for wiring up the dynamic `EntityRosterView` in `Arena.Desktop`.
No `SlotNumber`, no `RosterSlot` wrapper, no manual row syncing—`SlotList` binds directly to `EntityRosterViewModel.OwnedEntities`.

Companion XAML is already updated at [EntityRosterView.xaml](src/Arena.Desktop/Views/Controls/EntityRosterView.xaml).

---

## Step 1 — Finish `EntityRosterView.xaml.cs`

File: `src/Arena.Desktop/Views/Controls/EntityRosterView.xaml.cs`
Namespace: `Arena.Desktop.Views.Controls`
Class: `public partial class EntityRosterView : UserControl`

### 1.1 `SelectedEntityId` DependencyProperty
- [ ] You already started `SelectedEntityIDProperty` — rename it to `SelectedEntityIdProperty` / `SelectedEntityId` *(optional, just matches `Arena.SelectedEntityId` and `ArenaGridCanvas.SelectedEntityId`)*.
- [ ] Type is `typeof(int?)` / `int?`, metadata is `new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault)`. *(You'll add the change callback in Step 1.3.)*

### 1.2 Add `_syncing` field
- [ ] Add `private bool _syncing;`
- [ ] Make sure the constructor calls `InitializeComponent();`.

### 1.3 Two-way selection sync (`_syncing` guard)
- [ ] Add `SyncSelection()` *(DP → UI)*:
  ```csharp
  private void SyncSelection()
  {
      var match = SelectedEntityId is int id && DataContext is EntityRosterViewModel vm
          ? vm.OwnedEntities.FirstOrDefault(b => b.EntityId == id)
          : null;

      _syncing = true;
      try
      {
          SlotList.SelectedItem = match;
          CardHost.DataContext = match;
      }
      finally
      {
          _syncing = false;
      }
  }
  ```
- [ ] Wire the change callback onto `SelectedEntityIdProperty` from Step 1.1:
  ```csharp
  new FrameworkPropertyMetadata(
      null,
      FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
      OnSelectedEntityIdChanged)
  ```
  with:
  ```csharp
  private static void OnSelectedEntityIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
      => ((EntityRosterView)d).SyncSelection();
  ```
- [ ] Add `OnSlotSelectionChanged(object sender, SelectionChangedEventArgs e)` *(UI → DP)*:
  ```csharp
  private void OnSlotSelectionChanged(object sender, SelectionChangedEventArgs e)
  {
      if (_syncing)
          return;

      if (SlotList.SelectedItem is OwnedEntityState bot)
      {
          SetCurrentValue(SelectedEntityIdProperty, (int?)bot.EntityId);
      }
  }
  ```
  *(Ignoring `null` keeps clicking an enemy on the grid from wiping `SelectedEntityId`.)*

### 1.4 Card strategy edit handler
- [ ] Add `OnCardStrategyChanged(object sender, SelectionChangedEventArgs e)`:
  ```csharp
  private void OnCardStrategyChanged(object sender, SelectionChangedEventArgs e)
  {
      if (_syncing || DataContext is not EntityRosterViewModel vm || CardHost.DataContext is not OwnedEntityState bot)
          return;

      if (CardStrategy.SelectedValue is string id && id != bot.StrategyId)
      {
          vm.SetEntityStrategy(bot, id);
      }
  }
  ```

---

## Step 2 — Wire into `MainWindow.xaml`

File: `src/Arena.Desktop/MainWindow.xaml`

- [ ] Add XML namespace on `<Window>` (do NOT overwrite `xmlns:controls`, which points to `Arena.Desktop.Controls` for `ArenaGridCanvas`):
  ```xml
  xmlns:viewControls="clr-namespace:Arena.Desktop.Views.Controls"
  ```
- [ ] Replace the empty left `<Border Grid.Column="0" Grid.ColumnSpan="2"/>` with:
  ```xml
  <viewControls:EntityRosterView Grid.Column="0"
                                 Grid.ColumnSpan="2"
                                 DataContext="{Binding Roster}"
                                 SelectedEntityId="{Binding Arena.SelectedEntityId}"/>
  ```
  *(No `Mode=TwoWay` needed because `SelectedEntityIdProperty` uses `BindsTwoWayByDefault`.)*
- [ ] Fix top-bar bindings (currently missing `Arena.` prefix):
  - `{Binding LocalPlayerId}` → `{Binding Arena.LocalPlayerId}`
  - `{Binding MatchId}` → `{Binding Arena.MatchId}`

---

## Step 3 — Build & Verify

- [ ] Build: `dotnet build src/Arena.Desktop/Arena.Desktop.csproj`
- [ ] Run tests: `dotnet test tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj`
- [ ] Manual smoke checks:
  - [ ] Empty roster shows an empty list and `"Select a bot from the list or grid"`.
  - [ ] `Spawn 1` and `Fill to 10` append bots cleanly; count updates (`MY SWARM (x / 10)`).
  - [ ] Clicking a bot row highlights the same entity on `ArenaGridCanvas` and opens the detail card.
  - [ ] Clicking one of your bots on the grid highlights the matching row and updates the detail card.
  - [ ] Clicking an enemy on the grid clears the list highlight & card (does NOT break selection).
  - [ ] Switching between two bots with different strategies does NOT overwrite either bot's strategy.
  - [ ] Changing a bot's strategy in the detail card updates both the list row and actual bot behavior.
  - [ ] `Apply to active` updates all owned bots and syncs the selected card dropdown without looping.
  - [ ] `Pause` / `Resume` button toggles `ControlMode`, flips its label, and shows `⏸` with a muted HP bar.
  - [ ] Faulted bot shows `!` in red, shows `LastFaultMessage`, and offers `Resume` button.
  - [ ] Dead bot dims row, replaces HP bar with countdown, and shows `"Respawning in ...s"` in the card.
  - [ ] `Spectator Only` toggle shows the opaque `"Spectating. Bot commands are off."` overlay matching the normal WPF theme.
  - [ ] Logging out clears all rows and resets the card to the hint.

---

## Optional Polish (not required)

- [ ] Add a tiny `IValueConverter` for amber/red HP bar colors (`<= 50` / `<= 25`) if you want them back.
- [ ] Add a tiny `IValueConverter` to display `DisplayName` (`"Hunter"`) instead of `StrategyId` (`"hunter"`) in the list row.
- [ ] Move `src/Arena.Desktop/Controls/ArenaGridCanvas.cs` into `src/Arena.Desktop/Views/Controls/` so all controls share one folder/namespace.
- [ ] Remove `ENTITY_ROSTER_VIEW_CS_NOTES.md` once done.
