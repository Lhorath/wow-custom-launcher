$base = "https://worldofimmortality.com/utility/downloads/Launcher"
$tempExe = "$env:TEMP\WoWLauncher-server-check.exe"

Write-Host "`n===== LOCAL RELEASE =====" -ForegroundColor Cyan

if (Test-Path ".\GOODTOGO\WoWLauncher.exe") {
    Write-Host "Local EXE hash:"
    (Get-FileHash ".\GOODTOGO\WoWLauncher.exe" -Algorithm SHA256).Hash
} else {
    Write-Host "GOODTOGO\WoWLauncher.exe NOT FOUND" -ForegroundColor Red
}

if (Test-Path ".\GOODTOGO\version.txt") {
    Write-Host "`nLocal version.txt:"
    Get-Content ".\GOODTOGO\version.txt"
} else {
    Write-Host "GOODTOGO\version.txt NOT FOUND" -ForegroundColor Red
}

Write-Host "`n===== SERVER MANIFEST =====" -ForegroundColor Cyan
Invoke-WebRequest "$base/version.txt" -OutFile "$env:TEMP\WoI-server-version.txt"
Get-Content "$env:TEMP\WoI-server-version.txt"

Write-Host "`n===== SERVER EXE =====" -ForegroundColor Cyan
Invoke-WebRequest "$base/WoWLauncher.exe" -OutFile $tempExe
Write-Host "Downloaded server EXE hash:"
(Get-FileHash $tempExe -Algorithm SHA256).Hash

Write-Host "`nDiagnostic complete."