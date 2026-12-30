# Contributing to Swarm Arena

Thanks for taking the time to contribute! Every thoughtful bug report, documentation improvement, and code change makes this project better.

Repository: [Swarm Arena](https://github.com/abhitrueprogrammer/swarm-arena).

Target branch: `main`.

## Development setup

1. Fork the repository and clone your fork.
2. Create a branch for your change.
3. Install prerequisites:
   - [Docker](https://www.docker.com/)
   - [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (see [`global.json`](./global.json))
4. Restore dependencies:
   ```bash
   dotnet restore
   ```
5. Start [Redis](https://redis.io/) (port `6379`) and the server:
   ```bash
   docker compose up -d
   dotnet run --project src/Arena.Server
   ```
6. Run the client (and optional bots):
   ```bash
   dotnet run --project src/Arena.Desktop
   dotnet run --project src/Arena.Bot.Worker -- --Auth:Email=bot2@arena.local --Auth:Password=Passw0rd!
   ```
   You can run as many bots as you want by just changing the email to something unique.

## Testing your changes

Run the checks relevant to your change before opening a pull request:

```bash
dotnet test
```

Include a regression test when fixing a bug, and describe how you verified your changes.

## Reporting issues

Search existing issues first. For a bug report, include steps to reproduce, expected and actual behavior, and your environment. Discuss substantial changes before starting work.

## Pull requests

- Target the `main` branch and keep changes focused on a single concern.
- Explain what changed, why, and how you tested it.
- Keep code readable and maintainable; follow the conventions in [`AGENTS.md`](./AGENTS.md).

## Beyond code

Code is only one way to help. You can improve documentation, reproduce an issue, suggest clearer wording, or help someone get started.
