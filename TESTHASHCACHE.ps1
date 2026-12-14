$url = "https://worldofimmortality.com/utility/downloads/Launcher/WoWLauncher.exe?nocache=$([guid]::NewGuid().ToString())"
$file = "$env:TEMP\WoWLauncher-cache-test.exe"

$response = Invoke-WebRequest -Uri $url -OutFile $file -PassThru

Write-Host "`nHTTP Status: $($response.StatusCode)"
Write-Host "Downloaded Size: $((Get-Item $file).Length)"
Write-Host "SHA256:"
(Get-FileHash $file -Algorithm SHA256).Hash

Write-Host "`nResponse Headers:"
$response.Headers