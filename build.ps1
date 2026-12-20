param(
    [switch]$Publish,
    [switch]$Run
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $Root

$DotnetExe = "dotnet"
$LocalDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if ((Test-Path $LocalDotnet) -and ((& $LocalDotnet --list-sdks 2>$null) -match "^8\.")) {
    $DotnetExe = $LocalDotnet
}

Write-Host "==> Using dotnet: $DotnetExe" -ForegroundColor DarkGray
Write-Host "==> 1. Running unit tests..." -ForegroundColor Cyan
& $DotnetExe test LightIme.sln -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($Publish) {
    Write-Host "==> 2. Publishing portable win-x64 release..." -ForegroundColor Cyan
    & $DotnetExe publish LightIme/LightIme.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "$Root\publish"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host "Published to: $Root\publish\LightIme.exe" -ForegroundColor Green
} else {
    Write-Host "==> 2. Building Release..." -ForegroundColor Cyan
    & $DotnetExe build LightIme/LightIme.csproj -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if ($Run) {
    Write-Host "==> 3. Launching LightIme..." -ForegroundColor Cyan
    if ($Publish -and (Test-Path "$Root\publish\LightIme.exe")) {
        Start-Process "$Root\publish\LightIme.exe"
    } else {
        Start-Process "$Root\LightIme\bin\Release\net8.0-windows\LightIme.exe"
    }
}
