#Requires -Version 7
<#
.SYNOPSIS
    Runs Conform Universal against a simulated slot: registers the built server for the current user, configures
    slot 1 as a simulator, runs the conformance checks, and removes what it added.
.DESCRIPTION
    The direct "conformance <ProgID>" command rejects ProgIDs that end in a number, so the ProgID comes from a
    settings file. The exit code of Conform counts issues as well as errors, so pass or fail is read from the
    results file (spec section 17). Output goes to out\conform\<mount type>, or to the folder -Out names there.
    -GotoSide and -Latitude set the GoTo side near the meridian option and the site's hemisphere for the run
    (tools\verify.ps1 -ConformSides runs every option in both).
.NOTES
    Writes to HKCU, the ASCOM Profile and %ProgramData%\GreenSwampMounts, and removes them. Refuses to run where
    the server is already registered or has data, so that it removes nothing it did not add.
#>
[CmdletBinding()]
param(
    [ValidateSet('GermanPolar', 'Polar', 'AltAz')]
    [string]$MountType = 'GermanPolar',
    [string]$Server = (Join-Path $PSScriptRoot '..\src\GS.Mounts.LocalServer\bin\Release\net10.0-windows\win-x64\GS.Mounts.LocalServer.exe'),
    [string]$Conform = "$env:ProgramFiles\ASCOM\ConformU\conformu.exe",
    # Test the server that setup installed (as CI does): it is registered already, and its data folder exists.
    [switch]$Installed,
    # The GoTo side near the meridian option of the slot, by its name in the code; a mistyped one stops here.
    [ValidateSet('KeepCurrent', 'Normal', 'NormalKeepSmall', 'Shortest', IgnoreCase = $false)]
    [string]$GotoSide = 'KeepCurrent',
    [ValidateRange(-90, 90)]
    [double]$Latitude = 51.5,
    # The report's folder under out\conform; the mount type when not given. A plain name, as the folder is emptied.
    [Alias('Out')]
    [ValidatePattern('^[\w-]+$')]
    [string]$OutName
)
$ErrorActionPreference = 'Stop'
if ($Installed) { $Server = "$env:CommonProgramFiles\ASCOM\Telescope\GreenSwampMounts\GS.Mounts.LocalServer.exe" }
$Server = (Resolve-Path $Server).Path
$progId = 'ASCOM.GS.Mount1.Telescope'
$processName = 'GS.Mounts.LocalServer'
$data = Join-Path $env:ProgramData 'GreenSwampMounts'
if (-not $OutName) { $OutName = $MountType }
$out = Join-Path (Split-Path $PSScriptRoot -Parent) "out\conform\$OutName"
# The settings file holds the option's name with a small first letter.
$savedSide = $GotoSide.Substring(0, 1).ToLowerInvariant() + $GotoSide.Substring(1)

if ($Installed) {
    if (Test-Path "$data\settings.json") { throw "$data\settings.json exists; it is not touched" }
}
else {
    if (Test-Path $data) { throw "$data exists; it is not touched" }
    if (Test-Path "HKCU:\Software\Classes\$progId") { throw 'The server is already registered' }
    if (Test-Path "HKLM:\SOFTWARE\Classes\$progId") { throw 'The server is already registered for the machine' }
}
if (Get-Process $processName -ErrorAction SilentlyContinue) { throw 'The server is already running' }

New-Item -ItemType Directory $out -Force | Out-Null
Remove-Item "$out\*" -Recurse -Force -ErrorAction SilentlyContinue
@{
    SettingsCompatibilityVersion = 1
    DeviceTechnology = 'COM'
    DeviceType = 'Telescope'
    DeviceName = 'GS Mount 1'
    ComDevice = @{ DisplayName = 'GS Mount 1'; ProgId = $progId }
} | ConvertTo-Json | Set-Content "$out\conform.settings"

try {
    New-Item -ItemType Directory $data -Force | Out-Null
    $slot = @{
        slot = 1; driverId = 'Simulator'
        site = @{ latitudeDegrees = $Latitude; longitudeDegrees = -1.5; elevationMetres = 100 }
        # Limits are set, as a German mount with none stops tracking at the meridian.
        limits = @{ minimumAltitudeDegrees = -90; hourAngleLimitEastDegrees = 20; hourAngleLimitWestDegrees = 20
                    gotoSideNearMeridian = $savedSide }
        driverSettings = @{ mountType = $MountType }
    }
    # Conform slews to hour angles of 9 hours either side, beyond the default travel of a fork.
    if ($MountType -eq 'Polar') {
        $slot.axisTravel = @{ axis1Degrees = 180; axis2LowerDegrees = -90; axis2UpperDegrees = 90 }
    }
    @{ schemaVersion = 1; slots = @($slot) } | ConvertTo-Json -Depth 6 | Set-Content "$data\settings.json"
    if (-not $Installed -and (Start-Process $Server /registeruser -Wait -PassThru).ExitCode -ne 0) {
        throw 'Registration failed'
    }

    & $Conform conformance-settings -s "$out\conform.settings" -n "$out\conform.log" -r "$out\results.json" *> "$out\console.txt"
}
finally {
    Get-Process $processName -ErrorAction SilentlyContinue | Stop-Process -Force
    if (-not $Installed) { Start-Process $Server /unregisteruser -Wait }
    if (Test-Path "$data\Logs") { Copy-Item "$data\Logs" "$out\server-logs" -Recurse -Force }
    # Only what this script put there goes.
    if ($Installed) { Remove-Item "$data\settings.json*" -Force -ErrorAction SilentlyContinue }
    elseif (Test-Path $data) { Remove-Item $data -Recurse -Force }
}

if (-not (Test-Path "$out\results.json")) { Get-Content "$out\console.txt" -Tail 20; throw 'Conform did not finish' }
$result = Get-Content "$out\results.json" -Raw | ConvertFrom-Json
"errors=$($result.ErrorCount) issues=$($result.IssueCount)"
Select-String -Path "$out\conform.log" -Pattern '\s(ERROR|ISSUE)\s' | ForEach-Object Line
exit $result.ErrorCount
