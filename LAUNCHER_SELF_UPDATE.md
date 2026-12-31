# Launcher self-update deployment

The end-user launcher is published as a self-contained Windows x64 single-file executable. Users only need to download `WoWLauncher.exe` once and keep it beside `Wow.exe`.

## One-command release publishing

From the repository root, run:

```powershell
.\Publish-Launcher.ps1
```

The script automatically:

1. Reads the configured version from both publish project files (currently 2.3.0.0) and requires them to match. It does not increment the version.
2. Publishes the main launcher as a self-contained, single-file Windows x64 executable.
3. Publishes the temporary updater helper with the same version.
4. Copies both EXEs into the repository-root `GOODTOGO` folder.
5. Calculates the SHA-256 hash of the staged `WoWLauncher.exe`.
6. Generates `GOODTOGO\version.txt` with the version on line 1 and the SHA-256 hash on line 2.

The script stops if either publish fails, checks that both output files exist, and restores the project version files if publishing or staging fails. It only replaces these three generated files inside `GOODTOGO`: `WoWLauncher.exe`, `WoWLauncher.Updater.exe`, and `version.txt`. Other files in that folder are left alone.

After a successful run, upload the three files from `GOODTOGO` to:

```
/utility/downloads/Launcher/
```

Upload both EXE files first and `version.txt` last. The manifest is the signal that tells installed launchers a new version is available.

## Manual publish commands

If you need to publish without incrementing the version, use:

```powershell
dotnet publish .\WoWLauncher\WoWLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
dotnet publish .\WoWLauncher.Updater\WoWLauncher.Updater.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## Publish output locations

Main launcher:

```
WoWLauncher\bin\Release\net6.0-windows\win-x64\publish\WoWLauncher.exe
```

Updater helper:

```
WoWLauncher.Updater\bin\Release\net6.0-windows\win-x64\publish\WoWLauncher.Updater.exe
```

## Patch server layout

```
/utility/downloads/Launcher/
  version.txt
  WoWLauncher.exe
  WoWLauncher.Updater.exe
```

The launcher update URLs are:

- `https://worldofimmortality.com/utility/downloads/Launcher/version.txt`
- `https://worldofimmortality.com/utility/downloads/Launcher/WoWLauncher.exe`
- `https://worldofimmortality.com/utility/downloads/Launcher/WoWLauncher.Updater.exe`

## Version manifest format

`version.txt` contains exactly two values on separate lines:

1. The launcher version, matching the version in `WoWLauncher.csproj`.
2. The SHA-256 hash of the exact uploaded `WoWLauncher.exe` (64 hexadecimal characters).

The release script generates this file automatically. To calculate the hash manually:

```powershell
(Get-FileHash .\GOODTOGO\WoWLauncher.exe -Algorithm SHA256).Hash
```

## Update behavior

- The update check runs asynchronously and does not block the launcher UI.
- If the update server is unavailable, the launcher continues normally.
- The downloaded launcher is SHA-256 verified before replacement.
- A temporary helper waits for the running launcher to exit, replaces the EXE, and starts the updated launcher.
- The old EXE is retained as a backup until the replacement starts.
- The helper and downloaded update are stored under the Windows temporary directory and cleaned up after replacement.
- Update diagnostics are written to `%TEMP%\WoILauncher-update.log`.

The launcher is designed to be placed beside `Wow.exe`, as required by the existing game-launching and patching workflow. The application manifest requests `requireAdministrator`, so Windows displays a UAC consent prompt when the launcher starts. The temporary updater is launched by the elevated launcher and performs the executable replacement with the same elevated permissions.


## Remote News and Events feeds

The launcher loads these two public JSON files independently at startup:

- `https://worldofimmortality.com/launcher/news.json`
- `https://worldofimmortality.com/launcher/events.json`

Upload the example files from `Feed-Examples\` to the website's public `/launcher/` directory. Keep the JSON root keys exactly as `news` and `events`, respectively. Each entry supports:

- `title`: announcement or event title; clickable when a valid HTTP/HTTPS `link` is supplied.
- `description`: short supporting text.
- `link`: optional destination URL.

The launcher displays up to three entries in each panel. It uses separate caches under the current Windows user's Local AppData folder and falls back to each feed's own cache when that feed cannot be downloaded. Each request has a five-second timeout, and feed failures do not block launcher startup.
