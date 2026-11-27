# COM spike checks (spec section 18.1, step 1). Run from a NON-elevated PowerShell 7.
# Assumes the server is already registered (/registeruser or /register).
$ErrorActionPreference = 'Stop'
$results = [ordered]@{}
function Test-Item1($name, [scriptblock]$body) {
    try { $results[$name] = "PASS  $(& $body)" } catch { $results[$name] = "FAIL  $($_.Exception.Message)" }
}
function Wait-ServerExit([int]$seconds) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (Get-Process GS.Mounts.LocalServer -ErrorAction SilentlyContinue) {
        if ($sw.Elapsed.TotalSeconds -gt $seconds) { throw "server still running after $seconds s" }
        Start-Sleep -Milliseconds 500
    }
    'server exited after {0:n1} s' -f $sw.Elapsed.TotalSeconds
}
foreach ($c in @(@{n='64-bit'; p="$env:windir\System32\cscript.exe"}, @{n='32-bit'; p="$env:windir\SysWOW64\cscript.exe"})) {
    Test-Item1 "late-bound client $($c.n)" {
        $out = & $c.p //nologo "$PSScriptRoot\latebound.vbs" 2>&1
        if ($LASTEXITCODE -ne 0) { throw ($out -join ' | ') }
        $out -join ' | '
    }
}
Test-Item1 'server exits after last release' { Wait-ServerExit 60 }
Test-Item1 'blocking slot 1 does not stall slot 2; one process' {
    $a = New-Object -ComObject ASCOM.GS.Mounts.Telescope1
    $job = Start-ThreadJob {
        $t = New-Object -ComObject ASCOM.GS.Mounts.Telescope1
        $t.Action('Block', '5000')
    }
    Start-Sleep -Milliseconds 1500
    $b = New-Object -ComObject ASCOM.GS.Mounts.Telescope2
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $info = $b.Action('ServerInfo', '')
    $ms = $sw.Elapsed.TotalMilliseconds
    $running = $job.State -eq 'Running'
    $blocked = $job | Receive-Job -Wait -AutoRemoveJob
    $n = @(Get-Process GS.Mounts.LocalServer).Count
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($a)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($b)
    if (-not $running) { throw 'blocking call was not in progress during the measurement' }
    if ($ms -gt 1000) { throw "slot 2 waited $ms ms" }
    if ($n -ne 1) { throw "$n server processes" }
    'slot 2 answered in {0:n0} ms during "{1}"; {2}' -f $ms, $blocked, $info
}
[GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect()
Test-Item1 'server exits after blocking test' { Wait-ServerExit 90 }
Test-Item1 'listed in ASCOM Profile' {
    $p = New-Object -ComObject ASCOM.Utilities.Profile
    $p.DeviceType = 'Telescope'
    if (-not $p.IsRegistered('ASCOM.GS.Mounts.Telescope1')) { throw 'Telescope1 not registered' }
    'Telescope1 registered'
}
$results.GetEnumerator() | ForEach-Object { '{0}: {1}' -f $_.Key, $_.Value }
if ($results.Values -match '^FAIL') { exit 1 }
