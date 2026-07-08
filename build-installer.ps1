param(
    [string]$PublishDir = "publish\win-x64",
    [string]$InnoCompiler = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$publishPath = Join-Path $root $PublishDir
$iss = Join-Path $root 'MyVpnClient.iss'

if (-not (Test-Path $publishPath)) {
    throw "Publish directory not found: $publishPath. First run .\build-release.ps1."
}

if (-not (Test-Path $InnoCompiler)) {
    throw "ISCC.exe not found at: $InnoCompiler. Install Inno Setup 6 or pass -InnoCompiler <path>."
}

Write-Host "Compiling installer from $iss" -ForegroundColor Cyan
& $InnoCompiler $iss

if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Installer created in installer-output" -ForegroundColor Green
