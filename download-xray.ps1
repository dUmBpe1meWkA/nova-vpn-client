$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$target = Join-Path $root 'vendor\xray'
$tempZip = Join-Path $env:TEMP 'xray-windows-64.zip'
$tempExtract = Join-Path $env:TEMP ('xray_extract_' + [guid]::NewGuid().ToString('N'))

New-Item -ItemType Directory -Force -Path $target | Out-Null
New-Item -ItemType Directory -Force -Path $tempExtract | Out-Null

$url = 'https://github.com/XTLS/Xray-core/releases/latest/download/Xray-windows-64.zip'
Write-Host "Downloading Xray from $url"
Invoke-WebRequest -Uri $url -OutFile $tempZip

Write-Host "Extracting to $tempExtract"
Expand-Archive -Path $tempZip -DestinationPath $tempExtract -Force

Write-Host "Copying files to $target"
Copy-Item -Path (Join-Path $tempExtract '*') -Destination $target -Recurse -Force

Remove-Item $tempZip -Force -ErrorAction SilentlyContinue
Remove-Item $tempExtract -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "Done. Files in: $target"
