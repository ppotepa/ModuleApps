param([string]$Build='out-v4',[switch]$Live)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Split-Path $PSScriptRoot)
try {
    dotnet build NEO.Watch.slnx -c Release -m:4 -nr:false -p:UseSharedCompilation=false
    dotnet hosts/AppHost/bin/Release/net10.0/AppHost.dll --Export public
    dotnet tests/ModuleTests/bin/Release/net10.0/ModuleTests.dll
    python tests/Boundaries.py
    npm --prefix modules/Dashboard ci --no-fund --no-audit
    npm --prefix modules/Dashboard run build
    dotnet publish hosts/AppHost -c Release --no-restore -o $Build -m:4 -nr:false -p:UseSharedCompilation=false
    python tests/Regression.py $Build
    & "$PSScriptRoot/Smoke.ps1" -Build $Build
    & "$PSScriptRoot/Smoke.ps1" -Build $Build -IPC
    if($Live){ & "$PSScriptRoot/Smoke.ps1" -Build $Build -Live }
} finally { Pop-Location }
