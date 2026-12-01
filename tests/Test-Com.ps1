#Requires -Version 7
<#
.SYNOPSIS
    Checks COM hosting on this machine: registers the built server for the current user, creates telescopes
    from 64-bit and 32-bit clients, operates a simulated slot and its mount API from VBScript, waits for the
    server to exit, and removes the registration.
.NOTES
    Needs the ASCOM Platform and a Release build. It writes to HKCU and the ASCOM Profile and removes both.
    It refuses to run if the server is already registered or running, so that it removes nothing it did not add.
#>
[CmdletBinding()]
param(
    [string]$Server = (Join-Path $PSScriptRoot '..\src\GS.Mounts.LocalServer\bin\Release\net10.0-windows\win-x64\GS.Mounts.LocalServer.exe')
)
$ErrorActionPreference = 'Stop'
$Server = (Resolve-Path $Server).Path
$progIds = 1..6 | ForEach-Object { "ASCOM.GS.Mount$_.Telescope" }
$apiIds = 1..6 | ForEach-Object { "GS.Mount$($_).MountApi" }
$processName = 'GS.Mounts.LocalServer'
$data = Join-Path $env:ProgramData 'GreenSwampMounts'
$hadData = Test-Path $data
$failures = 0

function Check([string]$what, [bool]$ok) {
    Write-Host ('{0}  {1}' -f ($ok ? 'pass' : 'FAIL'), $what)
    if (-not $ok) { $script:failures++ }
}

function Get-Registration {
    $found = @()
    foreach ($id in $progIds + $apiIds) {
        if (Test-Path "HKCU:\Software\Classes\$id") { $found += "HKCU $id" }
        if (Test-Path "HKLM:\SOFTWARE\Classes\$id") { $found += "HKLM $id" }
        if (Test-Path "HKLM:\SOFTWARE\WOW6432Node\ASCOM\Telescope Drivers\$id") { $found += "Profile $id" }
    }
    $found
}

if (Get-Registration) { throw "The server is already registered: $(Get-Registration)" }
if (Get-Process $processName -ErrorAction SilentlyContinue) { throw 'The server is already running' }

# Creates an object, keeps it for a while, then releases it. Runs in whichever PowerShell it is given.
$client = @'
$ErrorActionPreference = 'Stop'
$made = [Activator]::CreateInstance([Type]::GetTypeFromProgID('PROGID'))
"created $([IntPtr]::Size * 8)-bit"
Start-Sleep -Seconds SECONDS
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($made)
'@

try {
    # A simulated mount in slot 1, but never over settings that were here before.
    if (-not $hadData) {
        New-Item -ItemType Directory $data | Out-Null
        @{
            schemaVersion = 1
            slots = @(@{
                    slot = 1; driverId = 'Simulator'; controlMode = 'shared'
                    site = @{ latitudeDegrees = 51.5; longitudeDegrees = 0; elevationMetres = 0 }
                    limits = @{ minimumAltitudeDegrees = -90; hourAngleLimitEastDegrees = 20; hourAngleLimitWestDegrees = 20 }
                })
        } | ConvertTo-Json -Depth 5 | Set-Content "$data\settings.json"
    }

    (Start-Process $Server /registeruser -Wait -PassThru).ExitCode | ForEach-Object { Check 'registers' ($_ -eq 0) }
    Check 'six telescopes with Chooser entries and six mount APIs' ((Get-Registration).Count -eq 18)

    $first = Start-Job -ScriptBlock ([scriptblock]::Create($client.Replace('PROGID', $progIds[0]).Replace('SECONDS', '8')))
    $deadline = (Get-Date).AddSeconds(30)
    while (-not (Get-Process $processName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 200
    }
    Check 'a 64-bit client starts the server' ([bool](Get-Process $processName -ErrorAction SilentlyContinue))

    $x86 = "$env:SystemRoot\SysWOW64\WindowsPowerShell\v1.0\powershell.exe"
    $output = & $x86 -NoProfile -Command $client.Replace('PROGID', $progIds[1]).Replace('SECONDS', '2')
    Check 'a 32-bit client creates a telescope' ($output -contains 'created 32-bit')
    Check 'both clients share one process' (@(Get-Process $processName -ErrorAction SilentlyContinue).Count -eq 1)

    $output = $first | Wait-Job -Timeout 60 | Receive-Job
    Check 'the 64-bit client created a telescope' ($output -contains 'created 64-bit')
    Remove-Job $first -Force

    if ($hadData) {
        Write-Host 'skip  operating a telescope: settings already exist and are not touched'
    }
    else {
        foreach ($system in 'System32', 'SysWOW64') {
            Write-Host "--- VBScript from $system"
            $lines = & "$env:SystemRoot\$system\cscript.exe" //nologo "$PSScriptRoot\com\telescope.vbs" 2>&1
            $lines | ForEach-Object { Write-Host $_ }
            $failed = @($lines | Where-Object { "$_" -match '^FAIL|error' -and "$_" -notmatch '^pass' })
            Check "$system script" ($LASTEXITCODE -eq 0 -and $failed.Count -eq 0 -and "$($lines[-1])" -eq 'pass  disconnected')

            Write-Host "--- mount API sample from $system"
            $lines = & "$env:SystemRoot\$system\cscript.exe" //nologo "$PSScriptRoot\..\samples\scripts\MountApi.vbs" 1 2>&1
            $lines | ForEach-Object { Write-Host $_ }
            Check "$system mount API sample" ($LASTEXITCODE -eq 0 -and "$($lines[-1])" -eq 'done')
        }
    }

    # Released objects are noticed by the next collection, at most about ten seconds later.
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Process $processName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
    }
    Check 'the server exits after the last release' (-not (Get-Process $processName -ErrorAction SilentlyContinue))
}
finally {
    Get-Process $processName -ErrorAction SilentlyContinue | Stop-Process -Force
    (Start-Process $Server /unregisteruser -Wait -PassThru).ExitCode | ForEach-Object { Check 'unregisters' ($_ -eq 0) }
    Check 'nothing stays registered' (-not (Get-Registration))
    if (Test-Path "$data\Logs") {
        Write-Host '--- server log'
        Get-ChildItem "$data\Logs\GSSessionLog*" | Get-Content
    }
    # Only what this run created.
    if (-not $hadData -and (Test-Path $data)) { Remove-Item $data -Recurse -Force }
}
if ($failures) { throw "$failures checks failed" }
'All checks passed'
