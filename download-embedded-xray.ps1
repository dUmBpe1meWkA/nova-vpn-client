$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$assets = Join-Path $root "src\MyVpn.App\Assets\Embedded"
$zipPath = Join-Path $assets "xray.zip"

New-Item -ItemType Directory -Force -Path $assets | Out-Null

$url = "https://github.com/XTLS/Xray-core/releases/latest/download/Xray-windows-64.zip"
Write-Host "Downloading official Xray runtime..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $url -OutFile $zipPath
Write-Host "Saved to $zipPath" -ForegroundColor Green
