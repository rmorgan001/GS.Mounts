# One server process for elevated and non-elevated clients (spec section 18.1, step 1).
# Run from a NON-elevated PowerShell 7 after "/register". Shows one UAC prompt.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dir = "$root\out\elevated"
Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $dir | Out-Null
$progId = 'ASCOM.GS.Mounts.Telescope1'
$failed = 0

function Wait-Signal($name, [int]$seconds = 90) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path "$dir\$name")) {
        if (Test-Path "$dir\error.txt") { throw "elevated client: $(Get-Content "$dir\error.txt" -Raw)" }
        if ($sw.Elapsed.TotalSeconds -gt $seconds) { throw "timed out waiting for $name" }
        Start-Sleep -Milliseconds 200
    }
}
function Get-ServerPid($info) { [int][regex]::Match($info, 'pid=(\d+)').Groups[1].Value }
function Compare-Clients($title, $normal, $elevated) {
    $processes = @(Get-Process GS.Mounts.LocalServer -ErrorAction SilentlyContinue)
    $serverPid = Get-ServerPid $normal
    $start = Select-String -Path "$root\out\server\spike.log" -Pattern "pid=$serverPid .* start args" | Select-Object -Last 1
    $ok = $elevated.elevated -and $serverPid -eq (Get-ServerPid $elevated.info) -and $processes.Count -eq 1
    if (-not $ok) { $script:failed++ }
    '{0}: {1}' -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $title
    "  normal client   -> $normal"
    "  elevated client -> $($elevated.info) (client elevated=$($elevated.elevated))"
    "  server processes=$($processes.Count); server log: $($start.Line -replace '^.*?(start args.*)$', '$1')"
}
function Remove-Client($object) {
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($object)
}

if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'run this from a non-elevated shell'
}
if (Get-Process GS.Mounts.LocalServer -ErrorAction SilentlyContinue) { throw 'a server is already running' }

# 1: the normal client starts the server, the elevated client joins.
$a = New-Object -ComObject $progId
$normal = $a.Action('ServerInfo', '')
Start-Process pwsh -Verb RunAs -WindowStyle Hidden -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$PSScriptRoot\elevated-client.ps1", '-Dir', $dir, '-ProgId', $progId
Wait-Signal 'first.json'
Compare-Clients 'normal client first' $normal (Get-Content "$dir\first.json" -Raw | ConvertFrom-Json)
Remove-Client $a
New-Item "$dir\normal-released" | Out-Null

# 2: the elevated client starts the server, the normal client joins.
Wait-Signal 'second.json'
$b = New-Object -ComObject $progId
Compare-Clients 'elevated client first' ($b.Action('ServerInfo', '')) (Get-Content "$dir\second.json" -Raw | ConvertFrom-Json)
Remove-Client $b
New-Item "$dir\done" | Out-Null
exit $failed
