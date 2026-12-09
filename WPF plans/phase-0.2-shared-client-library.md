# Phase 0.2: Shared Client Library Scaffolding (`Arena.Client`)

## Goal
Create `src/Arena.Client` (`net10.0`) before Phase 1 so `Arena.Desktop` (`net10.0-windows`) and `Arena.Bot.Worker` (`net10.0`) share authentication and SignalR hub transport while keeping `Arena.Bot.Core` free of network/auth dependencies.

## Tasks

1. **Create `src/Arena.Client` and register in `HeadlessArena.slnx`**
   ```powershell
   dotnet new classlib -n Arena.Client -o src/Arena.Client -f net10.0
   Remove-Item src/Arena.Client/Class1.cs
   dotnet add src/Arena.Client/Arena.Client.csproj reference src/Arena.Contracts/Arena.Contracts.csproj
   dotnet add src/Arena.Client/Arena.Client.csproj package Microsoft.AspNetCore.SignalR.Client -v 10.0.15
   dotnet add src/Arena.Client/Arena.Client.csproj package Microsoft.Extensions.Http -v 10.0.15
   dotnet add src/Arena.Client/Arena.Client.csproj package Microsoft.Extensions.Logging.Abstractions -v 10.0.15
```

2. **Wire `Arena.Desktop` to `Arena.Client`**
   ```powershell
   dotnet add src/Arena.Desktop/Arena.Desktop.csproj reference src/Arena.Client/Arena.Client.csproj
   ```

3. **Create `tests/Arena.Client.Tests` and register in `HeadlessArena.slnx`**
   ```powershell
   dotnet new xunit -n Arena.Client.Tests -o tests/Arena.Client.Tests -f net10.0
   Remove-Item tests/Arena.Client.Tests/UnitTest1.cs
   dotnet add tests/Arena.Client.Tests/Arena.Client.Tests.csproj reference src/Arena.Client/Arena.Client.csproj
   dotnet add tests/Arena.Client.Tests/Arena.Client.Tests.csproj package coverlet.collector -v 6.0.4
   dotnet add tests/Arena.Client.Tests/Arena.Client.Tests.csproj package Microsoft.NET.Test.Sdk -v 17.14.1
   dotnet add tests/Arena.Client.Tests/Arena.Client.Tests.csproj package xunit -v 2.9.3
   dotnet add tests/Arena.Client.Tests/Arena.Client.Tests.csproj package xunit.runner.visualstudio -v 3.1.4
   dotnet sln HeadlessArena.slnx add tests/Arena.Client.Tests/Arena.Client.Tests.csproj
   ```

## Verification
- `dotnet build HeadlessArena.slnx` succeeds with 0 errors.
- `dotnet test HeadlessArena.slnx` runs `Arena.Core.Tests`, `Arena.Client.Tests`, and `Arena.Desktop.Tests` cleanly.
