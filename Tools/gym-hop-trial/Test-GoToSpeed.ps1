#Requires -Version 7
<#
.SYNOPSIS
    Tries whether a Sky-Watcher mount keeps to a speed given with a move to an angle. THIS MOVES THE MOUNT.

.DESCRIPTION
    Talks to the mount over its serial port, with the reading and stopping code of ..\skywatcher-rate-test. GS Mounts must
    be disconnected from the mount. The mount needs the advanced command set, and must be bare. See README.md.

.EXAMPLE
    pwsh -ExecutionPolicy Bypass -File .\Test-GoToSpeed.ps1 -Port COM3
#>
param(
    [string] $Port,
    [int] $Baud = 115200,
    [ValidateSet('Both', '1', '2')] [string] $Axis = '1',
    # Where the results go: a new folder under Documents\GS.Mounts unless given.
    [string] $OutDir,
    # For trying the script without a mount.
    [scriptblock] $Transceive,
    [scriptblock] $Ask = { param($question) Read-Host $question }
)
$ErrorActionPreference = 'Stop'
$WarningPreference = 'Continue'
# Its parameters would otherwise empty the ones here that have the same names.
$given = @{ Port = $Port; Baud = $Baud; OutDir = $OutDir; Ask = $Ask }
if ($Transceive) { $given.Transceive = $Transceive }
. (Join-Path $PSScriptRoot '..\skywatcher-rate-test\Test-RateFault.ps1') -LoadOnly @given

$ShortDegrees = 2.5
$LongDegrees = 10.0
$Speeds = 0.25, 0.5, 1.0
$LongSpeed = 0.5
# This far beyond the end of a move, behind its start, or off on the other axis, stops everything.
$StrayDegrees = 1.0
# Faster than this stops everything. The mount's own speed over 2.5 degrees was seen to reach 2.06.
$FastestDegreesPerSecond = 2.6
$ArrivedDegrees = 0.1
$SpeedOverSeconds = 0.2
# The mount kept to a speed when its highest was within this part of it.
$KeptWithin = 0.15

function Format-Number([double] $value, [int] $places) { $value.ToString("F$places", [cultureinfo]::InvariantCulture) }

# One move of an axis to an offset in degrees from where the run started. A speed of 0 is the mount's own.
function Invoke-Move($mount, [int] $axis, [double] $to, [double] $speed, $readings) {
    $perDegree = $mount.Identity.CountsPerRev[$axis - 1] / 360.0
    $origin = $axis -eq 1 ? $mount.Origin.Axis1 : $mount.Origin.Axis2
    $first = Read-Sample $mount
    $from = Get-Offset $mount $first $axis
    $otherFrom = Get-Offset $mount $first (3 - $axis)
    $way = [Math]::Sign($to - $from)
    $target = [int][Math]::Round($origin + $to * $perDegree)
    $timeout = ($speed -gt 0 ? [Math]::Abs($to - $from) / $speed * 2 : 0) + 15
    $mine = [Collections.Generic.List[object]]::new()
    $seconds = 0.0; $last = $first.Micros; $oldest = 0; $highest = 0.0; $arrivedAt = $null
    $clock = [Diagnostics.Stopwatch]::StartNew()
    [void](Send-Mount $mount ('X{0}04{1:X8}{2}' -f $axis, $target, (Format-Rate ($speed * $perDegree))))
    do {
        $running = Get-Running $mount $axis
        $sample = Read-Sample $mount
        $step = [double]$sample.Micros - [double]$last
        # A 32-bit clock starts again from nothing.
        if ($step -lt 0) { $step += 4294967296 }
        $seconds += $step / 1e6
        $last = $sample.Micros
        $at = Get-Offset $mount $sample $axis
        $reading = [pscustomobject]@{ Axis = $axis; To = $to; Asked = $speed; Seconds = $seconds; At = $at }
        $mine.Add($reading); $readings.Add($reading)
        if (($at - $to) * $way -gt $StrayDegrees) { throw "Axis $axis went $StrayDegrees degree beyond the end of its move" }
        if (($from - $at) * $way -gt $StrayDegrees) { throw "Axis $axis went the wrong way" }
        if ([Math]::Abs((Get-Offset $mount $sample (3 - $axis)) - $otherFrom) -gt $StrayDegrees) { throw 'The other axis moved' }
        while ($oldest + 1 -lt $mine.Count -and $seconds - $mine[$oldest + 1].Seconds -ge $SpeedOverSeconds) { $oldest++ }
        $over = $seconds - $mine[$oldest].Seconds
        if ($over -ge $SpeedOverSeconds) {
            $now = [Math]::Abs($at - $mine[$oldest].At) / $over
            $highest = [Math]::Max($highest, $now)
            if ($now -gt $FastestDegreesPerSecond) { throw "Axis $axis was too fast: $(Format-Number $now 2) degrees a second" }
        }
        $there = [Math]::Abs($at - $to) -le $ArrivedDegrees
        if ($there -and $null -eq $arrivedAt) { $arrivedAt = $seconds }
        if ($clock.Elapsed.TotalSeconds -gt $timeout) { throw "A move took over $(Format-Number $timeout 0) s" }
    } while ($running -or -not $there)
    [pscustomobject]@{
        Axis                    = $axis
        From                    = Format-Number $from 2
        To                      = Format-Number $to 2
        AskedDegreesPerSecond   = $speed -gt 0 ? (Format-Number $speed 2) : 'own'
        HighestDegreesPerSecond = Format-Number $highest 3
        Seconds                 = Format-Number $arrivedAt 2
        ErrorAtEndDegrees       = Format-Number ($at - $to) 4
        Kept                    = $speed -gt 0 ? ([Math]::Abs($highest / $speed - 1) -le $KeptWithin ? 'yes' : 'NO') : ''
    }
}

if (-not $Transceive -and -not $Port) {
    throw "Give the serial port with -Port. Ports on this computer: $([IO.Ports.SerialPort]::GetPortNames() -join ', ')"
}
$serial = $null
if (-not $Transceive) { $serial = Open-Serial $Port $Baud; $Transceive = Get-SerialTransceive $serial }
$mount = New-Mount $Transceive
$rows = [Collections.Generic.List[object]]::new()
$readings = [Collections.Generic.List[object]]::new()
$moving = $false
$outcome = 'Stopped early (Ctrl+C).'
try {
    Initialize-Mount $mount
    $axes = $Axis -eq 'Both' ? @(1, 2) : @([int]$Axis)
    Write-Host ''
    Write-Host "Sky-Watcher, firmware $($mount.Identity.Firmware)"
    Write-Host "THIS MOVES THE MOUNT: axis $($axes -join ', then axis '). Moves of $ShortDegrees degrees at several speeds, then,"
    Write-Host "if the mount kept to them, one of $LongDegrees degrees at $LongSpeed degrees a second. Each goes out and back."
    Write-Host 'Check each of these on the mount itself:'
    Write-Host '  - the telescope, the counterweights and every cable that turns with the mount are off;'
    Write-Host '  - it stands at its home position, and both clutches are tight;'
    Write-Host '  - your hand is on the power switch. Ctrl+C here stops both axes.'
    if ("$(& $Ask 'Type BARE to start')".Trim() -cne 'BARE') {
        $outcome = 'Nothing was moved.'
        return
    }
    if (-not $OutDir) { $OutDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'GS.Mounts' 'gym-hop-trial' }
    $OutDir = Join-Path $OutDir "$(Get-Date -Format 'yyyy-MM-dd-HHmmss-fff')-goto-speed"
    [void](New-Item -ItemType Directory -Force -Path $OutDir)
    $mount.Trace = [IO.StreamWriter]::new((Join-Path $OutDir 'trace.log'))
    $mount.Trace.AutoFlush = $true
    $moving = $true
    foreach ($which in $axes) {
        # The mount's own speed first, to compare with.
        $moves = @(foreach ($speed in @(0) + $Speeds) { , @($ShortDegrees, $speed); , @(0.0, $speed) })
        $moves += , @($LongDegrees, $LongSpeed); $moves += , @(0.0, $LongSpeed)
        for ($i = 0; $i -lt $moves.Count; $i++) {
            if ($i -eq $moves.Count - 2 -and @($rows | Where-Object { $_.Axis -eq $which -and $_.Kept -eq 'NO' })) {
                Write-Host "The long move of axis $which is left out: the mount did not keep to the speeds it was given."
                break
            }
            $row = Invoke-Move $mount $which $moves[$i][0] $moves[$i][1] $readings
            $rows.Add($row)
            $row | Export-Csv (Join-Path $OutDir 'moves.csv') -Append -NoTypeInformation
            Write-Host ('Axis {0}, {1,5} to {2,5} deg: asked {3,4} deg/s, highest {4}, {5} s, error {6} {7}' -f $row.Axis, $row.From, $row.To,
                $row.AskedDegreesPerSecond, $row.HighestDegreesPerSecond, $row.Seconds, $row.ErrorAtEndDegrees,
                ($row.Kept ? "kept: $($row.Kept)" : ''))
        }
    }
    $outcome = 'All moves were made.'
}
catch {
    $outcome = "Stopped early: $($_.Exception.Message)"
    throw
}
finally {
    # First of all. Ctrl+C comes here too.
    $still = $true
    if ($moving) {
        $still = Stop-All $mount
        $where = Get-Whereabouts $mount
    }
    try {
        Write-Host $outcome
        if ($moving) {
            Write-Host "Left at: $where"
            if (-not $still) { Write-Host 'SWITCH THE MOUNT OFF NOW: it was not seen to stop.' -ForegroundColor Red }
            @($outcome, "Firmware $($mount.Identity.Firmware)", "Left at: $where", "Seen to stop: $still") |
                Set-Content (Join-Path $OutDir 'summary.txt')
            $readings | Select-Object Axis, @{ n = 'To'; e = { Format-Number $_.To 2 } }, @{ n = 'Asked'; e = { Format-Number $_.Asked 2 } },
                @{ n = 'Seconds'; e = { Format-Number $_.Seconds 4 } }, @{ n = 'At'; e = { Format-Number $_.At 5 } } |
                Export-Csv (Join-Path $OutDir 'readings.csv') -NoTypeInformation
            Write-Host "Results: $OutDir"
        }
    }
    finally {
        if ($mount.Trace) { try { $mount.Trace.Dispose() } catch { } }
        if ($serial) { try { $serial.Dispose() } catch { } }
    }
}
