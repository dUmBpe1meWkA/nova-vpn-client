Param(
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$appProject = Join-Path $root "src\MyVpn.App\MyVpn.App.csproj"
$diagnosticsProject = Join-Path $root "src\MyVpn.Diagnostics\MyVpn.Diagnostics.csproj"
$output = Join-Path $root "publish\$Runtime"
$diagnosticsOutput = Join-Path $output "diagnostics"

Write-Host "Publishing $appProject -> $output" -ForegroundColor Cyan
dotnet publish $appProject -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -o $output

Write-Host "Publishing $diagnosticsProject -> $diagnosticsOutput" -ForegroundColor Cyan
dotnet publish $diagnosticsProject -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -o $diagnosticsOutput

Write-Host "Done." -ForegroundColor Green
Write-Host "App: $output\MyVpnClient.exe" -ForegroundColor Green
Write-Host "Diagnostics: $diagnosticsOutput\MyVpn.Diagnostics.exe --self-test" -ForegroundColor Green
Write-Host "On first launch the app will prepare runtime tools under %AppData%\NovaVPN\tools and data under %LocalAppData%\MyVpnClient" -ForegroundColor Yellow
