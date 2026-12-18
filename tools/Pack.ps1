param([string]$Output = "artifacts/packages", [string]$Version = "")
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location (Split-Path $PSScriptRoot)
try {
    $properties = @()
    if ($Version) { $properties += "-p:Version=$Version" }
    dotnet pack platform/ModuleApps.slnx -c Release -o $Output -m:4 -nr:false @properties
} finally { Pop-Location }
