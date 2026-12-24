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
    # Which conditions to run; all but goto unless given.
    [string[]] $Groups,
    [ValidateRange(1, 1000)] [int] $Repeats = 10,
    # Adds the conditions that start with a short GoTo.
    [switch] $IncludeGoTo,
    [ValidateRange(0.5, 100)] [double] $MeasureSeconds = 10,
    # Fixes the order of the trials; one is chosen and recorded otherwise.
    [int] $Seed,
    [string] $OutDir,
    # A stand-in for the serial port, for trying the script without a mount.
    [scriptblock] $Transceive,
    # How the question before anything moves is put.
    [scriptblock] $Ask = { param($question) Read-Host $question },
    # Shortens the waits, for trying the script against a stand-in.
    [ValidateRange(0.01, 1)] [double] $Pace = 1,
    # Defines the functions and does nothing else.
    [switch] $LoadOnly
)
$ErrorActionPreference = 'Stop'

$SiderealDaySeconds = 86164.0905
# Neither axis goes further than this from where the run started; one further out than the second is brought back.
$TravelLimitDegrees = 20.0
$TravelReturnDegrees = 15.0
$FastestMultiple = 8
# The faults seen are 0.17 % and 0.29 %; good trials were within 0.003 %.
$WrongBeyondPercent = 0.05
# The short look before an action scatters by nearly that on a good mount, so it is allowed twice as much: still well
# under the faults.
$WrongBeforeBeyondPercent = 0.1
# A fitted speed is judged only when its standard error is this small. After an action the window is long and a fifth
# of the limit is asked; the short window before one allows half the limit.
$MostUncertainPercent = $WrongBeyondPercent / 5
$MostUncertainBeforePercent = $WrongBeyondPercent / 2
# A finished run brings back an axis further than this from where it started.
$HomeWithinDegrees = 0.05
# An axis is still when two readings of its counts differ by no more than this.
$StillWithinCounts = 2

# ---- Talking to the controller --------------------------------------------------------------------------------

# A mount: how a frame is exchanged, and what has been learnt of it. The transceive scriptblock takes a command
# without its carriage return and gives back what was received, or nothing when the controller is silent.
function New-Mount([scriptblock] $transceive) {
    [pscustomobject]@{ Transceive = $transceive; Trace = $null; Identity = $null; Origin = $null; LowVoltage = $false }
}

# How many digits the reply to a command has, or nothing where that is not fixed. As GS Mounts' driver has it.
function Get-ReplyLength([string] $body) {
    switch -CaseSensitive ($body[0]) {
        { $_ -cin 'a', 'b', 'e', 'q' } { return 6 }
        { $_ -cin 'K', 'L' } { return 0 }
        'X' {
            $data = $body.Substring(2)
            if ($data -cmatch '^00..$') { return 8 }
            if ($data -clike '0F*') { return 32 }
        }
    }
}

# Sends a command (letter, axis, data) and gives the reply's data.
function Send-Mount($mount, [string] $body) {
    # :Q puts the controller into its bootloader, from which there is no way back here.
    if ($body[0] -ceq 'Q') { throw 'The bootloader command is never sent.' }
    $isRead = 'eabgq'.Contains($body[0]) -or ($body[0] -ceq 'X' -and $body.Substring(2) -match '^(00|0F)')
    $command = ":$body"
    $length = Get-ReplyLength $body
    $broken = $null
    for ($try = 1; $try -le ($isRead ? 3 : 1); $try++) {
        $received = & $mount.Transceive $command
        # A cable that echoes puts the command itself first.
        $lines = @("$received" -split "`r" | Where-Object { $_ })
        $reply = $lines | Where-Object { $_ -match '^[=!]' } | Select-Object -First 1
        # A reply cut short, or the late answer to an earlier command, is not this command's.
        $whole = $reply -and ($reply.StartsWith('!') -or
            ($reply -match '^=[0-9A-Fa-f]*$' -and ($null -eq $length -or $reply.Length - 1 -eq $length)))
        if ($mount.Trace) {
            $others = @($lines | Where-Object { $_ -cne $reply -and $_ -cne $command })
            $mount.Trace.WriteLine("$(Get-Date -Format 'HH:mm:ss.fff') $command $($reply ?? '(no reply)')" +
                ($reply -and -not $whole ? ' (not a whole reply)' : '') +
                ($others ? "  also received: $($others -join ' | ')" : ''))
        }
        if ($whole) {
            if ($reply.StartsWith('!')) { throw "The mount refused $command with $reply" }
            return $reply.Substring(1)
        }
        if ($reply) { $broken = $reply }
    }
    if ($broken) { throw "The mount's reply to $command was not a whole one: '$broken'" }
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
    $steps = @(foreach ($axis in 1, 2) { Read-Number (Send-Mount $mount "a$axis") })
    $counts = $null
    if ($advanced) {
        # Every speed and the travel bound are worked out from this, so it must read the same twice.
        $counts = @(foreach ($axis in 1, 2) {
                $first = [long][Convert]::ToInt32((Send-Mount $mount "X${axis}0002"), 16)
                $second = [long][Convert]::ToInt32((Send-Mount $mount "X${axis}0002"), 16)
                if ($first -ne $second -or $first -lt $steps[$axis - 1] -or $first -le 0) {
                    throw "Axis $axis's counts a revolution cannot be relied on: it read $first, then $second."
                }
                $first
            })
    }
    # A mount without the question refuses it with !0, an unknown command. Any other refusal (the motor running, not
    # energised, asleep), silence or a broken reply leaves pPEC unknown, which stops the run.
    $capabilities = try { Send-Mount $mount 'q1010000' }
    catch {
        if ("$_" -match 'refused .* with !0$') { $null }
        elseif ("$_" -match 'refused') { throw "Whether pPEC is on cannot be told, so nothing is run: $_" }
        else { throw }
    }
    [pscustomobject]@{
        Version      = $version
        Firmware     = '{0}.{1:D2}' -f $major, $minor
        Model        = $model
        StepsPerRev  = $steps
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
function Read-Sample($mount, [switch] $AnyWhere) {
    $data = Send-Mount $mount 'X10F00000000'
    if ($data.Length -ne 32) { throw "The position reply '$data' is not 32 digits" }
    $sample = [pscustomobject]@{
        Axis1  = [Convert]::ToInt32($data.Substring(0, 8), 16)
        Axis2  = [Convert]::ToInt32($data.Substring(8, 8), 16)
        Micros = [Convert]::ToUInt64($data.Substring(16, 16), 16)
    }
    if ($mount.Origin -and -not $AnyWhere) { Assert-InBounds $mount $sample }
    $sample
}

# An axis's speed in counts a second over a window: the least-squares slope of its counts against the controller's
# clock, so that nothing depends on this computer's timing.
function Measure-Speed($mount, [int] $axis, [double] $seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $times = [Collections.Generic.List[double]]::new()
    $counts = [Collections.Generic.List[double]]::new()
    $firstMicros = $null; $lastMicros = $null; $elapsed = 0.0
    $clockBad = $false
    do {
        $sample = Read-Sample $mount
        $micros = [double] $sample.Micros
        if ($null -eq $firstMicros) { $firstMicros = $micros } else {
            $step = $micros - $lastMicros
            # A 32-bit clock starts again from nothing: only from near the top to near the bottom.
            if ($step -lt 0 -and $lastMicros -gt 4294967296 - 1e8 -and $micros -lt 1e8) { $step += 4294967296 }
            # Samples are a fraction of a second apart. Anything else is a damaged reading or a restarted controller.
            if ($step -lt 0 -or $step -gt 3e7) {
                $clockBad = $true
                if ($mount.Trace) { $mount.Trace.WriteLine("# the controller's clock went from $lastMicros to $micros us: this speed is not fitted") }
            }
            $elapsed += $step / 1e6
        }
        $lastMicros = $micros
        $times.Add($elapsed)
        $counts.Add($axis -eq 1 ? $sample.Axis1 : $sample.Axis2)
        Start-Sleep -Milliseconds 50
    } while ($watch.Elapsed.TotalSeconds -lt $seconds)

    $speed = $null; $standardError = $null
    if ($times.Count -ge 6 -and -not $clockBad) {
        $meanT = [Linq.Enumerable]::Average($times)
        $meanC = [Linq.Enumerable]::Average($counts)
        $top = 0.0; $bottom = 0.0
        for ($i = 0; $i -lt $times.Count; $i++) {
            $top += ($times[$i] - $meanT) * ($counts[$i] - $meanC)
            $bottom += ($times[$i] - $meanT) * ($times[$i] - $meanT)
        }
        if ($bottom -gt 0) {
            $speed = $top / $bottom
            $residual = 0.0
            for ($i = 0; $i -lt $times.Count; $i++) {
                $miss = $counts[$i] - $meanC - $speed * ($times[$i] - $meanT)
                $residual += $miss * $miss
            }
            $standardError = [Math]::Sqrt($residual / ($times.Count - 2) / $bottom)
        }
    }
    [pscustomobject]@{ Speed = $speed; StandardError = $standardError; Samples = $times.Count }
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

# The status bits: 0x01 running, 0x40 energised, 0x400 a low supply, which is noted whenever it is seen.
function Get-Status($mount, [int] $axis) {
    $bits = [Convert]::ToInt32((Send-Mount $mount "X${axis}0001"), 16)
    if ($bits -band 0x400) { $mount.LowVoltage = $true }
    $bits
}

function Get-Running($mount, [int] $axis) { ((Get-Status $mount $axis) -band 1) -ne 0 }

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

# Stops both axes, and does not take the mount's word for it: it goes on until each axis says it is still and its
# counts are the same on two readings in a row, over a line that may go quiet and come back. One reply that says
# stopped may be a damaged one, or the late answer to another question. Never throws: it is what is done when
# something else has. Gives whether both were seen to stop.
function Stop-All($mount, [double] $Timeout = 60, [double] $Grace = 3) {
    # A session set to make every warning an error must not end the stopping at its first warning.
    $WarningPreference = 'Continue'
    $left = [Collections.Generic.List[int]]::new([int[]](1, 2))
    # Where each axis was when it last said it had stopped.
    $stoppedAt = @{}
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $atOnce = $false
    while ($true) {
        foreach ($axis in $left) {
            $refused = $false
            try { [void](Send-Mount $mount "K$axis") } catch { $refused = $true }
            # :L stops without slowing down: for a mount that did not take :K, or took it and went on.
            if ($refused -or $atOnce) { try { [void](Send-Mount $mount "L$axis") } catch { } }
        }
        $round = [Diagnostics.Stopwatch]::StartNew()
        do {
            foreach ($axis in @($left)) {
                try {
                    if (Get-Running $mount $axis) { $stoppedAt.Remove($axis); continue }
                    # Read wherever the axis is: one beyond its bound has to be seen to stop as well.
                    $sample = Read-Sample $mount -AnyWhere
                    $at = $axis -eq 1 ? $sample.Axis1 : $sample.Axis2
                    if ($stoppedAt.ContainsKey($axis) -and [Math]::Abs($at - $stoppedAt[$axis]) -le $StillWithinCounts) {
                        [void] $left.Remove($axis)
                    }
                    else { $stoppedAt[$axis] = $at }
                }
                catch { $stoppedAt.Remove($axis) }
            }
            if (-not $left.Count) { return $true }
            Start-Sleep -Milliseconds 100
        } while ($round.Elapsed.TotalSeconds -lt $Grace)
        if ($watch.Elapsed.TotalSeconds -ge $Timeout) { break }
        if (-not $atOnce) {
            Write-Warning 'The mount has not been seen to stop. Still trying: if it is moving, switch it off now.'
        }
        $atOnce = $true
    }
    foreach ($axis in $left) {
        Write-Warning "AXIS $axis MAY STILL BE MOVING: it has not been seen to stop. Switch the mount off."
    }
    $false
}

# How far out an axis may be before it is brought back: less when long measurements could carry it to the limit. A
# wrong trial measures twice, and the waits add some seconds more.
function Get-ReturnBeyond([double] $measureSeconds) {
    $trialDegrees = (2 * $measureSeconds + 15) * $FastestMultiple * 360 / $SiderealDaySeconds
    [Math]::Min($TravelReturnDegrees, $TravelLimitDegrees - 1 - $trialDegrees)
}

# Brings back an axis that has gone further out than asked, until it passes where it started.
function Reset-Travel($mount, [double] $Beyond = $TravelReturnDegrees, [double] $StallSeconds = 10) {
    foreach ($axis in 1, 2) {
        $offset = Get-Offset $mount (Read-Sample $mount) $axis
        if ([Math]::Abs($offset) -le $Beyond) { continue }
        Write-Host ('Bringing axis {0} back {1:F1} degrees at {2} times sidereal.' -f $axis, [Math]::Abs($offset), $FastestMultiple)
        $direction = -[Math]::Sign($offset)
        Start-Axis $mount $axis ($direction * $FastestMultiple * (Get-Sidereal $mount $axis))
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $last = $offset
        while (($now = Get-Offset $mount (Read-Sample $mount) $axis) * $direction -lt 0) {
            if ($watch.Elapsed.TotalSeconds -ge $StallSeconds) {
                if ([Math]::Abs($now - $last) -lt 0.01) { throw "Axis $axis is not coming back: it has not moved in $StallSeconds seconds." }
                $last = $now
                $watch.Restart()
            }
            Start-Sleep -Milliseconds 50
        }
        Stop-Axis $mount $axis
    }
}

# Where the axes are from where the run started, in words. Read even when that is out of bounds.
function Get-Whereabouts($mount) {
    $origin = $mount.Origin
    try {
        $mount.Origin = $null
        $sample = Read-Sample $mount
        $mount.Origin = $origin
        'axis 1 {0:+0.00;-0.00;+0.00} degrees, axis 2 {1:+0.00;-0.00;+0.00} degrees from where the run started' -f
            (Get-Offset $mount $sample 1), (Get-Offset $mount $sample 2)
    }
    catch { 'unknown, the mount could not be read' }
    finally { $mount.Origin = $origin }
}

# Learns the mount, refuses one that cannot or must not be tested, and notes where it starts.
function Initialize-Mount($mount) {
    $mount.Identity = Get-Identity $mount
    if (-not $mount.Identity.Advanced) {
        throw "Firmware $($mount.Identity.Firmware) (reply $($mount.Identity.Version)) does not have the advanced command set."
    }
    # Digit B bit 1: the mount has pPEC. Digit A bits 1 and 0: it is on, or training. It changes the speed by design.
    $bits = $mount.Identity.Capabilities
    if ($bits -match '^[0-9A-Fa-f]{2}' -and ([Convert]::ToInt32($bits.Substring(1, 1), 16) -band 2) -and
        ([Convert]::ToInt32($bits.Substring(0, 1), 16) -band 3)) {
        throw 'pPEC (the periodic error correction kept in the mount) is on or training, and changes the speed by design. Turn it off in your mount software or hand controller, close that, then run this again.'
    }
    $status = @(foreach ($axis in 1, 2) { Get-Status $mount $axis })
    if (($status[0] -band 1) -or ($status[1] -band 1)) {
        throw 'An axis is already moving. Stop the mount (and close any other software using it), then run this again.'
    }
    foreach ($axis in 1, 2) {
        if (-not ($status[$axis - 1] -band 0x40)) { [void](Send-Mount $mount "X${axis}0505") }
    }
    $mount.Origin = $null
    $mount.Origin = Read-Sample $mount
}

# What is asked before anything moves. The counters read nothing when the mount is switched on, so figures far from
# zero show a mount that has been moved since, by this program or another.
function Get-StartQuestion($mount) {
    $degrees = foreach ($axis in 1, 2) {
        $counts = $axis -eq 1 ? $mount.Origin.Axis1 : $mount.Origin.Axis2
        $counts * 360.0 / $mount.Identity.CountsPerRev[$axis - 1]
    }
    Write-Host ("The mount's counters read axis 1 {0:+0.00;-0.00;+0.00} degrees, axis 2 {1:+0.00;-0.00;+0.00} degrees." -f $degrees)
    Write-Host 'Both read 0.00 just after switching on. Other figures mean it has moved since, or other software set them.'
    ('Counters: axis 1 {0:+0.00;-0.00;+0.00} degrees, axis 2 {1:+0.00;-0.00;+0.00} degrees. Is the mount at home, with both axes free to turn {2} degrees each way? Type yes to start' -f $degrees[0], $degrees[1], $TravelLimitDegrees)
}

# ---- Conditions and trials ------------------------------------------------------------------------------------

# A rate is given as a multiple of sidereal; below zero is the other way. Each trial starts an axis from a stop at
# Start, waits At seconds, takes the Action's steps, and expects the axis then to run at Expect.
function New-Condition($name, $group, $action = @(), [double] $start = 1, [double] $expect = $start, [double] $at = 0,
    [int] $axis = 1, [double] $goTo = 0) {
    # At half sidereal there are so few counts that the speed before the action needs a longer look.
    if (-not $at) { $at = [Math]::Abs($start) -lt 1 ? 10 : 3.5 }
    [pscustomobject]@{ Name = $name; Group = $group; Axis = $axis; Start = $start; At = $at; Action = @($action); Expect = $expect; GoTo = $goTo }
}

function Get-Conditions {
    $same = @{ Axis = 1; Rate = 1 }
    # 0.05 arcseconds a second against sidereal's 15.0410686.
    $slowDec = @{ Axis = 2; Rate = 0.05 / 15.0410686 }

    New-Condition 'control' 'control'
    foreach ($after in 0.2, 1, 3.5, 10) { New-Condition "resend-$after" 'same' $same -at $after }
    # As seen on the mount that showed the fault: the same rate, then at once a slow rate to the other axis.
    New-Condition 'resend-as-seen' 'same' $same, $slowDec
    New-Condition 'resend-twice' 'repeats' $same, $same
    New-Condition 'change-up-0.33' 'change' @{ Axis = 1; Rate = 1.0033 } -expect 1.0033
    New-Condition 'change-down-0.33' 'change' @{ Axis = 1; Rate = 0.9967 } -expect 0.9967
    New-Condition 'change-up-1' 'change' @{ Axis = 1; Rate = 1.01 } -expect 1.01
    New-Condition 'change-and-back' 'change' @{ Axis = 1; Rate = 1.01 }, @{ Pause = 2 }, $same
    foreach ($multiple in 0.5, 2, 8) {
        New-Condition "control-${multiple}x" 'speed' -start $multiple
        New-Condition "resend-${multiple}x" 'speed' @{ Axis = 1; Rate = $multiple } -start $multiple
    }
    New-Condition 'control-reverse' 'direction' -start -1
    New-Condition 'resend-reverse' 'direction' @{ Axis = 1; Rate = -1 } -start -1
    New-Condition 'control-dec' 'dec' -axis 2
    New-Condition 'resend-dec' 'dec' @{ Axis = 2; Rate = 1 } -axis 2
    New-Condition 'stop-first-same' 'workaround' @{ Stop = 1 }, $same
    New-Condition 'stop-first-change' 'workaround' @{ Stop = 1 }, @{ Axis = 1; Rate = 1.0033 } -expect 1.0033
    New-Condition 'other-axis' 'workaround' $slowDec
    New-Condition 'goto-control' 'goto' -goTo 2
    New-Condition 'goto-resend' 'goto' $same -goTo 2
}

# A short GoTo of axis 1, towards where the run started.
function Invoke-GoTo($mount, [double] $degrees) {
    $sample = Read-Sample $mount
    $towards = (Get-Offset $mount $sample 1) -gt 0 ? -1 : 1
    $target = [int]($sample.Axis1 + $towards * $degrees * $mount.Identity.CountsPerRev[0] / 360)
    [void](Send-Mount $mount ('X104{0:X8}{1}' -f $target, ('0' * 16)))
    $near = 0.1 * $mount.Identity.CountsPerRev[0] / 360
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 200
        # A mount may not show a GoTo as running at once, so it must also have arrived.
        $running = Get-Running $mount 1
        $short = [Math]::Abs((Read-Sample $mount).Axis1 - $target) -gt $near
        if ($watch.Elapsed.TotalSeconds -gt 120) { throw 'The GoTo did not finish in two minutes.' }
    } while ($running -or $short)
}

# A measured speed against what was commanded: its error and uncertainty in percent, and what that makes it.
function Get-Verdict($measured, [double] $commanded, [double] $mostUncertain = $MostUncertainPercent,
    [double] $wrongBeyond = $WrongBeyondPercent) {
    if ($null -eq $measured.StandardError) { return [pscustomobject]@{ Error = $null; Uncertainty = $null; Result = 'unmeasured' } }
    $percent = ($measured.Speed / $commanded - 1) * 100
    $uncertainty = [Math]::Abs($measured.StandardError / $commanded) * 100
    $result = if ($uncertainty -gt $mostUncertain) { 'unmeasured' }
    elseif ([Math]::Abs($percent) -gt $wrongBeyond) { 'WRONG' }
    else { 'ok' }
    [pscustomobject]@{ Error = $percent; Uncertainty = $uncertainty; Result = $result }
}

function Get-Rounded($value) { $null -eq $value ? $null : [Math]::Round($value, 4) }

# Waits, still watching that the mount answers and stays within its bound.
function Wait-Watching($mount, [double] $seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $seconds) {
        [void](Read-Sample $mount)
        Start-Sleep -Milliseconds ([int][Math]::Max(0, [Math]::Min(500, 1000 * ($seconds - $watch.Elapsed.TotalSeconds))))
    }
}

# Pace shortens every wait, for trying the script against a stand-in.
function Invoke-Trial($mount, $condition, [double] $MeasureSeconds = 10, [double] $Pace = 1) {
    $axis = $condition.Axis
    $sidereal = Get-Sidereal $mount $axis
    $settle = 1.0 * $Pace
    if ($condition.GoTo) { Invoke-GoTo $mount $condition.GoTo }

    Start-Axis $mount $axis ($condition.Start * $sidereal)
    $at = $condition.At * $Pace
    $before = $null
    # Long enough to measure before acting, once the axis is up to speed.
    if ($condition.At -ge 2) {
        Wait-Watching $mount $settle
        $before = Measure-Speed $mount $axis ($at - $settle)
    }
    else { Wait-Watching $mount $at }

    foreach ($step in $condition.Action) {
        if ($step.ContainsKey('Pause')) { Wait-Watching $mount ($step.Pause * $Pace) }
        elseif ($step.ContainsKey('Stop')) { Stop-Axis $mount $step.Stop }
        else { Start-Axis $mount $step.Axis ($step.Rate * (Get-Sidereal $mount $step.Axis)) }
    }

    Wait-Watching $mount $settle
    $after = Measure-Speed $mount $axis $MeasureSeconds
    $commanded = $condition.Expect * $sidereal
    $verdict = Get-Verdict $after $commanded
    $beforeVerdict = $before ? (Get-Verdict $before ($condition.Start * $sidereal) $MostUncertainBeforePercent $WrongBeforeBeyondPercent) : $null

    $repair = $null; $repairVerdict = $null
    if ($verdict.Result -eq 'WRONG') {
        Stop-Axis $mount $axis
        Start-Axis $mount $axis $commanded
        Wait-Watching $mount $settle
        $repair = Measure-Speed $mount $axis $MeasureSeconds
        $repairVerdict = Get-Verdict $repair $commanded
    }
    foreach ($each in 1, 2) { if (Get-Running $mount $each) { Stop-Axis $mount $each } }

    [pscustomobject]@{
        Time               = Get-Date -Format 'HH:mm:ss'
        Condition          = $condition.Name
        Group              = $condition.Group
        Axis               = $axis
        Commanded          = Get-Rounded $commanded
        Before             = Get-Rounded $before.Speed
        BeforeErrorPercent = Get-Rounded $beforeVerdict.Error
        BeforeResult       = $beforeVerdict.Result
        After              = Get-Rounded $after.Speed
        ErrorPercent       = Get-Rounded $verdict.Error
        UncertaintyPercent = Get-Rounded $verdict.Uncertainty
        Samples            = $after.Samples
        Result             = $verdict.Result
        Repair             = Get-Rounded $repair.Speed
        RepairResult       = $repairVerdict.Result
    }
}

# ---- Results --------------------------------------------------------------------------------------------------

function Write-Summary([string] $path, $mount, $trials, [System.Collections.IDictionary] $settings, [string] $outcome, [string] $leftAt) {
    $wrongBefore = {
        param($of)
        $judged = @($of | Where-Object BeforeResult -In 'ok', 'WRONG')
        if (-not $judged.Count) { return 'not measured' }
        '{0} of {1}' -f @($judged | Where-Object BeforeResult -EQ 'WRONG').Count, $judged.Count
    }
    $id = $mount.Identity
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('# Rate fault test'); $lines.Add('')
    $lines.Add("Outcome: $outcome"); $lines.Add('')
    if ($leftAt) { $lines.Add("Left at: $leftAt"); $lines.Add('') }
    $lines.Add('## Mount'); $lines.Add('')
    if ($id) {
        $lines.Add("- Firmware $($id.Firmware), model code $($id.Model) (reply to :e1 $($id.Version))")
        $lines.Add("- Steps a revolution $($id.StepsPerRev -join ', '); advanced counts a revolution $($id.CountsPerRev -join ', ')")
        $lines.Add("- Timer $($id.TimerHz) Hz; capabilities $($id.Capabilities ?? 'not given by this mount')")
        $lines.Add("- Mount reported low voltage during the run: $($mount.LowVoltage ? 'yes' : 'no')")
    }
    $lines.Add(''); $lines.Add('## Settings'); $lines.Add('')
    foreach ($key in $settings.Keys) { $lines.Add("- ${key}: $($settings[$key])") }
    $lines.Add(''); $lines.Add('## Results'); $lines.Add('')
    $lines.Add("Wrong is a speed more than $WrongBeyondPercent % from the commanded one, fitted with a standard error of no more than $MostUncertainPercent %;")
    $lines.Add('a looser fit is unmeasured. A trial already wrong before its action cannot be put down to the action. Fast and')
    $lines.Add('slow give how many of the wrong ran that way and the range of their errors. Repaired is right again after a stop')
    $lines.Add('and a start. Wrong before the action is out of the trials whose speed could be judged then.')
    $lines.Add("The short look before the action is judged against $WrongBeforeBeyondPercent %, as it scatters more than the long one.")
    $lines.Add('')
    $lines.Add('| Condition | Tried | Wrong | Wrong before the action | Fast, % | Slow, % | Unmeasured | Repaired |')
    $lines.Add('|---|---|---|---|---|---|---|---|')
    $spread = {
        param($errors)
        if (-not $errors) { return '0' }
        $range = $errors | Measure-Object -Minimum -Maximum
        '{0} ({1:+0.0000;-0.0000} to {2:+0.0000;-0.0000})' -f $range.Count, $range.Minimum, $range.Maximum
    }
    $order = @(Get-Conditions | ForEach-Object Name)
    foreach ($group in $trials | Group-Object Condition | Sort-Object { $order.IndexOf($_.Name) }) {
        $wrong = @($group.Group | Where-Object Result -EQ 'WRONG')
        $lines.Add(('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} |' -f $group.Name, $group.Count, $wrong.Count,
                (& $wrongBefore $group.Group),
                (& $spread @($wrong | Where-Object ErrorPercent -GT 0 | ForEach-Object ErrorPercent)),
                (& $spread @($wrong | Where-Object ErrorPercent -LT 0 | ForEach-Object ErrorPercent)),
                @($group.Group | Where-Object Result -EQ 'unmeasured').Count,
                @($wrong | Where-Object RepairResult -EQ 'ok').Count))
    }
    Set-Content -Path $path -Value $lines
}

# ---- The serial port ------------------------------------------------------------------------------------------

function Open-Serial([string] $name, [int] $baud) {
    $serial = [IO.Ports.SerialPort]::new($name, $baud, [IO.Ports.Parity]::None, 8, [IO.Ports.StopBits]::One)
    $serial.Handshake = [IO.Ports.Handshake]::None
    $serial.DtrEnable = $false
    $serial.RtsEnable = $false
    $serial.NewLine = "`r"
    $serial.ReadTimeout = 1000
    $serial.WriteTimeout = 1000
    try { $serial.Open() }
    catch {
        throw "Cannot open $name`: $($_.Exception.Message) Ports on this computer: $([IO.Ports.SerialPort]::GetPortNames() -join ', ')"
    }
    $serial
}

function Get-SerialTransceive($serial) {
    {
        param([string] $command)
        # Everything received is handed on, so that the trace shows it; only a line starting = or ! is a reply.
        $seen = [Collections.Generic.List[string]]::new()
        $stale = $serial.ReadExisting()
        if ($stale) { $seen.Add("(left over) $($stale -replace "`r", ' ')") }
        $serial.Write("$command`r")
        try {
            # Past an echo and the like, but not for ever past a port that keeps talking.
            do { $line = $serial.ReadLine(); $seen.Add($line) } until ($line -match '^[=!]' -or $seen.Count -ge 20)
        }
        catch [TimeoutException] { }
        $seen.Count ? (($seen -join "`r") + "`r") : $null
    }.GetNewClosure()
}

if ($LoadOnly) { return }

# ---- The run --------------------------------------------------------------------------------------------------

if (-not $MountIsClear) {
    throw 'This moves the mount. Put it at home, check both axes can turn 20 degrees each way, stay with it, and add -MountIsClear.'
}
# A session set to make every warning an error must not have a warning end the run, least of all while it is stopping.
$WarningPreference = 'Continue'
$known = @(Get-Conditions | ForEach-Object Group | Select-Object -Unique)
$asked = @($Groups | ForEach-Object { $_ -split ',' } | ForEach-Object Trim | Where-Object { $_ })
if (-not $asked) { $asked = @($known | Where-Object { $_ -ne 'goto' -or $IncludeGoTo }) }
foreach ($group in $asked) {
    if ($group -notin $known) { throw "There is no group '$group'. The groups are: $($known -join ', ')." }
    if ($group -eq 'goto' -and -not $IncludeGoTo) { throw 'The goto group makes GoTos: add -IncludeGoTo as well.' }
}
if ($IncludeGoTo -and 'goto' -notin $asked) { $asked += 'goto' }
if (-not $Transceive -and -not $Port) { throw "Give the serial port with -Port. Ports on this computer: $([IO.Ports.SerialPort]::GetPortNames() -join ', ')" }
if (-not $Seed) { $Seed = Get-Random -Minimum 1 -Maximum 100000 }
if ($OutDir -and ('trials.csv', 'summary.md', 'trace.log' | Where-Object { Test-Path (Join-Path $OutDir $_) })) {
    throw "$OutDir already holds a run's results. Give another folder, or leave -OutDir out."
}

# Every condition the asked number of times, shuffled so that none is tied to a time of the run.
$plan = @(foreach ($i in 1..$Repeats) { Get-Conditions | Where-Object Group -In $asked })
$random = [Random]::new($Seed)
for ($i = $plan.Count - 1; $i -gt 0; $i--) {
    $j = $random.Next($i + 1)
    $plan[$i], $plan[$j] = $plan[$j], $plan[$i]
}

$serial = $null
if (-not $Transceive) {
    $serial = Open-Serial $Port $Baud
    $Transceive = Get-SerialTransceive $serial
}
if (-not $OutDir) { $OutDir = Join-Path (Get-Location).Path "rate-test-$(Get-Date -Format 'yyyy-MM-dd-HHmmss')" }
[void](New-Item -ItemType Directory -Force -Path $OutDir)
$OutDir = (Resolve-Path $OutDir).Path

$mount = New-Mount $Transceive
$trace = [IO.StreamWriter]::new((Join-Path $OutDir 'trace.log'))
$trace.AutoFlush = $true
$mount.Trace = $trace
$trials = [Collections.Generic.List[object]]::new()
$settings = [ordered]@{
    Date = Get-Date -Format 'yyyy-MM-dd HH:mm'; Port = $serial ? "$Port at $Baud baud" : 'stand-in'
    Groups = $asked -join ', '; Repeats = $Repeats; 'Measure seconds' = $MeasureSeconds; Seed = $Seed; Pace = $Pace
}
$moving = $false
$outcome = 'stopped early (Ctrl+C)'
try {
    Initialize-Mount $mount
    Write-Host "Firmware $($mount.Identity.Firmware). $($plan.Count) trials; Ctrl+C stops the mount. Results in $OutDir"
    if ("$(& $Ask (Get-StartQuestion $mount))".Trim() -ne 'yes') { throw 'Not confirmed: nothing was moved.' }
    $moving = $true
    $number = 0
    foreach ($condition in $plan) {
        $number++
        $trace.WriteLine("# $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') trial $number of $($plan.Count): $($condition.Name)")
        Reset-Travel $mount -Beyond (Get-ReturnBeyond $MeasureSeconds)
        $trial = Invoke-Trial $mount $condition -MeasureSeconds $MeasureSeconds -Pace $Pace |
            Select-Object @{ Name = 'Trial'; Expression = { $number } }, *
        $trials.Add($trial)
        $trial | Export-Csv -Path (Join-Path $OutDir 'trials.csv') -Append -NoTypeInformation
        Write-Host ('{0} {1,4}/{2} {3,-18} error {4,8} %  {5}{6}' -f $trial.Time, $number, $plan.Count, $trial.Condition,
            $trial.ErrorPercent, $trial.Result, ($trial.RepairResult ? "  after stop and start: $($trial.RepairResult)" : ''))
    }
    Reset-Travel $mount -Beyond $HomeWithinDegrees
    $outcome = 'completed'
}
catch {
    $outcome = "stopped early: $($_.Exception.Message)"
    throw
}
finally {
    # First of all, and only for a mount this run has set moving.
    $leftAt = $null
    if ($moving) {
        # A trace that can no longer be written (a full disk, a folder gone) must not keep the stop from being sent,
        # nor each reply to it from being read: the stop goes on without the trace.
        try { $trace.WriteLine("# $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') stopping both axes") }
        catch {
            $mount.Trace = $null
            Write-Warning "The trace can no longer be written ($($_.Exception.Message)). Stopping the mount without it."
        }
        $still = Stop-All $mount -Timeout (60 * $Pace) -Grace (3 * $Pace)
        $leftAt = Get-Whereabouts $mount
        if (-not $still) { $leftAt += '. THE MOUNT WAS NOT SEEN TO STOP: an axis may still be moving' }
    }
    # Whatever goes wrong in saying how it ended, the trace and the port are closed.
    $summary = Join-Path $OutDir 'summary.md'
    try {
        if ($moving) { Write-Host "Left at: $leftAt" }
        try {
            Write-Summary $summary $mount $trials $settings $outcome $leftAt
            $summary = "Summary: $summary"
        }
        catch {
            $summary = "The summary could not be written ($($_.Exception.Message)); the trials are in $OutDir"
            Write-Warning $summary
        }
    }
    finally {
        try { $trace.Dispose() } catch { }
        if ($serial) { try { $serial.Dispose() } catch { } }
        Write-Host "Outcome: $outcome. $summary"
    }
}
