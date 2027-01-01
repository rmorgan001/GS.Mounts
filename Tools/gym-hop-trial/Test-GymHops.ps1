#Requires -Version 7
<#
.SYNOPSIS
    Measures how fast a mount makes short moves ("hops") of 2.5 degrees. THIS MOVES THE MOUNT.

.DESCRIPTION
    Uses GS Mounts, through its mount API: each axis goes out in hops, and back to home the same way. The mount must be
    bare. Ctrl+C stops both axes. See README.md.

.EXAMPLE
    pwsh -ExecutionPolicy Bypass -File .\Test-GymHops.ps1 -Mount 6
#>
param(
    # The mount's number in GS Mounts.
    [Parameter(Mandatory)] [ValidateRange(1, 6)] [int] $Mount,
    [ValidateRange(0.1, 2.5)] [double] $HopDegrees = 2.5,
    # Hops out on each axis; as many go back. Together they go no further than 20 degrees from home.
    [ValidateRange(1, 200)] [int] $Hops = 8,
    [ValidateSet('Both', '1', '2')] [string] $Axis = 'Both',
    # Where the results go: a new folder under Documents\GS.Mounts unless given.
    [string] $OutDir,
    # A hop that takes longer stops the trial.
    [ValidateRange(1, 30)] [double] $HopTimeoutSeconds = 30,
    # For trying the script without a mount: a stand-in for the mount API, and how the question is put.
    $Api,
    [scriptblock] $Ask = { param($question) Read-Host $question }
)
$ErrorActionPreference = 'Stop'

# No axis is sent further than this from home.
$FurthestDegrees = 20.0
if ($Hops * $HopDegrees -gt $FurthestDegrees + 1e-9) {
    throw "$Hops hops of $HopDegrees° go $($Hops * $HopDegrees)° from home. The most is $FurthestDegrees°."
}

# An axis this far beyond the end of its hop, or behind its start, stops the trial. So does the other axis moving.
$StrayDegrees = 1.0
# A hop that ends further than this from where it was sent did not arrive.
$ArrivedDegrees = 0.1
# An axis nearer than this to a place is taken as there, in working out when it began and finished moving.
$MovedDegrees = 0.005
# Speed is taken over at least this long: the time of a reading is known to some milliseconds only.
$SpeedOverSeconds = 0.2
$StopWithinSeconds = 30

function Format-Number([double] $value, [int] $places) {
    $value.ToString("F$places", [cultureinfo]::InvariantCulture)
}

function Read-Angles($api) {
    $p = $api.GetPositionsAndTime()
    [pscustomobject]@{ Utc = [datetime]$p.SampleUtc; At = @(0.0, [double]$p.Axis1Degrees, [double]$p.Axis2Degrees) }
}

# The speed between readings, the highest there was.
function Get-HighestSpeed($readings, [int] $axis) {
    $highest = 0.0
    $from = 0
    for ($to = 1; $to -lt $readings.Count; $to++) {
        while ($from + 1 -lt $to -and
            ($readings[$to].Utc - $readings[$from + 1].Utc).TotalSeconds -ge $SpeedOverSeconds) { $from++ }
        $seconds = ($readings[$to].Utc - $readings[$from].Utc).TotalSeconds
        if ($seconds -lt $SpeedOverSeconds) { continue }
        $highest = [Math]::Max($highest, [Math]::Abs($readings[$to].At[$axis] - $readings[$from].At[$axis]) / $seconds)
    }
    $highest
}

# Stops both axes until they are seen to stand still. One that cannot be told to stop does not keep the other from it.
function Stop-Both($api) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $why = ''
    do {
        foreach ($which in 1, 2) { try { $api.AxisStop($which) } catch { $why = $_.Exception.Message } }
        try {
            $before = Read-Angles $api
            [Threading.Thread]::Sleep(300)
            $after = Read-Angles $api
            $still = [Math]::Abs($after.At[1] - $before.At[1]) -lt 0.001 -and
                [Math]::Abs($after.At[2] - $before.At[2]) -lt 0.001
            if ($still -and -not $api.GetSnapshot().Slewing) { return $true }
        }
        catch { $why = $_.Exception.Message; [Threading.Thread]::Sleep(300) }
    } while ($clock.Elapsed.TotalSeconds -lt $StopWithinSeconds)
    if ($why) { Write-Host "The last error: $why" }
    $false
}

function Invoke-Hop($api, [int] $axis, [double] $from, [double] $to, [double] $other, [string] $faultBefore, $readings) {
    $way = [Math]::Sign($to - $from)
    $readings.Add((Read-Angles $api))
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $api.AxisGoTo($axis, $to)
    do {
        # Asked before the place is read, so that the last reading is of an axis that has arrived.
        $slewing = $api.GetSnapshot().Slewing
        $now = Read-Angles $api
        $readings.Add($now)
        $at = $now.At[$axis]
        $fault = $api.GetLastFault()
        if ($fault -and $fault -ne $faultBefore) { throw "The mount reports: $fault" }
        if (($at - $to) * $way -gt $StrayDegrees) { throw "Axis $axis went $StrayDegrees° beyond the end of its hop" }
        if (($from - $at) * $way -gt $StrayDegrees) { throw "Axis $axis went the wrong way" }
        if ([Math]::Abs($now.At[3 - $axis] - $other) -gt $StrayDegrees) { throw 'The other axis moved' }
        if ($clock.Elapsed.TotalSeconds -gt $HopTimeoutSeconds) { throw "A hop took over $HopTimeoutSeconds s" }
    } while ($slewing)
    if ([Math]::Abs($at - $to) -gt $ArrivedDegrees) {
        throw "The hop ended $(Format-Number ([Math]::Abs($at - $to)) 2)° short of where it was sent. Did something stop it?"
    }
}

# What is wrong with the mount for a start, or nothing.
function Get-Refusal($api) {
    $now = $api.GetSnapshot()
    if ($now.FaultMessage) { return "The mount has a fault: $($now.FaultMessage)" }
    if ($now.AtPark) { return 'The mount is parked. Press Unpark, then Home.' }
    if ($now.Slewing -or $now.IsPulseGuiding) { return 'The mount is moving. Wait until it has stopped.' }
    if ($now.Tracking) { return 'The mount is tracking. Turn tracking off, then press Home.' }
    if (-not $now.AtHome) { return 'The mount is not at home. Press Home, and wait until it is there.' }
}

# ---- Before anything moves -----------------------------------------------------------------------------------------

$program = 'a stand-in'
if (-not $Api) {
    $progId = "GS.Mount$Mount.MountApi"
    $type = [type]::GetTypeFromProgID($progId)
    if (-not $type) { throw "$progId is not registered: GS Mounts is not installed on this computer." }
    $Api = [Activator]::CreateInstance($type)
    # Which program Windows starts for it: a build of your own may have taken the installed one's place.
    $server = Get-Item "Registry::HKEY_CLASSES_ROOT\CLSID\$($type.GUID.ToString('B'))\LocalServer32" -ErrorAction Ignore
    $path = if ($server) { "$($server.GetValue(''))".Trim('"') }
    $program = if ($path -and (Test-Path $path)) { "$((Get-Item $path).VersionInfo.ProductVersion), $path" } else { 'unknown' }
}

if ($Api.ControlMode -eq 'AscomOnly') {
    throw "Mount $Mount is set to ASCOM only. On its Setup page, set Control to let the mount API move it (see README.md)."
}

$moving = $false
$done = $false
$rows = [Collections.Generic.List[object]]::new()
$all = [Collections.Generic.List[object]]::new()
$Api.Connect()
try {
    $refusal = Get-Refusal $Api
    if ($refusal) { throw $refusal }

    $commands = $Api.DriverId
    $firmware = 'not read'
    if ($Api.DriverId -eq 'SkyWatcher') {
        $own = $Api.Extension
        $commands = if ($own.AdvancedCommandSetInUse) { 'Advanced' } else { 'Basic' }
        $firmware = "$($own.FirmwareVersion(1)) and $($own.FirmwareVersion(2)), $($own.ModelName)"
    }
    $home0 = Read-Angles $Api
    $axes = if ($Axis -eq 'Both') { 1, 2 } else { , [int]$Axis }
    $reach = $Hops * $HopDegrees

    Write-Host ''
    Write-Host "Mount $Mount, $($Api.DisplayName)"
    Write-Host "  Commands: $commands"
    Write-Host "  Firmware: $firmware"
    Write-Host "  GS Mounts: $program"
    Write-Host "  Axis 1 at $(Format-Number $home0.At[1] 2)°, axis 2 at $(Format-Number $home0.At[2] 2)°"
    Write-Host ''
    Write-Host "THIS MOVES THE MOUNT: axis $($axes -join ', then axis '), $reach° out and back, in hops of $HopDegrees°."
    Write-Host 'Check each of these on the mount itself:'
    Write-Host '  - the telescope, the counterweights and every cable that turns with the mount are off;'
    Write-Host '  - it really stands at its home position;'
    Write-Host '  - both clutches are tight;'
    Write-Host '  - your hand is on the power switch. Ctrl+C here stops both axes.'
    if ("$(& $Ask 'Type BARE to start')".Trim() -cne 'BARE') {
        Write-Host 'Nothing was moved.'
        return
    }
    # Some time may have passed.
    $refusal = Get-Refusal $Api
    if ($refusal) { throw $refusal }

    if (-not $OutDir) {
        $OutDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'GS.Mounts' 'gym-hop-trial'
    }
    $OutDir = Join-Path $OutDir "$(Get-Date -Format 'yyyy-MM-dd-HHmmss-fff')-mount$Mount-$($commands.ToLowerInvariant())"
    [void](New-Item -ItemType Directory -Force -Path $OutDir)

    $faultBefore = $Api.GetLastFault()
    $number = 0
    $moving = $true
    foreach ($which in $axes) {
        $ended = $null
        $places = @(0..$Hops) + @(($Hops - 1)..0)
        for ($i = 1; $i -lt $places.Count; $i++) {
            $from = $home0.At[$which] + $places[$i - 1] * $HopDegrees
            $to = $home0.At[$which] + $places[$i] * $HopDegrees
            $readings = [Collections.Generic.List[object]]::new()
            $number++
            try { Invoke-Hop $Api $which $from $to $home0.At[3 - $which] $faultBefore $readings }
            finally {
                foreach ($r in $readings) {
                    $all.Add([pscustomobject]@{
                            Hop = $number; Axis = $which; Utc = $r.Utc.ToString('HH:mm:ss.fff', [cultureinfo]::InvariantCulture)
                            Axis1 = Format-Number $r.At[1] 5; Axis2 = Format-Number $r.At[2] 5
                        })
                }
            }
            $start = $readings[0].At[$which]
            $end = $readings[-1].At[$which]
            # From the last reading at the start to the first at the end.
            $began = $readings[0].Utc
            foreach ($r in $readings) { if ([Math]::Abs($r.At[$which] - $start) -lt $MovedDegrees) { $began = $r.Utc } else { break } }
            $arrived = ($readings | Where-Object { [Math]::Abs($_.At[$which] - $end) -lt $MovedDegrees } | Select-Object -First 1).Utc
            $row = [pscustomobject]@{
                Hop                     = $number
                Axis                    = $which
                Way                     = if ($i -le $Hops) { 'out' } else { 'back' }
                Degrees                 = Format-Number ([Math]::Abs($end - $start)) 3
                MovingSeconds           = Format-Number ($arrived - $began).TotalSeconds 2
                HighestDegreesPerSecond = Format-Number (Get-HighestSpeed $readings $which) 3
                ErrorAtEndDegrees       = Format-Number ($end - $to) 4
                StandingSecondsBefore   = if ($ended) { Format-Number ($began - $ended).TotalSeconds 2 } else { '' }
                Readings                = $readings.Count
            }
            $ended = $arrived
            $rows.Add($row)
            $row | Export-Csv (Join-Path $OutDir 'hops.csv') -Append -NoTypeInformation
            Write-Host ("Hop {0,2}: axis {1} {2,-4} {3}° in {4} s, highest {5}°/s, error {6}°" -f $number, $which, $row.Way,
                $row.Degrees, $row.MovingSeconds, $row.HighestDegreesPerSecond, $row.ErrorAtEndDegrees)
        }
    }
    $done = $true
}
finally {
    # First of all, and only when this run has set the mount moving. Ctrl+C comes here too.
    $still = $true
    if ($moving) { $still = Stop-Both $Api }
    try {
        if ($moving) {
            $left = try { Read-Angles $Api } catch { $null }
            $lines = [Collections.Generic.List[string]]::new()
            $lines.Add("Mount $Mount, commands: $commands, firmware: $firmware")
            $lines.Add("GS Mounts: $program")
            $lines.Add($(if ($done) { "All $($rows.Count) hops were made." } else { "STOPPED EARLY, after $($rows.Count) whole hops." }))
            foreach ($which in $axes) {
                $these = @($rows | Where-Object Axis -EQ $which)
                if (-not $these) { continue }
                foreach ($what in @(
                        @('Highest speed, °/s', 'HighestDegreesPerSecond', 3), @('Seconds moving', 'MovingSeconds', 2),
                        @('Seconds standing between hops', 'StandingSecondsBefore', 2), @('Error at the end, °', 'ErrorAtEndDegrees', 4))) {
                    $values = @($these.($what[1]) | Where-Object { $_ -ne '' } |
                            ForEach-Object { [double]::Parse($_, [cultureinfo]::InvariantCulture) })
                    if (-not $values) { continue }
                    $m = $values | Measure-Object -Minimum -Maximum -Average
                    $lines.Add(("Axis {0}, {1}: lowest {2}, highest {3}, mean {4}" -f $which, $what[0],
                            (Format-Number $m.Minimum $what[2]), (Format-Number $m.Maximum $what[2]), (Format-Number $m.Average $what[2])))
                }
            }
            if ($left) {
                $lines.Add("Left $(Format-Number ($left.At[1] - $home0.At[1]) 3)° and $(Format-Number ($left.At[2] - $home0.At[2]) 3)° from home.")
            }
            $lines.Add($(if ($still) { 'Both axes were seen to stand still.' } else { 'THE MOUNT WAS NOT SEEN TO STOP.' }))
            Write-Host ''
            $lines | ForEach-Object { Write-Host $_ }
            if (-not $still) { Write-Host 'SWITCH THE MOUNT OFF NOW.' -ForegroundColor Red }
            if (-not $done -and $still) { Write-Host 'Press Home in GS Mounts before another run.' }
            [IO.File]::WriteAllLines((Join-Path $OutDir 'summary.txt'), $lines)
            $all | Export-Csv (Join-Path $OutDir 'readings.csv') -NoTypeInformation
            Write-Host "Results: $OutDir"
        }
    }
    finally { try { $Api.Disconnect() } catch { } }
}
