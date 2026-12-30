param(
    [string]$Version,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    if (-not $Version) {
        [xml]$props = Get-Content "Directory.Build.props"
        $Version = $props.Project.PropertyGroup.Version
    }

    if (-not $Version) {
        throw "Could not determine Version. Pass -Version explicitly or set it in Directory.Build.props."
    }

    $artifactsDir = Join-Path $repoRoot "artifacts"
    $stagingDir = Join-Path $artifactsDir "staging"

    if (-not $SkipTests) {
        dotnet test -c Release
        if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
    }

    if (Test-Path $artifactsDir) {
        Remove-Item $artifactsDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $stagingDir | Out-Null

    $targets = @(
        @{ Name = "desktop"; Project = "src/Arena.Desktop";    Rid = "win-x64"   },
        @{ Name = "server";  Project = "src/Arena.Server";     Rid = "win-x64"   },
        @{ Name = "server";  Project = "src/Arena.Server";     Rid = "linux-x64" },
        @{ Name = "bot";     Project = "src/Arena.Bot.Worker"; Rid = "win-x64"   },
        @{ Name = "bot";     Project = "src/Arena.Bot.Worker"; Rid = "linux-x64" }
    )

    foreach ($t in $targets) {
        $bundleName = "swarm-arena-$($t.Name)-v$Version-$($t.Rid)"
        $outDir = Join-Path $stagingDir $bundleName
        $zipPath = Join-Path $artifactsDir "$bundleName.zip"

        Write-Host "Publishing $bundleName..."
        dotnet publish $t.Project `
            -c Release `
            -r $t.Rid `
            --self-contained true `
            -p:Version=$Version `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:SatelliteResourceLanguages=en `
            -p:DebugType=none `
            -p:DebugSymbols=false `
            -o $outDir
        if ($LASTEXITCODE -ne 0) { throw "Publish failed for $bundleName." }

        if ($t.Name -eq "desktop") {
            New-Item -ItemType Directory -Path (Join-Path $outDir "plugins") -Force | Out-Null
        }

        Compress-Archive -Path "$outDir\*" -DestinationPath $zipPath
    }

    Remove-Item $stagingDir -Recurse -Force
    Write-Host "Done. Zips written to $artifactsDir"
}
finally {
    Pop-Location
}
