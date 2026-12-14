# Publishes both launcher executables, increments the patch version,
# generates the SHA-256 manifest, and stages release files in .\GOODTOGO.
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$repoRoot = $PSScriptRoot
$launcherProject = Join-Path $repoRoot "WoWLauncher\WoWLauncher.csproj"
$updaterProject = Join-Path $repoRoot "WoWLauncher.Updater\WoWLauncher.Updater.csproj"
$goodToGo = Join-Path $repoRoot "GOODTOGO"

$projects = @($launcherProject, $updaterProject)
foreach ($project in $projects) {
    if (-not (Test-Path -LiteralPath $project)) {
        throw "Project file not found: $project"
    }
}

function Get-ProjectVersion([string]$Path) {
    [xml]$xml = Get-Content -LiteralPath $Path -Raw
    $version = $xml.Project.PropertyGroup |
        ForEach-Object { $_.Version } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Select-Object -First 1
    if (-not $version) { throw "No <Version> found in $Path" }
    return [version]$version
}

$launcherVersion = Get-ProjectVersion $launcherProject
$updaterVersion = Get-ProjectVersion $updaterProject
if ($launcherVersion -ne $updaterVersion) {
    throw "Project versions do not match (launcher: $launcherVersion; updater: $updaterVersion). Align both project files before publishing."
}

# Automatically increment the revision so one script run creates the next release.
$newVersion = [version]::new($launcherVersion.Major, $launcherVersion.Minor, $launcherVersion.Build, ($launcherVersion.Revision + 1))
if ($launcherVersion.Revision -lt 0) {
    $newVersion = [version]::new($launcherVersion.Major, $launcherVersion.Minor, ($launcherVersion.Build + 1), 0)
}
$newVersionText = $newVersion.ToString(4)

Write-Host ""
Write-Host "Preparing World of Immortality Launcher $newVersionText" -ForegroundColor Cyan
Write-Host "Repository: $repoRoot"
Write-Host ""

$originalContents = @{}
try {
    foreach ($project in $projects) {
        $originalContents[$project] = Get-Content -LiteralPath $project -Raw
        $content = $originalContents[$project]
        foreach ($property in @("Version", "AssemblyVersion", "FileVersion")) {
            $pattern = "(?m)(<" + $property + ">)[^<]*(</" + $property + ">)"
            if ($content -notmatch $pattern) {
                throw "Missing <$property> in $project"
            }
            $regex = [regex]::new($pattern)
            $content = $regex.Replace($content, ('${1}' + $newVersionText + '${2}'), 1)
        }
        Set-Content -LiteralPath $project -Value $content -Encoding UTF8
    }

    Push-Location $repoRoot
    try {
        Write-Host "[1/4] Publishing launcher..." -ForegroundColor Yellow
        dotnet publish $launcherProject -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
        if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed with exit code $LASTEXITCODE." }

        Write-Host "[2/4] Publishing updater helper..." -ForegroundColor Yellow
        dotnet publish $updaterProject -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
        if ($LASTEXITCODE -ne 0) { throw "Updater publish failed with exit code $LASTEXITCODE." }
    }
    finally {
        Pop-Location
    }

    $launcherOutput = Join-Path $repoRoot "WoWLauncher\bin\Release\net6.0-windows\win-x64\publish\WoWLauncher.exe"
    $updaterOutput = Join-Path $repoRoot "WoWLauncher.Updater\bin\Release\net6.0-windows\win-x64\publish\WoWLauncher.Updater.exe"
    foreach ($file in @($launcherOutput, $updaterOutput)) {
        if (-not (Test-Path -LiteralPath $file)) {
            throw "Expected publish output is missing: $file"
        }
    }

    Write-Host "[3/4] Preparing GOODTOGO release folder..." -ForegroundColor Yellow
    New-Item -ItemType Directory -Path $goodToGo -Force | Out-Null

    # Remove only the three generated release artifacts; leave any other files alone.
    foreach ($name in @("WoWLauncher.exe", "WoWLauncher.Updater.exe", "version.txt")) {
        $destination = Join-Path $goodToGo $name
        if (Test-Path -LiteralPath $destination) {
            Remove-Item -LiteralPath $destination -Force
        }
    }

    Move-Item -LiteralPath $launcherOutput -Destination (Join-Path $goodToGo "WoWLauncher.exe") -Force
    Move-Item -LiteralPath $updaterOutput -Destination (Join-Path $goodToGo "WoWLauncher.Updater.exe") -Force

    $hash = (Get-FileHash -LiteralPath (Join-Path $goodToGo "WoWLauncher.exe") -Algorithm SHA256).Hash.ToUpperInvariant()
    @($newVersionText, $hash) | Set-Content -LiteralPath (Join-Path $goodToGo "version.txt") -Encoding ASCII

    Write-Host "[4/4] Verifying staged release..." -ForegroundColor Yellow
    $manifest = Get-Content -LiteralPath (Join-Path $goodToGo "version.txt")
    if ($manifest.Count -lt 2 -or $manifest[0].Trim() -ne $newVersionText -or $manifest[1].Trim() -ne $hash) {
        throw "Generated version.txt did not pass verification."
    }

    Write-Host ""
    Write-Host "SUCCESS: Launcher $newVersionText is ready." -ForegroundColor Green
    Write-Host "Release files are in: $goodToGo"
    Write-Host "SHA-256: $hash"
    Write-Host ""
    Write-Host "Upload these three files to /utility/downloads/Launcher/:"
    Write-Host "  WoWLauncher.exe"
    Write-Host "  WoWLauncher.Updater.exe"
    Write-Host "  version.txt  (upload this one LAST)"
    Write-Host ""
}
catch {
    Write-Host ""
    Write-Host "PUBLISH FAILED: $($_.Exception.Message)" -ForegroundColor Red
    # Restore project version files if publishing/staging failed.
    foreach ($project in $originalContents.Keys) {
        Set-Content -LiteralPath $project -Value $originalContents[$project] -Encoding UTF8
    }
    throw
}
