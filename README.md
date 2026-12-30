
Allows matches between swarms of 10 bots belonging to each player on a 20tick server. Multiple people can join; and utilize the built in strategies and random powerups littered across the map to ensure most kills. Built in .NET with C#. 

## Key Features:
1. The server remains authoritative: clients choose actions, but the server
validates ownership, applies rate limits, and runs the simulation. Strategies
run in the player's console application; player code is not uploaded to or
executed by the server.

2. Strategies: Upto 10 fun bot strategies. Can easily add new strategies in the future with an interface that takes in current match state and gives its decision as move or attack. See `.src/Strats`. 

3. Clean split: New clients can be made easily. 2 clients `Bot.exe` and `GUI.exe` are included by default; they use `./src/Arena.Bot.Core` and `./src/Arena.Client` which ships libraries to make making a new Client easier.

4. Solid network code: Written with SignalR, Identity framework and protected concurrent code; ensuring a stable netcode and optimal performance. User data is put into db after a match; it remains authoritative and can recover the leaderboard after a full server crash. When crashed kill records and match info can still be recovered by inspecting the db, cleaned on server restart.

5. Protected Against Slop: Everything except `tests` is either written by a human or only accepted after careful review to ensure the code is well reviewed and maintainable.

## Screenshots:

1. Arena:  ![arena](./screenshots/arena.png)

2. Login: ![login window](./screenshots/login.png)

## Setup


## Dev instructions
I appreciate any PR or issue contribution. Read our `contributing.md`. 

### Pre requisites needed:
1. docker
2. dotnet 10.0 SDK

### Install prereqs:
```bash
   dotnet restore
```

### How to run server:
Run redis:
`docker compose up -d`

Run server with: 
`dotnet run --project src/Arena.Server`

### Running the client: 
1. Run the client:
```bash
  dotnet run --project src/Arena.Desktop
```

2. Run bots if needed:
  ```bash
  dotnet run --project src/Arena.Bot.Worker -- --Auth:Email=bot2@arena.local --Auth:Password=Passw0rd!
  ```
  You can run as many bots as you want by just changing the email to something unique

