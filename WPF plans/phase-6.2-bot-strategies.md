# Phase 6.2: Fun & Overpowered Bot Strategies (`Arena.Bot.Core` / `Arena.Desktop`)

Final consolidated strategy plan combining multi-model design, Claude's review, and verified codebase audits. High-skill, overpowering mechanics and exciting spectator matchups are priority #1; balance knobs are optional tuning parameters rather than nerfs.

---

## 0. Verified Baseline & Pre-Work Status

| Item | Status | Notes |
|---|---|---|
| **Kill credit & friendly-fire kill farming** ([Arena.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L308-L352), [Arena.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L397-L419)) | **Already fixed in code** (3 tests pending) | `Mark0HealthEntitiesAsDead()` runs Pass 1 (kill credit *before* `MarkDead`, preserving mutual kills, skipping `hit.AttackerPlayerId == entity.PlayerId`, deduping per `(victim, AttackerPlayerId)`) and Pass 2 (remove + `MarkDead`). `AttackAction()` no longer calls `RecordKill()`. Friendly-fire *damage* still applies. |
| **Power-up spawn & roster** ([phase-6.1-power-ups.md](file:///D:/git/sexy_sexy_arena/WPF%20plans/phase-6.1-power-ups.md)) | **Updated in plan** | Upgraded to 5 high-impact 5-second power-ups (`RepairKit` +50, `WhirlwindBlade`, `PiercingLance`, `ReflectShield`, `ShockwaveCore`). Spawn every `40` ticks, `200`-tick TTL, max `5` active, central 16×16 for the 3 stronger buffs, exact `D` duration math (off-by-one fixed). |
| **`RandomWalkerStrategy` thread-safety bug** ([RandomWalkerStrategy.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Bot.Core/Strats/RandomWalkerStrategy.cs)) | **Already fixed in code** | Switched from `private static readonly Random _random = new();` to `Random.Shared.Next(0, 4)` (safe under `Worker.cs`'s uncoalesced async `OnTick` handler). |
| **`IPlayerStrategy` interface** | **Not yet implemented** | Only `IEntityStrategy` exists today ([IEntityStrategy.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Bot.Core/Strats/IEntityStrategy.cs)). `IPlayerStrategy` is introduced in Wave 3 below. |
| **`DeathAndKillTests.cs` coverage** ([DeathAndKillTests.cs](file:///D:/git/sexy_sexy_arena/tests/Arena.Core.Tests/DeathAndKillTests.cs)) | **To add in Wave 0** | Add the 3 tests listed in [Section 6](#6-tests--verification). |

### Exact Engine Rules Every Strategy Targets
- **Grid:** 32×32 open grid, cardinal movement/attacks only, single occupancy per tile, no walls.
- **Tick order (20 Hz / 50 ms):**
  1. Lifecycle (joins/disconnects)
  2. Movement (simultaneous): entering a tile occupied at tick start fails (no swaps, no chain moves); 2+ movers targeting the same empty tile cancel all movers (`ActionCancelled`). *(Post-Phase 6.1: power-up pickup resolves immediately after valid moves.)*
  3. Combat (simultaneous, post-movement): `Attack(dir)` hits tile 1 step away (`10` base dmg, `100` HP). Stepping off an adjacent tile in Phase 2 makes the enemy's attack whiff.
  4. Death & kill credit: `Mark0HealthEntitiesAsDead()` credits at most 1 kill per opposing `PlayerId` per death (no same-player kill credit; simultaneous opposing attackers each get `+1` kill).
  5. Respawn after `60` ticks (3 s) at a random empty cell with `100` HP. *(Post-Phase 6.1: buff tick-down, arming/TTL expiry, spawn every `40` ticks up to `5` active.)*
- **Match length & winner:** `6000` ticks (5 min). Winner = `Kills DESC, Deaths ASC, PlayerId ASC`.
- **Available bot inputs:** `EntityContext` (`PlayerId`, `EntityId`, `Snapshot`, `Events`, `OwnedEntities`, `EnemyEntities`). *Both entity lists include dead entities — always filter `.Where(e => e.IsAlive)`.*
- **Available bot outputs:** `MoveDecision`, `AttackDecision`, or `SkipDecision` (`BotRunnerService` throws `NotSupportedException` on any other subtype).
- **Existing baselines:** `HunterStrategy` always closes **X before Y** (`DirectionExtensions.GetDirectionTowards` in [Direction.cs:12-39](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Direction.cs#L12-L39)); `RandomWalkerStrategy` moves randomly and attacks adjacent enemies.

### Universal Robustness Rules (Solo & Squad)
1. Treat `GridSnapshot` as authoritative; treat buffered `Events` as hints only (`TickStateCoalescer` can drop intermediate ticks and deliver stale `e.Tick < Snapshot.Tick`).
2. Never script blind multi-tick sequences without re-checking the current snapshot.
3. `EntityOrchestrator` keeps strategy instances alive across matches — clear any internal state on `MatchEnded`/`MatchStarted` or `Snapshot.Tick` rewind.
4. Never use a non-thread-safe `static Random`; use `Random.Shared` or a per-instance `Random`.

---

## 1. Wave 1 — Solo Strategies (Works TODAY, Zero Infra Changes)

Each strategy is:
- **1 new file** in `src/Arena.Bot.Core/Strats/<Name>Strategy.cs` implementing `IEntityStrategy`.
- **1 line** in `App.xaml.cs` ([App.xaml.cs:37-41](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/App.xaml.cs#L37-L41)) registering a `StrategyDescriptor`.
- *(Optional)* cycle in [Worker.cs:179-191](file:///D:/git/sexy_sexy_arena/src/Arena.Bot.Worker/Worker.cs#L179-L191).
- *(Recommended UX tweak)* Add an optional `string Description = ""` parameter to [StrategyDescriptor.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/Models/StrategyDescriptor.cs#L5-L9) and show it as a `ToolTip` / secondary line in the `ComboBox` dropdowns in [EntityRosterView.xaml](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/Views/Controls/EntityRosterView.xaml#L32-L33) and [EntityRosterView.xaml:110-113](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/Views/Controls/EntityRosterView.xaml#L110-L113) (currently those dropdowns only bind `DisplayMemberPath="DisplayName"`).

| Strategy ID | Dropdown Name | Dropdown Description | Decision Algorithm | Why It's Strong / Exciting | Power-Up Hook (Phase 6.1) | Tuning Knob |
|---|---|---|---|---|---|---|
| `pre-fire-kiter` | **Pre-Fire Kiter** | Attacks empty tile enemies step into, then retreats | Enemy at Manhattan dist `2`? **Pre-fire** `AttackDecision` into the empty tile a Hunter (X-before-Y) is about to step onto. Enemy adjacent (`dist == 1`)? Step away to dist `2` — near edges (`X/Y <= 2` or `>= 29`), **L-turn perpendicularly** so it never backs into a corner. | Exploits Phase-2-before-Phase-3 and Hunter's X-first pathing to land predicted hits while making enemy swings whiff. | `WhirlwindBlade` catches sidestepping opponents; `PiercingLance` lets it poke from safe range. | `GreedRatio` (occasional extra swing to press advantage). |
| `even-step-evader` | **Even-Step Evader** | Keeps even tile distance so chasers can't reach it | Colour the grid `(x + y) % 2`. Every move flips colour. Keep Manhattan distance **even** (`>= 2`) from the nearest chaser so simultaneous moves can never become adjacent. If an enemy pauses/cancels and distance parity becomes **odd**, issue 1 `SkipDecision` (when not adjacent) to re-sync parity; if adjacent, step off to break tempo. | Mathematically untouchable in a 1v1 chase against a moving opponent. | `PiercingLance` turns it into a full-line sniper that still never sits adjacent. | Allow occasional dive when enemy HP `<= 20`. |
| `move-blocker` | **Move Blocker** | Steps onto enemies' next tile to cancel their move | Predict the target enemy's next tile (X-before-Y toward nearest ally, fleeing edge, or Phase 6.1 power-up). Move onto that **exact empty tile** so `FindContestedTiles` cancels both moves. Prioritize fleeing low-HP bots (`<= 40 HP`) and power-up runners; otherwise pin targets near edges (`X/Y <= 3` or `>= 28`). | Locks down retreats and power-up runs through forced tile collisions. | `ReflectShield` punishes trapped attackers who try to fight through the block. | `HoldPatienceTicks` (`3–6`). |
| `low-hp-finisher` | **Low-HP Finisher** | Hovers outside fights and steals low-HP kills | Hover at Manhattan dist `2–3` from damaged enemies (`<= 40 HP`) or recent `EntityHitEvent` clusters. Avoid full-HP (`>= 70`) neighbors. Commit `AttackDecision` only when adjacent to a target with `Health <= max(entity.AttackPower, 30)` (or lowest adjacent HP). | Opportunistic finisher that farms high kill counts with minimal deaths. | `ShockwaveCore` finishes whole weakened brawls; avoids `ReflectShield`. | `MaxHoverHp` (`20–40`). |
| `vendetta-chaser` | **Vendetta Chaser** | Locks onto whoever hits it and never retreats | On `EntityHitEvent` targeting self, lock `_vendettaTargetId = AttackerId` until that entity dies/disappears. Never retreat or skip. Clear vendetta on target death, `MatchEnded`/`MatchStarted`, or tick rewind; on kill, chain-lock nearest enemy within `6` tiles. | Relentless pursuit: one hit triggers a full-arena vendetta until one side falls. | Detour `<= 3` tiles for `WhirlwindBlade` or `ReflectShield`; ignore `RepairKit` unless 1 tile away. | `IgnoreHealBelowHp` (`50`). |
| `surround-pack` | **Surround Pack** | Up to 4 allies pincer the same enemy from all sides | No shared state required: every pack bot evaluates the exact same deterministic target score `enemy.Health + 8 * minDistToAnyOwnedPackBot` (tie-break `enemy.Id`). Limit `4` bots per target by ascending `entity.Id`, each claiming a distinct cardinal slot around the target. Overflow bots pick the next target. | Instant coordinated pincers using only `IEntityStrategy`. | Watch out for `WhirlwindBlade` (hard counter); steal `ShockwaveCore` before enemies can. | `MaxBotsPerTarget` (`4`). |

*(Note: all 6 Wave 1 strategies compile and run cleanly before Phase 6.1 lands — power-up checks simply activate once `GridSnapshot.PowerUps` / `EntitySnapshot.Buff` exist.)*

---

## 2. Wave 2 — Power-Up Solo Strategies (After [phase-6.1-power-ups.md](file:///D:/git/sexy_sexy_arena/WPF%20plans/phase-6.1-power-ups.md))

Respect the **single timed buff slot** (`RepairKit` and `ShockwaveCore` are instant and do NOT use the slot; picking up a different timed buff overwrites the current one).

| Strategy ID | Dropdown Name | Dropdown Description | Decision Algorithm | Why It's Strong / Exciting | Tuning Knob |
|---|---|---|---|---|---|
| `reflect-tank` | **Reflect Tank** | Grabs Reflect Shield, dives into crowds to reflect | Without `ReflectShield`, roam defensively while prioritizing `ReflectShield` (and `RepairKit` if `<= 60 HP`). While `ReflectShield` has `>= 8` ticks left, charge into the densest enemy cluster (`dist 1–2`) and `Skip` or strike the lowest-HP neighbor (takes 50%, reflects 100% raw!). Disengage when `< 8` ticks remain. | Distinct engage/disengage rhythm: turns passive until armored, then actually survives diving into enemy clusters. | `BailTickThreshold` (`6–10`). |
| `powerup-denier` | **Power-Up Denier** | Races to every pickup to starve enemies of buffs | Sprint straight toward the nearest pickupable `PowerUpSnapshot` (even at 100 HP — `RepairKit` is consumed at full HP — or with an active buff) to deny resources. Throw drive-by attacks when not 1 tile from a pickup. Idle: patrol the central 16×16 where high-tier buffs spawn. | Aggressive resource-denial specialist that starves enemies of heals, beams, and bombs. | `DenyOverSelfBuff` (`true` for max denial). |
| `rail-sniper` | **Rail Sniper** | Grabs Piercing Lance and shoots through allies | Hunt `PiercingLance`. While active, scan full cardinal rays to the board edge: fire immediately on the axis hitting the most enemies (skips empty and allied tiles, zero friendly fire). Avoid grabbing `WhirlwindBlade` or `ReflectShield` while holding `PiercingLance` (would overwrite it). Position behind the healthiest nearby ally facing enemies. | Backline artillery firing full-board beams cleanly through allied shields. | `PreferAllyShield` (`true`). |
| `smart-looter` | **Smart Looter** | Picks best power-up by distance; keeps better buffs | Score every pickup by `(roleAndHpValue) / max(1, travelDist)` — contests arming `ShockwaveCore` as its countdown approaches `0`. Never downgrade/overwrite a superior active timed buff. Uses buffered events only as hints; trusts `GridSnapshot` for live pickup locations. | Clean objective-control powerhouse that out-tempos blind chasers. | Add slight aggression noise if it dominates too clinically. |

### Ready-Made 10-Bot Loadouts (No `IPlayerStrategy` Needed)
- **Kiting & Blocking:** `4 × pre-fire-kiter` + `3 × even-step-evader` + `3 × move-blocker`
- **Pack & Finish:** `4 × surround-pack` + `2 × powerup-denier` + `2 × low-hp-finisher` + `2 × vendetta-chaser`
- **Buffed Frontline:** `4 × reflect-tank` + `4 × rail-sniper` + `2 × move-blocker`

---

## 3. Wave 3 — Coordinated 10-Bot Squads (`IPlayerStrategy`)

### Minimal Non-Breaking Architecture
1. **New interface** `src/Arena.Bot.Core/Strats/IPlayerStrategy.cs`:
   ```csharp
   namespace Arena.Bot.Core;

   public sealed record SquadContext(
       int PlayerId,
       GridSnapshot Snapshot,
       IReadOnlyList<Event> Events,
       IReadOnlyList<EntitySnapshot> OwnedLivingEntities,
       IReadOnlyList<EntitySnapshot> EnemyLivingEntities);

   public interface IPlayerStrategy
   {
       IReadOnlyList<BotDecision> DecideSquad(SquadContext context);
   }
   ```
2. **Optional slot in [EntityOrchestrator.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Bot.Core/EntityOrchestrator.cs):**
   - Add `private IPlayerStrategy? _squadStrategy;` + `SetSquadStrategy(IPlayerStrategy? strategy)`.
   - In `NextDecisions(snapshot, events)`: if `_squadStrategy` is set, call `DecideSquad(context)` in one pass for all owned living entities (wrapped in try/catch calling `onStrategyError`); otherwise run the existing per-entity `_strategies` loop unchanged.
   - Keep returning only `MoveDecision`, `AttackDecision`, or `SkipDecision` so `BotRunnerService` and server protocol stay untouched.
3. **Desktop UI wiring (Wave 3 PR):**
   - Add optional squad descriptors (with `Description`) in `StrategyRegistry` (or a sibling `SquadStrategyRegistry`) and a compact squad selector in `EntityRosterView` / `MainWindowViewModel` that calls `BotRunnerService.SetSquadStrategy(strategyId)` (and clears it when `"None (Individual)"` is selected).
4. **Shared helper — `SquadMovePlanner`:**
   - **Lifecycle guard:** ignore ticks `<= _lastPlannedTick`; wipe state on `MatchEnded`/`MatchStarted` or tick rewind; rebuild role assignments whenever an entity's `Deaths` count changes or an entity joins/leaves.
   - **Conflict-free move reservation:** iterate bot proposals in deterministic order (`RolePriority`, then `EntityId`), considering only **empty-in-snapshot** in-bounds tiles. Record chosen destinations in a `HashSet<(int X, int Y)>`; later bots pick their next-best candidate or `SkipDecision`. Zero friendly collisions, swaps, or chain blocks.

### The 5 Squad Formations

1. **Checkerboard Swarm** (`checkerboard-swarm`) — *(10 bots: 1 virtual center, 6 edge, 4 core)*
   - *Dropdown description:* Moves in a checkerboard with zero self-blocks and traps enemies in gaps.
   - Maintain a checkerboard formation where all allies sit on the same colour `(x + y) % 2`. Shifting the entire formation 1 cardinal tile flips every bot onto the opposite colour simultaneously — **zero blocked ally moves**. Engulf enemies inside internal gaps, then strike simultaneously from all adjacent tiles.
   - *Counters:* `PiercingLance`, `WhirlwindBlade`, `ReflectShield` divers, `move-blocker` blocking the leading edge.

2. **Shield + Sniper Pairs** (`shield-sniper-pairs`) — *(5 dynamic `(shield, lancer)` pairs)*
   - *Dropdown description:* Front shields block while rear Piercing Lance allies fire through them.
   - Shields hold the front (`ReflectShield` / `RepairKit`); Lancers sit directly behind (`PiercingLance`) firing *through* their partner and across the full line with zero friendly fire. If one bot dies, the survivor dynamically re-pairs with another unpaired ally.
   - *Counters:* Flanking from the sides / forcing turns.

3. **Rotating Ring** (`rotating-ring`) — *(10 bots on a 20-tile perimeter loop + 1 dynamic courier)*
   - *Dropdown description:* Loops in a ring so damaged bots rotate back while healthy ones fight.
   - Maintain **alternating occupied/empty tiles** along the ring so all 10 bots advance simultaneously every tick (no chain-blocking). The enemy-facing arc attacks; damaged bots rotate away from danger while a designated courier fetches `RepairKit`s.
   - *Counters:* A `move-blocker` occupying an empty gap stalls the rotation.

4. **Power-Up Guard** (`powerup-guard`) — *(4 guards per contested pickup, 1 claimant, remaining flankers)*
   - *Dropdown description:* Surrounds pickups without taking them until the right ally arrives.
   - Guards hold the cardinal tiles around an active power-up **without picking it up**, keeping enemies out via attacks and tile contests (and contesting arming `ShockwaveCore` tiles until countdown hits `0`). Only the designated claimant (wounded bot for `RepairKit`, unbuffed bot for `PiercingLance`/`WhirlwindBlade`/`ReflectShield`) steps in to collect it right before an engagement.
   - *Counters:* Stalling until the `200`-tick TTL expires the pickup.

5. **Corner Lockdown** (`corner-lockdown`) — *(toggleable endgame modifier for any squad)*
   - *Dropdown description:* When ahead late, packs into a corner triangle to hold the lead.
   - While behind or early in the match, run the squad's normal offense. When ahead on `Kills` late in the match (e.g. `tick >= 4800`, last 60 s), collapse into a `4-3-2-1` right triangle in the nearest safe corner. Only the 4 outer-edge bots are melee-reachable; inner rows fire *through* front rows with `PiercingLance`; deepest 3 bots wait as fresh replacements.
   - *Counters:* `PiercingLance` / `ShockwaveCore` blasts on the exposed cluster.

---

## 4. Recommended Matchups

| Matchup | Lineup A | Lineup B |
|---|---|---|
| **Skirmish vs Swarm** | `4 × pre-fire-kiter` + `3 × even-step-evader` + `3 × move-blocker` | `Checkerboard Swarm` (10 bots) |
| **Pickup Siege** | `Power-Up Guard` (10 bots) | `5 × move-blocker` + `5 × pre-fire-kiter` |
| **Pairs vs Ring** | `Shield + Sniper Pairs` (+ `Corner Lockdown`) | `Rotating Ring` (10 bots) |

---

## 5. Deferred Rule Tweaks (Phase 6.3+ Candidates — Out of Scope Here)
- **Friendly-fire damage kept as-is:** regular melee attacks between same-player bots still deal damage (only friendly *kill credit* is blocked in `Arena.cs`). Power-up AoE/beam/reflect effects hit enemies only.
- **Collision damage:** contested moves deal `5 HP` to all colliding movers (makes `move-blocker` lethal).
- **Respawn telegraph:** render the chosen spawn tile 1 s early (allows coordinated spawn traps).
- **Leader Crown:** top killer gets a visible crown and awards `2` kills on death.
- **Dash / Shove power-ups:** 2-tile move (counters `pre-fire-kiter` & `even-step-evader`) and 1-tile knockback (breaks `Checkerboard Swarm` & `Rotating Ring`). *(Keep `Haste` deferred — breaks single-step `FindContestedTiles`.)*

---

## 6. Tests & Verification

### Wave 0 — `tests/Arena.Core.Tests/DeathAndKillTests.cs`
1. **Friendly-fire kill:** same player kills own bot → `EntityHitEvent` fires, victim dies, `KillerIds` / `KillerPlayerIds` empty, attacker `Kills == 0`.
2. **2 bots, same player, same lethal tick:** both hit victim → 2 `EntityHitEvent`s, only `1` kill total for that player.
3. **2 enemy players, same lethal tick (20 HP target):** first drops `20 → 10`, second drops `10 → 0` → both players get `1` kill.

Run:
```powershell
dotnet test tests\Arena.Core.Tests\Arena.Core.Tests.csproj
```

### Wave 1 & 2 — `tests/Arena.Desktop.Tests/StrategyTests.cs`
- `PreFireKiter`: pre-fires empty tile against dist-2 Hunter; steps back when adjacent; L-turns instead of trapping itself at `x == 0` / `y == 0`.
- `EvenStepEvader`: maintains even Manhattan distance against moving Hunter; issues `Skip` to re-sync when enemy pauses.
- `MoveBlocker`: targets predicted next tile of fleeing low-HP bot / power-up runner.
- `LowHpFinisher`: skips full-HP adjacent target when hovering; dives onto `<= 30 HP` target.
- `VendettaChaser`: locks attacker from `EntityHitEvent`; resets on `MatchEnded`/`MatchStarted` and tick rewind.
- `SurroundPack`: deterministic distinct cardinal slots for 4 bots; no target pileup past cap.
- `ReflectTank`, `PowerUpDenier`, `RailSniper`, `SmartLooter`: verify single-buff-slot respect (`PiercingLance` not overwritten by `WhirlwindBlade`/`ReflectShield`, `RepairKit`/`ShockwaveCore` don't clear timed buff).

### Wave 3 — `tests/Arena.Desktop.Tests/EntityOrchestratorTests.cs`
- `SetSquadStrategy` overrides per-entity decisions when set and falls back cleanly when cleared.
- Zero duplicate destination coordinates across all 10 returned `MoveDecision`s (`SquadMovePlanner` invariant).
- Coalesced ticks (`e.Tick < Snapshot.Tick`), dead/missing entities, respawn (`Deaths` incremented), and match resets clear/rebuild squad roles cleanly.
- Faulting squad strategy triggers `onStrategyError` without crashing the tick loop.
