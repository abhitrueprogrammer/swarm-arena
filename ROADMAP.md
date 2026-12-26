
# Agentic Arena: Project Plan

## Goal

Build a real-time multiplayer battle server in ASP.NET Core where automated bots fight on a grid arena. The project should teach real-time messaging, deterministic simulation, background processing, and persistence. It is designed so that each layer can be built, tested, and measured on its own.

## Architecture

```
 Bot Clients (N × console app)          Browser (spectator)
        │  SignalR (MessagePack)               │ HTTP GET
        ▼                                      ▼
 ┌──────────────────┐                ┌───────────────────┐
 │    ArenaHub      │                │  Spectator API    │
 │ validate+enqueue │                │ reads snapshot    │
 └────────┬─────────┘                └─────────▲─────────┘
          │ Channel<GameCommand>               │
          ▼                                    │
 ┌─────────────────────────────────────────────┴───────┐
 │  Simulation (HostedService, single thread, 20 Hz)   │
 │  drain → move → attack → deaths → spawns → publish  │
 └────────┬───────────────────────────┬────────────────┘
          │ ArenaSnapshot (immutable) │ Channel<GameEvent>
          ▼                           ▼
 ┌──────────────────┐        ┌──────────────────────┐
 │   Broadcaster    │        │  Persistence Worker  │
 │ IHubContext,     │        │ Redis (leaderboard)  │
 │ deltas per tick  │        │ PostgreSQL (history) │
 └──────────────────┘        └──────────────────────┘
```

The central rule is that only the simulation thread ever mutates game state. The hub only validates and enqueues commands. The broadcaster and the spectator API only read published snapshots. The persistence worker only consumes events. Because the arena has a single writer, the core needs no locks.

## Game Rules

These rules are specified up front so the code has nothing to guess.

**Arena and bots.** The arena is a 32×32 grid. Each bot spawns on a random empty tile with 100 HP. Each bot gets one action per tick; if it sends several within a tick, the last one wins.

**Tick phases.** Each tick, the simulation runs these phases in order:

1. **Drain.** Read all queued commands.
2. **Movement.** Resolve all moves simultaneously. If two or more bots target the same tile, none of them move. Bots trying to swap tiles are also blocked.
3. **Combat.** Resolve attacks simultaneously against post-movement positions. `Attack(direction)` deals 25 damage to the bot on the adjacent tile in that direction, with no diagonals. Two bots that attack each other both take damage.
4. **Deaths.** Bots at 0 HP die. The attacker that dealt the final blow gets the kill; if several did, each gets credit.
5. **Respawns and power-ups.** Dead bots respawn after 60 ticks (3 seconds). Every 100 ticks, a power-up spawns on an empty tile. A heal restores 25 HP, capped at 100. A damage boost doubles damage for 40 ticks. A bot picks up a power-up by moving onto it.
6. **Publish.** Emit a new snapshot and the tick's events.

**Matches.** A match lasts 5 minutes (6,000 ticks). The bot with the most kills wins, with fewest deaths as the tiebreak. A new match starts automatically afterward.

## Hub Contract

The hub uses typed methods instead of chat-style string commands. Client to server, there are three calls: `Join(string botName)`, `Move(Direction dir)`, and `Attack(Direction dir)`. Server to client, there are four messages:

Each connected player-owned console app may control up to 10 entities. The hub
validates that actions target entities owned by that client.

- `OnTick(TickDelta delta)` carries the changed entities only.
- `OnDeath(DeathInfo info)` reports a kill.
- `OnLeaderboard(LeaderboardEntry[] top5)` is sent every 2 seconds.
- `OnMatchEnded(MatchResult result)` reports the outcome.

Bots authenticate with a simple JWT tied to a player account. A disconnected bot can rejoin as the same entity within 10 seconds before it is removed.
## Events

`Arena.Step` returns events alongside the snapshot. The snapshot shows the current state; events record what happened, such as who killed whom, which the state alone cannot show. Events are immutable records in `Arena.Contracts`, carry their tick, and are emitted in phase order so replays stay deterministic.

- `MatchStarted(MatchId, Seed)` begins a match.
- `EntityJoined(EntityId, PlayerId, X, Y)` places a new bot.
- `EntityRemoved(EntityId)` follows an expired rejoin window.
- `PowerUpPicked(EntityId, Type)` reports a pickup.
- `Kill(VictimId, KillerIds)` reports a death and every credited attacker.
- `Respawn(EntityId, X, Y)` returns a bot to the map.
- `PowerUpSpawned(Type, X, Y)` places a power-up.
- `MatchEnded(MatchId, Result)` reports the outcome.

Moves and damage are not events, since the snapshot already shows them.
## Tech Stack

| Concern | Choice |
|---|---|
| Real-time transport | ASP.NET Core SignalR with MessagePack protocol |
| Simulation loop | `BackgroundService` + `PeriodicTimer` |
| Command and event queues | `System.Threading.Channels` |
| Leaderboard | Redis sorted sets (`ZINCRBY`, `ZRANGE … REV WITHSCORES`) |
| History | PostgreSQL via EF Core (or Dapper for bulk inserts) |
| Bot clients | .NET console app using `Microsoft.AspNetCore.SignalR.Client` |
| Observability | OpenTelemetry metrics and traces, viewed in .NET Aspire dashboard |
| Local environment | Docker Compose (or Aspire AppHost) for Redis and PostgreSQL |

## Data Model

PostgreSQL holds four tables:

- `players` (id, name, created_at)
- `matches` (id, started_at, ended_at, seed)
- `match_participants` (match_id, player_id, kills, deaths, final_rank)
- `kill_events` (match_id, tick, killer_id, victim_id)

Kill events are written in batches by the persistence worker, never from the tick thread. Storing the RNG seed per match makes any match replayable.

Redis holds `leaderboard:global` and `leaderboard:match:{id}` as sorted sets keyed by player id.

## Build Phases

**Phase 1: Simulation core (no networking).** Build the grid, entities, command types, and the tick phases as a pure class: `Arena.Step(commands) → (snapshot, events)`. Write unit tests covering movement conflicts, simultaneous attacks, respawn timing, and power-up pickup, all with a seeded RNG. The phase is done when every rule above has a passing test.

**Phase 2: Hosting and spectating.** Wrap the arena in a `BackgroundService` driven by `PeriodicTimer`, fed by a `Channel<GameCommand>`. Add the `/arena/state` minimal API, which renders the latest snapshot as ASCII, plus a debug endpoint for injecting test commands. The phase is done when you can drive bots by hand and watch the map change in a browser.

b
**Phase 3: SignalR and bot clients.** Add `ArenaHub` with validation and per-tick rate limiting, plus the broadcaster that uses `IHubContext` with full-state sends at first. Then build the bot console app with two strategies: a random walker and a "hunter" that moves toward the nearest enemy and attacks. Can identify enemy entities as `var enemyEntities = snapshot.Entities
    .Where(entity => entity.PlayerId != myPlayerId);`. Allow each player-owned console app to connect and control up to 10 entities, so independently written clients can fight in the same arena. The phase is done when 20 bot instances fight continuously for a full match.

**Phase 4: Persistence and leaderboard.** Add method to create player accounts and verify using jwt. Add the event channel, the persistence worker, Redis leaderboard updates, the 2-second top-5 broadcast, and match records in PostgreSQL. Add reconnect handling. The phase is done when match results and the leaderboard survive a server restart.

**P4.1**: Add echo of rules on first connection to client (configurable using config.json) and powerups. Better client display of state and leaderboard and stuff (maybe make claude  do UI? Dunno)

**Phase 5: Measure, then optimize.** Instrument tick duration (p50/p99), command queue depth, connected bots, and outbound messages per second. Load-test with 100, then 500 bots. Only then add delta encoding, MessagePack, and optional interest management, where each bot receives only entities within a radius. The phase is done when p99 tick time stays under 10 ms at your target bot count.

## Testing Strategy

Unit tests cover `Arena.Step` directly, since it is pure and deterministic. A replay test runs a recorded command log with a known seed and asserts that the final state hash matches. Integration tests use `WebApplicationFactory` with SignalR clients in-process, plus Testcontainers for Redis and PostgreSQL. A small load harness launches N bot clients and reports tick timings.
## Project Setup

Start with a class library, not ASP.NET Core. Add projects per phase. Target .NET 10.

**Phase 1: rules + tests**

    ```bash
    dotnet new sln -n HeadlessArena
    dotnet new classlib -n Arena.Contracts -o src/Arena.Contracts
    dotnet new classlib -n Arena.Core -o src/Arena.Core
    dotnet new xunit -n Arena.Core.Tests -o tests/Arena.Core.Tests
    dotnet add src/Arena.Core reference src/Arena.Contracts
    dotnet add tests/Arena.Core.Tests reference src/Arena.Core
    dotnet sln add src/Arena.Contracts src/Arena.Core tests/Arena.Core.Tests
    ```

**Phase 2: server** (SignalR is built in, no package needed)

    ```bash
    dotnet new web -n Arena.Server -o src/Arena.Server
    dotnet add src/Arena.Server reference src/Arena.Core src/Arena.Contracts
    dotnet sln add src/Arena.Server
    ```

**Phase 3: bot client**

    ```bash
    dotnet new console -n Arena.Bot -o src/Arena.Bot
    dotnet add src/Arena.Bot reference src/Arena.Contracts
    dotnet add src/Arena.Bot package Microsoft.AspNetCore.SignalR.Client
    dotnet sln add src/Arena.Bot
    ```

**Phase 5: MessagePack** (keep JSON until then for readable debugging)

    ```bash
    Package: Microsoft.AspNetCore.SignalR.Protocols.MessagePack
    Add .AddMessagePackProtocol() on server and client.
    ```

## Stretch Goals

Once the core works, possible extensions include:

- **Multiple rooms.** Run one simulation per room, then scale out with the Redis backplane, assigning rooms to servers.
- **Fog of war.** Bots only see nearby tiles, which makes strategy more interesting.
- **Replay viewer.** An endpoint that replays a stored match tick by tick from its seed and command log.
- **Pluggable bot strategies.** Bots loaded from separate assemblies, so you can run strategy tournaments.
- **WPF client**- for players to interact with, replacement of Arena.Bot
- **TODO (Post-MVP): Skill-based global leaderboard & match winner review.** Replace cumulative kills on the global leaderboard (which rewards uptime/grinding) with **Elo / Glicko-2** (from match placement) or **Match Wins + minimum-games Bayesian win rate**—do not use raw K/D ratio as the ranking metric. Display `Kills`, `Deaths`, and `K/D` as supporting stats. Also revisit `ArenaObject.GetWinner()` (currently `Kills → Deaths → PlayerId`): replace the `PlayerId` tie-breaker (which favors older accounts) with a fairer tie-breaker (e.g., total damage dealt or a draw), and consider whether per-match scoring should normalize for spawned bot count.

If you'd like, I can start with Phase 1 and write the `Arena.Step` implementation along with its first set of tests.
