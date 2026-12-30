# swarm-arena

Allows matches between swarms of 10 bots belonging to each player on a 20tick server. Multiple people can join; and utilize the built in strategies and random powerups littered across the map to ensure most kills. Built in [.NET](https://dotnet.microsoft.com/) with [C#](https://learn.microsoft.com/dotnet/csharp/).
## Demo

https://github.com/user-attachments/assets/9789b5e6-4abc-423b-a8be-9baf0fceaf4f

<sub>Also on [YouTube (1080p60)](https://youtu.be/i-HccVhR2Oc)</sub>

## Key Features
1. The server remains authoritative: clients choose actions, but the server
validates ownership, enforces entity caps, and runs the simulation. Strategies
run in the player's client application; player code is not uploaded to or
executed by the server.

2. Strategies: 12 built-in bot strategies, plus custom strategies loaded via plugins. 5 powerups to spice up the gameplay.

3. Clean split: New clients can be made easily. 2 clients [`Arena.Bot.Worker`](./src/Arena.Bot.Worker) and [`Arena.Desktop`](./src/Arena.Desktop) are included by default; they use [`./src/Arena.Bot.Core`](./src/Arena.Bot.Core) and [`./src/Arena.Client`](./src/Arena.Client) which ship libraries to make building new clients easier.

4. Solid network code: Written with [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction), [Identity framework](https://learn.microsoft.com/aspnet/core/security/authentication/identity), [Redis](https://redis.io/), and protected concurrent code; ensuring a stable netcode and optimal performance. Completed match data is saved to SQLite and remains authoritative, rebuilding the Redis leaderboard after a full server crash. Kill records flushed before a crash can be inspected in the db, and interrupted matches are marked aborted and cleaned on server restart.

5. Protected Against Slop: Everything except [`tests`](./tests) is either written by a human or only accepted after careful review to ensure the code is well reviewed and maintainable.

## Screenshots

### Arena
<img src="./screenshots/arena.png" alt="Arena gameplay window" width="100%" />

### Login
<img src="./screenshots/login.png" alt="Login window" width="420" />

## Setup

Download the latest zips from the [Releases](https://github.com/abhitrueprogrammer/swarm-arena/releases) page (no .NET runtime required).

### Play (Desktop client)
1. Download and unzip `swarm-arena-desktop-v<version>-win-x64.zip`.
2. Run `Arena.Desktop.exe` and connect to a running server URL.

### Run extra bots (optional)
1. Unzip `swarm-arena-bot-v<version>-<win-x64|linux-x64>.zip`.
2. Run:
   ```bash
   ./Arena.Bot.Worker --ServerUrl=http://localhost:5030 --Auth:Email=bot2@arena.local --Auth:Password=Passw0rd!
   ```
   Use a unique email per bot instance.

### Host a server
1. Start [Redis](https://redis.io/) (default: `localhost:6379`), or run `docker compose up -d` from this repo.
2. Unzip `swarm-arena-server-v<version>-<win-x64|linux-x64>.zip`.
3. Run:
   ```bash
   ./Arena.Server --ConnectionStrings:Redis=localhost:6379
   ```

## Adding Strategy plugins
**Prerequisite:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) installed (`dotnet --version`).
1. Copy [`examples/SampleBotPlugin`](./examples/SampleBotPlugin) to `examples/MyBot` and edit `Decide(...)` in [`SampleStrategy.cs`](./examples/SampleBotPlugin/SampleStrategy.cs). Change the class name to your strategy name.
2. Build:
   ```bash
   dotnet build examples\MyBot -c Release
   ```
3. Copy `examples\MyBot\bin\Release\net10.0\MyBot.dll` into the `plugins\` folder next to `Arena.Desktop.exe`.
4. Restart [`Arena.Desktop`](./src/Arena.Desktop).

## Dev instructions
We appreciate any PR or issue contribution. See [`CONTRIBUTING.md`](./CONTRIBUTING.md) for development setup and contribution steps.

## Fun ideas left on table
1. Player strats that coordinates all bots like an actual swarm. 1-click 10-bot loadout presets.
2. Custom strats using a UI custom script writer.
3. Skill based global leaderboard instead of kill feed
4. Fog of war, bots see only a few paces ahead, powerup to increase visibility. Also makes performance of server better.
5. Multiple rooms, supporting 1v1/custom rule per room.
6. Match replay viewer: Almost everything is deterministic (for a given seed), saving command log can replay the whole match in its entirety.
7. Actual spectator mode that lets the player spectate without login.
8. Echo rules of this server on connect using send message.
9. Only send delta of current grid and send using [MessagePack](https://msgpack.org/) instead of json.
10. Rate limiting etc to stop bad actors from overwhelming the server
11. top killer wears a crown and awards 2 kills on death. Shove or XLR8 powerups.
12. A usersettings.json loader that remember previously used email and server url.
13. Logout sends explicit disconnect bot instead of auto entity removal after 10 sec.

## License
Licensed under [GPL-3.0](./LICENSE) — free to use, modify, and sell, provided distributed derivative works remain under GPL-3.0.
