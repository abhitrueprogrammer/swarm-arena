---
name: fix-wpf-cs7069
description: >-
  Fixes WPF CS7069 errors such as "Reference to type 'DependencyObject' claims it is defined in 'WindowsBase', but it could not be found"
  by clearing outdated WPF obj directories and stale *_wpftmp* artifacts, then restoring and rebuilding the WPF projects.
  Use when encountering CS7069 or stale WindowsBase/WPF reference errors in this repository.
---

# Fix WPF CS7069 Errors

Clears stale WPF build artifacts (`bin/`, `obj/`, `*_wpftmp*` files, and stale C# Dev Kit `.lscache` entries), then restores and rebuilds the WPF projects. Do **not** run `dotnet test`.

## Affected Projects

This repository's WPF projects (`<UseWPF>true</UseWPF>`, `net10.0-windows`):

- `src/Arena.Desktop/Arena.Desktop.csproj`
- `tests/Arena.Desktop.Tests/Arena.Desktop.Tests.csproj`

## Steps

Run in Windows PowerShell from the repository root (`D:\git\sexy_sexy_arena`).

1. **Locate WPF projects and stale `*_wpftmp*` files** (confirm no extra WPF projects were added):

   ```powershell
   Get-ChildItem -Recurse -Filter *.csproj |
     Select-String -Pattern '<UseWPF>true</UseWPF>' |
     Select-Object -ExpandProperty Path
   Get-ChildItem -Recurse -Filter '*wpftmp*' -Force |
     Select-Object -ExpandProperty FullName
   ```

2. **Delete `obj` and `bin` directories for the WPF projects, plus stale `.lscache` entries**:

   ```powershell
   $targets = @(
       'src\Arena.Desktop\obj',
       'src\Arena.Desktop\bin',
       'tests\Arena.Desktop.Tests\obj',
       'tests\Arena.Desktop.Tests\bin'
   )
   foreach ($t in $targets) {
       if (Test-Path $t) {
           Remove-Item -Path $t -Recurse -Force
       }
   }

   $pd = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet-projectdata'
   if (Test-Path $pd) {
       Get-ChildItem $pd -Recurse -File | Where-Object { $_.Length -lt 5000000 } | ForEach-Object {
           if (Select-String -Path $_.FullName -Pattern 'project=Arena\.Desktop(_.*_wpftmp)?\.csproj|project=Arena\.Desktop\.Tests\.csproj' -Quiet -ErrorAction SilentlyContinue) {
               Remove-Item -Path $_.FullName -Force
           }
       }
   }
   ```

   If step 1 found additional `<UseWPF>true</UseWPF>` projects, delete their `obj` and `bin` directories (and matching `.lscache` entries) as well.

3. **Restore and rebuild the WPF projects (do not run tests)**:

   ```powershell
   dotnet build src\Arena.Desktop\Arena.Desktop.csproj --no-incremental
   if ($LASTEXITCODE -eq 0) {
       dotnet build tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj --no-incremental
   } else {
       dotnet restore tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj
   }
   ```

   Do **not** run `dotnet test`, and do **not** edit source files to fix unrelated compile errors unless explicitly asked (per `Agent.md`).

4. **Clean up leftover `*_wpftmp*` files after the build**:

   MSBuild can leave `*_wpftmp*` files behind in `obj/` even when a WPF build succeeds (and always leaves them on failure). Remove only those files so the freshly restored NuGet files (`project.assets.json`, `*.nuget.*`) stay intact:

   ```powershell
   Get-ChildItem -Recurse -Filter '*wpftmp*' -Force | Remove-Item -Force
   ```

## Validation

- Confirm `CS7069` no longer appears in the build output.
- Confirm zero stale `*_wpftmp*` files remain:

  ```powershell
  (Get-ChildItem -Recurse -Filter '*wpftmp*' -Force).Count
  ```

- If the build failed on unrelated errors (e.g., syntax errors in `.xaml.cs`), report them to the user and note that the `bin/`/`obj/` cleanup and restore still completed.
- Ask the user to verify in their editor (reloading the window / restarting the language server if needed) that the `CS7069` diagnostic is cleared.
