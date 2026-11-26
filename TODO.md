<!-- 1. Power-ups are completely missing
The Phase 1 rules require:

Spawn every 100 ticks
Spawn only on an empty tile
Heal power-up restores 25 HP, capped at 100
Damage boost doubles damage
Boost expires after 40 ticks
Pickup occurs when moving onto the tile
PowerUpSpawned and PowerUpPicked events
None of this is implemented. It is explicitly still open in TODO.md:7. -->

<!-- This alone means Phase 1 is not complete. -->

  1. ArenaBroadcaster isn't registered in src/Arena.Server/Program.cs:24:
  ArenaWorker writes to publicationChannel, but nobody reads it. Add:
    builder.Services.AddHostedService<ArenaBroadcaster>();
  Otherwise clients never receive OnTick.
  2. ArenaStateStore isn't updated in src/Arena.Server/Services/ArenaWorker.cs:10-36:
  ArenaWorker never calls arenaStateStore.Set(...), so GET http://localhost:5030/api/state
  (src/Arena.Server/Controllers/State.cs:13-25) will always return 204 No Content and you won't be
  able to watch the grid.
  3. GridSnapshot can't be deserialized by SignalR on the client in
  src/Arena.Contracts/GridSnapshot.cs:14-27:
  Its constructor is internal, so System.Text.Json on the Arena.Bot.Worker client won't be able to
  construct GridSnapshot when OnTick arrives (it needs a public [JsonConstructor]).
  4. Event has no [JsonDerivedType] attributes in src/Arena.Contracts/Events.cs:3-6:
  Because OnTick sends IReadOnlyList<Event>, System.Text.Json will serialize/deserialize items as
  plain Event and drop EntityJoined properties—so events.OfType<EntityJoined>() in
  src/Arena.Bot.Worker/Worker.cs:22-24 won't match and no strategies will get assigned.

  Once those 4 are fixed, run:

    # Terminal 1 (Server)
    dotnet run --project src/Arena.Server
    
    # Terminal 2 (Client 1)
    dotnet run --project src/Arena.Bot.Worker -- --PlayerId=1
    
    # Terminal 3 (Client 2)
    dotnet run --project src/Arena.Bot.Worker -- --PlayerId=2

  And watch the ASCII map at http://localhost:5030/api/state (e.g., polling curl
  http://localhost:5030/api/state in a 4th terminal).

  Want me to apply those 4 fixes and verify with dotnet build / dotnet test?