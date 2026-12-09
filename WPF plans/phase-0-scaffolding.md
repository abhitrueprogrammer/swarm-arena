# Phase 0: Project & Solution Scaffolding

## Existing Baseline
- `src/Arena.Desktop/Arena.Desktop.csproj` (`net10.0-windows`, `UseWPF=true`, `WinExe`) already exists in `HeadlessArena.slnx` with `CommunityToolkit.Mvvm` (`8.4.2`), `Microsoft.AspNetCore.SignalR.Client` (`10.0.15`), `Microsoft.Extensions.DependencyInjection` (`10.0.15`), `Microsoft.Extensions.Http` (`10.0.15`), and `<ProjectReference>`s to `Arena.Contracts` and `Arena.Bot.Core`.
- `src/Arena.Desktop/App.xaml.cs` already builds a `ServiceProvider` and resolves `MainWindow`.

## Tasks

1. **Create `tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj` and register in `HeadlessArena.slnx`**
   ```powershell
   dotnet new xunit -n Arena.Desktop.Tests -o tests/Arena.Desktop.Tests -f net10.0
   Remove-Item tests/Arena.Desktop.Tests/UnitTest1.cs
   # In tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj: set <TargetFramework>net10.0-windows</TargetFramework> and <UseWPF>true</UseWPF>
   dotnet add tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj reference src/Arena.Desktop/Arena.Desktop.csproj
   dotnet add tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj package coverlet.collector -v 6.0.4
   dotnet add tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj package Microsoft.NET.Test.Sdk -v 17.14.1
   dotnet add tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj package xunit -v 2.9.3
   dotnet add tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj package xunit.runner.visualstudio -v 3.1.4
   dotnet sln HeadlessArena.slnx add tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj
   ```

2. **Keep default WPF light-mode controls (skip custom dark theme)**
   - Use standard WPF system styles for `Button`, `ComboBox`, `TextBox`, and `ScrollBar` (no custom `ControlTemplate`s or `DarkArenaTheme.xaml`).
   - Add only minimal semantic `SolidColorBrush` resources in `App.xaml` (or per-view) if shared across status badges/banners (e.g., Connected `#16A34A`, Reconnecting `#D97706`, Disconnected `#DC2626`).

3. **Harden `src/Arena.Desktop/App.xaml.cs` startup**
   - Hook `DispatcherUnhandledException`, `AppDomain.CurrentDomain.UnhandledException`, and `TaskScheduler.UnobservedTaskException` before showing `MainWindow` so background exceptions surface cleanly rather than crashing silently.

## Verification
- `dotnet build HeadlessArena.slnx` succeeds with 0 errors.
- `dotnet test HeadlessArena.slnx` runs `Arena.Core.Tests` + `Arena.Desktop.Tests` cleanly.
- `dotnet run --project src/Arena.Desktop` opens the empty `MainWindow` without unhandled exceptions.
