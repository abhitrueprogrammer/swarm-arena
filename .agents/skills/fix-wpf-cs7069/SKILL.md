---
name: fix-wpf-cs7069
description: >-
  Fixes WPF CS7069 errors such as "Reference to type 'DependencyObject' claims it is defined in 'WindowsBase', but it could not be found"
  by clearing outdated WPF obj directories and stale *_wpftmp* artifacts, then restoring and rebuilding the WPF projects.
  Use when encountering CS7069 or stale WindowsBase/WPF reference errors in this repository.
---

# Fix WPF CS7069 Errors

Clears stale WPF intermediate build artifacts (`obj/` and `*_wpftmp*` files) left behind by interrupted or failed WPF builds, then restores and rebuilds the WPF projects.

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

2. **Delete the `obj` directories for the WPF projects**:

   ```powershell
   $targets = @('src\Arena.Desktop\obj', 'tests\Arena.Desktop.Tests\obj')
   foreach ($t in $targets) {
       if (Test-Path $t) {
           Remove-Item -Path $t -Recurse -Force
       }
   }
   ```

   If step 1 found additional `<UseWPF>true</UseWPF>` projects, delete their `obj` directories as well.

3. **Restore and rebuild the WPF projects**:

   ```powershell
   dotnet build src\Arena.Desktop\Arena.Desktop.csproj --no-incremental
   if ($LASTEXITCODE -eq 0) {
       dotnet build tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj --no-incremental
   } else {
       dotnet restore tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj
   }
   ```

   Do **not** edit source files to fix unrelated compile errors unless explicitly asked (per `Agent.md`).

4. **Clean up leftover `*_wpftmp*` files if the build failed**:

   When a WPF build fails on a compile error, MSBuild leaves new `*_wpftmp*` files behind in `obj/`. Remove only those files so the freshly restored NuGet files (`project.assets.json`, `*.nuget.*`) stay intact:

   ```powershell
   Get-ChildItem -Recurse -Filter '*wpftmp*' -Force | Remove-Item -Force
   ```

## Validation

- Confirm `CS7069` no longer appears in the build output.
- Confirm zero stale `*_wpftmp*` files remain:

  ```powershell
  (Get-ChildItem -Recurse -Filter '*wpftmp*' -Force).Count
  ```

- If the build failed on unrelated errors (e.g., syntax errors in `.xaml.cs`), report them to the user and note that the `obj/` cleanup and restore still completed.
- Ask the user to verify in their editor that the `CS7069` diagnostic is cleared.
