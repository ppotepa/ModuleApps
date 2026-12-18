param([string]$Build='.test-release',[switch]$Live,[ValidateRange(1,128)][int]$Clients=64)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Split-Path $PSScriptRoot)
try {
    dotnet build platform/ModuleApps.slnx -c Release -m:4 -nr:false -warnaserror
    dotnet run --project tests/Runtime -c Release
    dotnet run --project tests/Automation -c Release
    & ./tools/Pack.ps1
    python tests/Packages.py
    dotnet publish samples/Stockroom/Stockroom -c Release -o "${Build}-stockroom" -m:4 -nr:false
    dotnet "${Build}-stockroom/Stockroom.dll" --Export samples/Stockroom/public
    python tests/Features.py "${Build}-stockroom"
    python tests/Replicas.py "${Build}-stockroom"
    python tests/Releases.py "${Build}-stockroom"
    python tests/Soak.py "${Build}-stockroom"
    dotnet publish tests/ReplicaLab -c Release -o "${Build}-lab" -m:4 -nr:false
    python tests/Resilience.py "${Build}-lab"
    python tests/Stockroom.py "${Build}-stockroom" --clients $Clients
    python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom validate
    python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom test Warehouse
    python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom test Warehouse/lookup --no-build
    Push-Location samples/NeoWatch
    try {
        dotnet build NEO.Watch.slnx -c Release -m:4 -nr:false -warnaserror
        dotnet hosts/AppHost/bin/Release/net10.0/AppHost.dll --Export public
        dotnet tests/ModuleTests/bin/Release/net10.0/ModuleTests.dll
        python tests/Boundaries.py
        npm --prefix modules/Dashboard ci --no-fund --no-audit
        npm --prefix modules/Dashboard run build
        dotnet publish hosts/AppHost -c Release --no-restore -o $Build -m:4 -nr:false
        python tests/Regression.py $Build
        python tests/Delivery.py $Build
        & ./tests/Smoke.ps1 -Build $Build
        & ./tests/Smoke.ps1 -Build $Build -IPC
        & ./tests/Smoke.ps1 -Build $Build -Direct
        if($Live){ & ./tests/Smoke.ps1 -Build $Build -Live }
    } finally { Pop-Location }
    python tests/CliTests.py
    python tools/ModuleApps.Cli/moduleapps.py validate
} finally { Pop-Location }
