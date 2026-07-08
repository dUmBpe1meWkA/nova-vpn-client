Param(
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$project = Join-Path $root "src\MyVpn.App\MyVpn.App.csproj"
$output = Join-Path $root "publish\$Runtime"

Write-Host "Publishing $project -> $output" -ForegroundColor Cyan

dotnet publish $project -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -o $output

Write-Host "Done." -ForegroundColor Green
Write-Host "On first launch the app will unpack embedded xray.zip into %LocalAppData%\MyVpnClient\vendor\xray" -ForegroundColor Yellow
