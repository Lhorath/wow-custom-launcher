# Launcher self-update deployment

The end-user launcher is published as a self-contained Windows x64 single-file executable. Users only need to download `WoWLauncher.exe` once and keep it beside `Wow.exe`.

## Publish the launcher

Run from the repository root:

```powershell
dotnet publish .\WoWLauncher\WoWLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

The published launcher is in:

```
WoWLauncher\bin\Release\net6.0-windows\win-x64\publish\WoWLauncher.exe
```

## Publish the temporary updater

The updater is only downloaded when a launcher update is available. It is not installed permanently on the player's computer.

```powershell
dotnet publish .\WoWLauncher.Updater\WoWLauncher.Updater.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

The published helper is in:

```
WoWLauncher.Updater\bin\Release\net6.0-windows\win-x64\publish\WoWLauncher.Updater.exe
```

## Patch server layout

Upload the two published executables and a version manifest to:

```
/utility/downloads/Launcher/
  version.txt
  WoWLauncher.exe
  WoWLauncher.Updater.exe

/Patch/
  realm.txt
  plist.txt
  Data/
    ...
```

The launcher update URLs are:

- `https://worldofimmortality.com/utility/downloads/Launcher/version.txt`
- `https://worldofimmortality.com/utility/downloads/Launcher/WoWLauncher.exe`
- `https://worldofimmortality.com/utility/downloads/Launcher/WoWLauncher.Updater.exe`

## Version manifest format

`version.txt` must contain exactly these two values on separate lines:

1. The launcher version, matching the version in `WoWLauncher.csproj`.
2. The SHA-256 hash of the uploaded `WoWLauncher.exe` (64 hexadecimal characters).

For the current project version:

```text
1.2.0.0
<64-character SHA-256 hash of WoWLauncher.exe>
```

Generate the hash after publishing:

```powershell
(Get-FileHash .\WoWLauncher\bin\Release\net6.0-windows\win-x64\publish\WoWLauncher.exe -Algorithm SHA256).Hash
```

Upload the exact EXE whose hash is in `version.txt`. When releasing a future version, increment `Version`, `AssemblyVersion`, and `FileVersion` in `WoWLauncher.csproj`, publish again, upload both executables, and update the manifest. Upload the new EXEs before publishing the new manifest so clients never see a version whose files are not yet available.

## Update behavior

- The update check runs asynchronously and does not block the launcher UI.
- If the update server is unavailable, the launcher continues normally.
- The downloaded launcher is SHA-256 verified before replacement.
- A temporary helper waits for the running launcher to exit, replaces the EXE, and starts the updated launcher.
- The old EXE is retained as a backup until the replacement starts.
- The helper and downloaded update are stored under the Windows temporary directory and cleaned up after replacement.

The launcher is designed to be placed beside `Wow.exe`, as required by the existing game-launching and patching workflow. The application manifest requests `requireAdministrator`, so Windows displays a UAC consent prompt when the launcher starts. The temporary updater is launched by the elevated launcher and performs the executable replacement with the same elevated permissions.
