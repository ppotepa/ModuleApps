param([string]$Build='out-v4',[switch]$Live)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Split-Path $PSScriptRoot)
try {
    dotnet build platform/ModuleApps.slnx -c Release -m:4 -nr:false
    dotnet build NEO.Watch.slnx -c Release -m:4 -nr:false -p:UseSharedCompilation=false
    dotnet hosts/AppHost/bin/Release/net10.0/AppHost.dll --Export public
    dotnet tests/ModuleTests/bin/Release/net10.0/ModuleTests.dll
    python tests/Boundaries.py
    python tests/CliTests.py
    python tools/ModuleApps.Cli/moduleapps.py validate
    dotnet publish samples/Stockroom/Stockroom -c Release -o "${Build}-stockroom" -m:4 -nr:false
    python tests/Stockroom.py "${Build}-stockroom"
    npm --prefix modules/Dashboard ci --no-fund --no-audit
    npm --prefix modules/Dashboard run build
    dotnet publish hosts/AppHost -c Release --no-restore -o $Build -m:4 -nr:false -p:UseSharedCompilation=false
    python tests/Regression.py $Build
    python tests/Delivery.py $Build
    & "$PSScriptRoot/Smoke.ps1" -Build $Build
    & "$PSScriptRoot/Smoke.ps1" -Build $Build -IPC
    & "$PSScriptRoot/Smoke.ps1" -Build $Build -Direct
    if($Live){ & "$PSScriptRoot/Smoke.ps1" -Build $Build -Live }
} finally { Pop-Location }
