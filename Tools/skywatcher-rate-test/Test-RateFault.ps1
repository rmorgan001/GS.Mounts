#Requires -Version 7
<#
.SYNOPSIS
    Maps when a Sky-Watcher mount on the advanced command set runs at the wrong speed after being given a rate.
    THIS MOVES THE MOUNT.

.DESCRIPTION
    Talks to the motor controller directly over its serial port: no other software is involved. See README.md.
#>
param(
    [string] $Port,
    [int] $Baud = 115200,
    # Confirms that the mount may move and that someone is watching it.
    [switch] $MountIsClear,
    # Defines the functions and does nothing else.
    [switch] $LoadOnly
)
$ErrorActionPreference = 'Stop'

$SiderealDaySeconds = 86164.0905
# Neither axis goes further than this from where the run started; one further out than the second is brought back.
$TravelLimitDegrees = 20.0
$TravelReturnDegrees = 15.0
$FastestMultiple = 8

# ---- Talking to the controller --------------------------------------------------------------------------------

# A mount: how a frame is exchanged, and what has been learnt of it. The transceive scriptblock takes a command
# without its carriage return and gives back what was received, or nothing when the controller is silent.
function New-Mount([scriptblock] $transceive) {
    [pscustomobject]@{ Transceive = $transceive; Trace = $null; Identity = $null; Origin = $null }
}

# Sends a command (letter, axis, data) and gives the reply's data.
function Send-Mount($mount, [string] $body) {
    # :Q puts the controller into its bootloader, from which there is no way back here.
    if ($body[0] -ceq 'Q') { throw 'The bootloader command is never sent.' }
    $isRead = 'eabgq'.Contains($body[0]) -or ($body[0] -ceq 'X' -and $body.Substring(2) -match '^(00|0F)')
    $command = ":$body"
    for ($try = 1; $try -le ($isRead ? 3 : 1); $try++) {
        $received = & $mount.Transceive $command
        # A cable that echoes puts the command itself first.
        $reply = "$received" -split "`r" | Where-Object { $_ -match '^[=!]' } | Select-Object -First 1
        if ($mount.Trace) { $mount.Trace.WriteLine("$(Get-Date -Format 'HH:mm:ss.fff') $command $($reply ?? '(no reply)')") }
        if ($reply) {
            if ($reply.StartsWith('!')) { throw "The mount refused $command with $reply" }
            return $reply.Substring(1)
        }
    }
    throw "The mount gave no reply to $command"
}

# A number in the older commands' replies: bytes in hex, the least significant first.
function Read-Number([string] $data) {
    $value = [long] 0
    for ($i = 0; $i -lt $data.Length; $i += 2) { $value += [long][Convert]::ToByte($data.Substring($i, 2), 16) -shl (4 * $i) }
    $value
}

function Get-Identity($mount) {
    $version = Send-Mount $mount 'e1'
    $major = [Convert]::ToInt32($version.Substring(0, 2), 16)
    $minor = [Convert]::ToInt32($version.Substring(2, 2), 16)
    $model = [Convert]::ToInt32($version.Substring(4, 2), 16)
    $number = ($major -shl 16) -bor ($minor -shl 8) -bor $model
    # The firmware has the advanced commands after 3.34.00, except where Sky-Watcher says not to use them.
    $advanced = -not ($model -eq 165 -and ($major -lt 3 -or ($major -eq 3 -and $minor -lt 40))) `
        -and $number -ne 0x038207 -and $number -gt 0x032200
    $counts = $null
    if ($advanced) {
        $counts = @(foreach ($axis in 1, 2) { [long][Convert]::ToInt32((Send-Mount $mount "X${axis}0002"), 16) })
    }
    $capabilities = try { Send-Mount $mount 'q1010000' } catch { $null }
    [pscustomobject]@{
        Version      = $version
        Firmware     = '{0}.{1:D2}' -f $major, $minor
        Model        = $model
        StepsPerRev  = @(foreach ($axis in 1, 2) { Read-Number (Send-Mount $mount "a$axis") })
        TimerHz      = Read-Number (Send-Mount $mount 'b1')
        CountsPerRev = $counts
        Advanced     = $advanced
        Capabilities = $capabilities
    }
}

# A rate as the advanced set takes it: counts a second times 1024, two's complement, sixteen digits.
function Format-Rate([double] $countsPerSecond) {
    ([long][Math]::Round($countsPerSecond * 1024, [MidpointRounding]::AwayFromZero)).ToString('X16')
}

# ---- Measuring ------------------------------------------------------------------------------------------------

# Both axes' counts and the controller's microsecond clock, in one reply.
function Read-Sample($mount) {
    $data = Send-Mount $mount 'X10F00000000'
    if ($data.Length -ne 32) { throw "The position reply '$data' is not 32 digits" }
    $sample = [pscustomobject]@{
        Axis1  = [Convert]::ToInt32($data.Substring(0, 8), 16)
        Axis2  = [Convert]::ToInt32($data.Substring(8, 8), 16)
        Micros = [Convert]::ToUInt64($data.Substring(16, 16), 16)
    }
    if ($mount.Origin) { Assert-InBounds $mount $sample }
    $sample
}

# An axis's speed in counts a second over a window: the least-squares slope of its counts against the controller's
# clock, so that nothing depends on this computer's timing.
function Measure-Speed($mount, [int] $axis, [double] $seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $times = [Collections.Generic.List[double]]::new()
    $counts = [Collections.Generic.List[double]]::new()
    $firstMicros = $null; $lastMicros = $null; $elapsed = 0.0
    do {
        $sample = Read-Sample $mount
        $micros = [double] $sample.Micros
        if ($null -eq $firstMicros) { $firstMicros = $micros } else {
            $step = $micros - $lastMicros
            # A 32-bit clock starts again from nothing.
            if ($step -lt 0) { $step += 4294967296 }
            $elapsed += $step / 1e6
        }
        $lastMicros = $micros
        $times.Add($elapsed)
        $counts.Add($axis -eq 1 ? $sample.Axis1 : $sample.Axis2)
        Start-Sleep -Milliseconds 100
    } while ($watch.Elapsed.TotalSeconds -lt $seconds)

    $speed = $null
    if ($times.Count -ge 6) {
        $meanT = [Linq.Enumerable]::Average($times)
        $meanC = [Linq.Enumerable]::Average($counts)
        $top = 0.0; $bottom = 0.0
        for ($i = 0; $i -lt $times.Count; $i++) {
            $top += ($times[$i] - $meanT) * ($counts[$i] - $meanC)
            $bottom += ($times[$i] - $meanT) * ($times[$i] - $meanT)
        }
        if ($bottom -gt 0) { $speed = $top / $bottom }
    }
    [pscustomobject]@{ Speed = $speed; Samples = $times.Count }
}

# ---- Moving ---------------------------------------------------------------------------------------------------

# How far an axis is from where the run started, in degrees.
function Get-Offset($mount, $sample, [int] $axis) {
    $counts = $axis -eq 1 ? $sample.Axis1 - $mount.Origin.Axis1 : $sample.Axis2 - $mount.Origin.Axis2
    $counts * 360.0 / $mount.Identity.CountsPerRev[$axis - 1]
}

function Assert-InBounds($mount, $sample) {
    foreach ($axis in 1, 2) {
        $offset = Get-Offset $mount $sample $axis
        if ([Math]::Abs($offset) -gt $TravelLimitDegrees) {
            throw ('Axis {0} is {1:F1} degrees from where it started; the limit is {2} degrees.' -f $axis, $offset, $TravelLimitDegrees)
        }
    }
}

# An axis's sidereal speed in counts a second.
function Get-Sidereal($mount, [int] $axis) { $mount.Identity.CountsPerRev[$axis - 1] / $SiderealDaySeconds }

function Get-Running($mount, [int] $axis) { ([Convert]::ToInt32((Send-Mount $mount "X${axis}0001"), 16) -band 1) -ne 0 }

function Start-Axis($mount, [int] $axis, [double] $countsPerSecond) {
    [void](Send-Mount $mount "X${axis}02$(Format-Rate $countsPerSecond)")
}

# Stops an axis and waits until the mount says it has.
function Stop-Axis($mount, [int] $axis, [double] $Timeout = 10) {
    [void](Send-Mount $mount "K$axis")
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (Get-Running $mount $axis) {
        if ($watch.Elapsed.TotalSeconds -gt $Timeout) { throw "Axis $axis did not stop in $Timeout seconds." }
        Start-Sleep -Milliseconds 100
    }
}

# Tells both axes to stop, by whatever works. Never throws: it is what is done when something else has.
function Stop-All($mount) {
    foreach ($axis in 1, 2) {
        try { [void](Send-Mount $mount "K$axis") }
        catch {
            try { [void](Send-Mount $mount "L$axis") }
            catch { Write-Warning "AXIS $axis MAY STILL BE MOVING: $_ Switch the mount off if it is." }
        }
    }
}

# Brings back an axis that has gone a long way out, until it passes where it started.
function Reset-Travel($mount) {
    foreach ($axis in 1, 2) {
        $offset = Get-Offset $mount (Read-Sample $mount) $axis
        if ([Math]::Abs($offset) -le $TravelReturnDegrees) { continue }
        Write-Host ('Bringing axis {0} back {1:F1} degrees; this takes some minutes.' -f $axis, [Math]::Abs($offset))
        $direction = -[Math]::Sign($offset)
        Start-Axis $mount $axis ($direction * $FastestMultiple * (Get-Sidereal $mount $axis))
        while ((Get-Offset $mount (Read-Sample $mount) $axis) * $direction -lt 0) { Start-Sleep -Milliseconds 100 }
        Stop-Axis $mount $axis
    }
}

# Learns the mount, refuses one that cannot or must not be tested, and notes where it starts.
function Initialize-Mount($mount) {
    $mount.Identity = Get-Identity $mount
    if (-not $mount.Identity.Advanced) {
        throw "Firmware $($mount.Identity.Firmware) (reply $($mount.Identity.Version)) does not have the advanced command set."
    }
    $status = @(foreach ($axis in 1, 2) { [Convert]::ToInt32((Send-Mount $mount "X${axis}0001"), 16) })
    if (($status[0] -band 1) -or ($status[1] -band 1)) {
        throw 'An axis is already moving. Stop the mount (and close any other software using it), then run this again.'
    }
    foreach ($axis in 1, 2) {
        if (-not ($status[$axis - 1] -band 0x40)) { [void](Send-Mount $mount "X${axis}0505") }
    }
    $mount.Origin = $null
    $mount.Origin = Read-Sample $mount
}

if ($LoadOnly) { return }
