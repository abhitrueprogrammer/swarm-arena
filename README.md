0. Install prereqs:
```bash
   dotnet restore
```

1. How to run project:

`dotnet run --project src/Arena.Server`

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
