# Phase 0: Project & Solution Scaffolding

## Existing Baseline
- `src/Arena.Desktop/Arena.Desktop.csproj` (`net10.0-windows`, `UseWPF=true`, `WinExe`) already exists in `HeadlessArena.slnx` with `CommunityToolkit.Mvvm` (`8.4.2`), `Microsoft.AspNetCore.SignalR.Client` (`11.0.0`), `Microsoft.Extensions.DependencyInjection` (`11.0.0`), `Microsoft.Extensions.Http` (`11.0.0`), and `<ProjectReference>`s to `Arena.Contracts` and `Arena.Bot.Core`.
- `src/Arena.Desktop/App.xaml.cs` already builds a `ServiceProvider` and resolves `MainWindow`.

## Tasks

1. **Create `tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj` and register in `HeadlessArena.slnx`**
   - Target `net10.0-windows` (`<UseWPF>true</UseWPF>`) referencing `..\..\src\Arena.Desktop\Arena.Desktop.csproj`.
   - Add `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` (match `tests/Arena.Core.Tests/Arena.Core.Tests.csproj` versions).
   - Run `dotnet sln HeadlessArena.slnx add tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj`.

2. **Keep default WPF light-mode controls (skip custom dark theme)**
   - Use standard WPF system styles for `Button`, `ComboBox`, `TextBox`, and `ScrollBar` (no custom `ControlTemplate`s or `DarkArenaTheme.xaml`).
   - Add only minimal semantic `SolidColorBrush` resources in `App.xaml` (or per-view) if shared across status badges/banners (e.g., Connected `#16A34A`, Reconnecting `#D97706`, Disconnected `#DC2626`).

3. **Harden `src/Arena.Desktop/App.xaml.cs` startup**
   - Hook `DispatcherUnhandledException`, `AppDomain.CurrentDomain.UnhandledException`, and `TaskScheduler.UnobservedTaskException` before showing `MainWindow` so background exceptions surface cleanly rather than crashing silently.

## Verification
- `dotnet build HeadlessArena.slnx` succeeds with 0 errors.
- `dotnet test HeadlessArena.slnx` runs `Arena.Core.Tests` + `Arena.Desktop.Tests` cleanly.
- `dotnet run --project src/Arena.Desktop` opens the empty `MainWindow` without unhandled exceptions.
