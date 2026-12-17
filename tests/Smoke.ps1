param([switch]$Live,[switch]$IPC,[string]$Build='out-v4')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path $root ('.test-' + [guid]::NewGuid())
$null = New-Item -ItemType Directory -Path $work
$exe = Join-Path $root "$Build/AppHost.exe"
$demo = if ($Live) { 'false' } else { 'true' }
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$listener.Start()
$url = "http://127.0.0.1:$($listener.LocalEndpoint.Port)"
$listener.Stop()
function Start-TestHost {
    Start-Process -FilePath $exe -WorkingDirectory $work -WindowStyle Hidden -PassThru -ArgumentList "--Demo=$demo --IsolateGateway=$($IPC.IsPresent) --Prefetch=false --DataDir=. --urls=$url" -RedirectStandardOutput "$work/log.txt" -RedirectStandardError "$work/error.txt"
}
function Wait-ReadyStatus([int]$expected) {
    for ($i=0; $i -lt 40; $i++) {
        if ($process.HasExited) { Get-Content "$work/error.txt"; throw 'Host exited' }
        try {
            $r = Invoke-WebRequest "$url/readyz" -NoProxy -SkipHttpErrorCheck -TimeoutSec 2
            if ($r.StatusCode -eq $expected) {return}
        } catch { }
        Start-Sleep -Milliseconds 350
    }
    throw "Readiness expected $expected"
}
function Assert-Test($ok,$name) {
    if (!$ok) { throw "FAIL $name" }
    Write-Output "PASS $name"
}
$process = Start-TestHost
try {
    Wait-ReadyStatus 200
    $state = Invoke-RestMethod "$url/healthz/modules" -NoProxy
    Assert-Test ($state.ready -and $state.modules.Count -eq 5) 'composition'
    if ($IPC) {
        $worker=Get-CimInstance Win32_Process -Filter "ParentProcessId = $($process.Id)" | Where-Object Name -eq AppHost.exe
        Assert-Test ($null -ne $worker) 'separate gateway process'
        Stop-Process -Id $worker.ProcessId
        Wait-ReadyStatus 503
        Wait-ReadyStatus 200
        Assert-Test ((Invoke-RestMethod "$url/startupz" -NoProxy).ok) 'IPC worker recovery'
    }
    Assert-Test ((Invoke-WebRequest "$url/" -NoProxy).Content.Contains('NEO WATCH')) 'frontend'
    $query = "$url/api/approaches?from=2015-09-07&to=2015-09-08"
    Assert-Test (!(Invoke-RestMethod $query -NoProxy).isComplete) 'empty catalog'
    $invalid = Invoke-WebRequest "$url/api/approaches?from=2015-09-07&to=2015-09-14" -SkipHttpErrorCheck -NoProxy
    Assert-Test ($invalid.StatusCode -eq 400) 'invalid range'
    $payload = '{"from":"2015-09-07","to":"2015-09-08"}'
    $import = Invoke-WebRequest "$url/api/refresh" -Method Post -ContentType application/json -Body $payload -SkipHttpErrorCheck -NoProxy
    Assert-Test ($import.StatusCode -eq 200) "import $($import.Content)"
    $result = Invoke-RestMethod $query -NoProxy
    Assert-Test ($result.isComplete -and $result.items.Count -gt 0) "read $($result.items.Count) approaches from $($result.source)"
    $same = Invoke-RestMethod "$url/api/ensure" -Method Post -ContentType application/json -Body $payload -NoProxy
    Assert-Test ($same -eq 1) 'fresh days skipped'
    if ($Live) {
        $encounter = $result.items | Sort-Object distanceKm | Select-Object -First 1
        $stamp = [uri]::EscapeDataString(([datetimeoffset]$encounter.atUtc).ToUniversalTime().ToString('o'))
        $track = Invoke-RestMethod "$url/api/track?id=$($encounter.objectId)&at=$stamp" -NoProxy
        Assert-Test ($track.moon.Count -eq 97 -and $track.asteroid.Count -eq 97) '48h Horizons vectors'
        $km = [math]::Sqrt(($track.asteroid[48] | ForEach-Object { $_ * $_ } | Measure-Object -Sum).Sum)
        Assert-Test ([math]::Abs($km - $encounter.distanceKm) -lt 0.01 * $encounter.distanceKm) 'JPL distance within 1% of NeoWs'
        Assert-Test ($track.moonOrbit.Count -eq 1345) '28 days of lunar motion'
        $orbit = Invoke-RestMethod "$url/api/orbit?id=$($encounter.objectId)&at=$stamp" -NoProxy
        Assert-Test ($orbit.earth.Count -eq 721 -and $orbit.asteroid.Count -eq 721) 'heliocentric states'
        $squared = 0
        foreach ($axis in 0..2) {
            $diff = $orbit.asteroid[360][$axis] - $orbit.earth[360][$axis] - $track.asteroid[48][$axis]
            $squared += $diff * $diff
        }
        Assert-Test ($squared -lt 1) 'geocentric vs heliocentric XYZ within 1 km'
    }
    if (!$Live) {
        $null = Invoke-RestMethod "$url/api/refresh" -Method Post -ContentType application/json -Body $payload -NoProxy
        $result = Invoke-RestMethod $query -NoProxy
        Assert-Test ($result.items.Count -eq 6 -and $result.revision -eq 2) 'repeat import'
        Rename-Item -LiteralPath "$work/demo.db" -NewName offline.db
        Wait-ReadyStatus 503
        foreach ($endpoint in @('/livez','/startupz')) {
            Assert-Test ((Invoke-RestMethod "$url$endpoint" -NoProxy).ok) $endpoint
        }
        foreach ($endpoint in @('/healthz','/',$query.Substring($url.Length))) {
            Assert-Test ((Invoke-WebRequest "$url$endpoint" -NoProxy -SkipHttpErrorCheck).StatusCode -eq 503) "blocked $endpoint"
        }
        Rename-Item -LiteralPath "$work/offline.db" -NewName demo.db
        Wait-ReadyStatus 200
        Assert-Test ((Invoke-RestMethod $query -NoProxy).revision -eq 2) 'recovery'
        $process.Kill()
        $process.WaitForExit()
        $process = Start-TestHost
        Wait-ReadyStatus 200
        Assert-Test ((Invoke-RestMethod $query -NoProxy).revision -eq 2) 'restart'
        $extended = '{"from":"2015-09-06","to":"2015-09-09"}'
        $revisions = 1..4 | ForEach-Object -Parallel {
            Invoke-RestMethod "$using:url/api/ensure" -Method Post -ContentType application/json -Body $using:extended -NoProxy
        }
        Assert-Test (@($revisions).Count -eq 4 -and @($revisions | Where-Object { $_ -ne 4 }).Count -eq 0) 'concurrent requests fill only two gaps'
    }
} finally {
    if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    Write-Output "Logs: $work"
}
