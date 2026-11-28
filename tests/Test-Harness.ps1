#Requires -Version 7
<#
.SYNOPSIS
    Checks a simulated slot with GS.TestHarness: registers the built server for the current user, configures slot 1
    as a simulator, runs the harness with motion and the extended checks, and removes what it added.
.DESCRIPTION
    GS.TestHarness is read-only (spec section 17). Its committed source is cloned to a temporary folder and built
    there, and its reports are written under out\harness.
.NOTES
    Writes to HKCU, the ASCOM Profile and %ProgramData%\GreenSwampMounts, and removes them. Refuses to run where
    the server is already registered or has data.
#>
[CmdletBinding()]
param(
    [string]$Server = (Join-Path $PSScriptRoot '..\src\GS.Mounts.LocalServer\bin\Release\net10.0-windows\win-x64\GS.Mounts.LocalServer.exe'),
    [string]$Harness = (Join-Path $PSScriptRoot '..\..\GS.TestHarness')
)
$ErrorActionPreference = 'Stop'
$Server = (Resolve-Path $Server).Path
$Harness = (Resolve-Path $Harness).Path
$progId = 'ASCOM.GS.Mounts.Telescope1'
$processName = 'GS.Mounts.LocalServer'
$data = Join-Path $env:ProgramData 'GreenSwampMounts'
$out = Join-Path (Split-Path $PSScriptRoot -Parent) 'out\harness'

if (Test-Path $data) { throw "$data exists; it is not touched" }
if (Test-Path "HKCU:\Software\Classes\$progId") { throw 'The server is already registered' }
if (Test-Path "HKLM:\SOFTWARE\Classes\$progId") { throw 'The server is already registered for the machine' }
if (Get-Process $processName -ErrorAction SilentlyContinue) { throw 'The server is already running' }

New-Item -ItemType Directory $out -Force | Out-Null
Remove-Item "$out\*" -Recurse -Force -ErrorAction SilentlyContinue
$build = Join-Path ([IO.Path]::GetTempPath()) "gs-testharness-$([guid]::NewGuid().ToString('N'))"
git clone --quiet $Harness "$build\source"
dotnet build "$build\source\GS.TestHarness\GS.TestHarness.csproj" -c Release -o "$build\bin" -v quiet --nologo
if ($LASTEXITCODE -ne 0) { throw 'GS.TestHarness did not build' }

$exit = 1
try {
    New-Item -ItemType Directory $data | Out-Null
    @{
        schemaVersion = 1
        slots = @(@{
                slot = 1; driverId = 'Simulator'; controlMode = 'shared'
                site = @{ latitudeDegrees = 51.5; longitudeDegrees = -1.5; elevationMetres = 100 }
                limits = @{ minimumAltitudeDegrees = -90; hourAngleLimitEastDegrees = 20; hourAngleLimitWestDegrees = 20 }
            })
    } | ConvertTo-Json -Depth 6 | Set-Content "$data\settings.json"
    if ((Start-Process $Server /registeruser -Wait -PassThru).ExitCode -ne 0) { throw 'Registration failed' }

    $env:ReportsFolder = "$out\reports"
    Push-Location "$build\bin"
    try {
        # The mount is a simulator, so it may move and the safety questions are answered yes.
        dotnet .\GS.TestHarness.dll --run COM --progid $progId --motion --setpark --extended --mount simulator `
            --hemisphere north --flip-angle 20 --gate proceed --md "$out\report.md"
        $exit = $LASTEXITCODE
    }
    finally { Pop-Location }
}
finally {
    Get-Process $processName -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Process $Server /unregisteruser -Wait
    if (Test-Path "$data\Logs") { Copy-Item "$data\Logs" "$out\server-logs" -Recurse -Force }
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
    Remove-Item $build -Recurse -Force -ErrorAction SilentlyContinue
}
exit $exit
