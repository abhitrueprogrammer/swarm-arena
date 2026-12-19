
## Ways to play: 

The long-term goal is to let multiple players compete with their own bot
strategies. Each player runs a console application that connects to the arena
and controls up to 10 entities. Two or more console applications can therefore
bring separate swarms into the same match.

The server remains authoritative: clients choose actions, but the server
validates ownership, applies rate limits, and runs the simulation. Strategies
run in the player's console application; player code is not uploaded to or
executed by the server.

The built-in strategies will include a random walker and a hunter. Players can
also implement custom strategies against the same client contract and compete
with them.

0. Install prereqs:
```bash
   dotnet restore
```
Migrate DB
```
dotnet ef database update
```
1. How to run server:
Run redis:
`docker compose up -d`

Run server with: 
`dotnet run --project src/Arena.Server`

## Play game: 
2. Run your client:
  `dotnet run --project src/Arena.Bot.Worker -- --Auth:Email=bot2@arena.local --Auth:Password=Passw0rd!`

  `dotnet run --project src/Arena.Desktop`

## Debug:

2. Join player with:
```bash
curl -X POST http://localhost:5030/api/debug/commands \
  -H "Content-Type: application/json" \
  -d '{
    "type": "Join",
    "playerId": 1
  }'
```

3. Move yourself right:
```bash
curl -X POST http://localhost:5030/api/debug/commands \
  -H "Content-Type: application/json" \
  -d '{
    "type": "Move",
    "entityId": 0,
    "direction": "Right"
  }'
```

4. Attack upward:

```bash
curl -X POST http://localhost:5030/api/debug/commands \
  -H "Content-Type: application/json" \
  -d '{
    "type": "Attack",
    "entityId": 0,
    "direction": "Up"
  }'
```

5. Disconnect player:
```bash

curl -X POST http://localhost:5030/api/debug/commands \
  -H "Content-Type: application/json" \
  -d '{
    "type": "Disconnect",
    "playerId": 1
  }'

```

6. Read the current state of the grid
```bash
curl http://localhost:5030/api/state
```
