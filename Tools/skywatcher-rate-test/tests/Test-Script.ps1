#Requires -Version 7
# Tries Test-RateFault.ps1 against a stand-in mount. Run: pwsh -NoProfile -File Test-Script.ps1
# -Only runs the tests whose names match.
param([string] $Only = '.')
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..\Test-RateFault.ps1'
. $script -LoadOnly
. (Join-Path $PSScriptRoot 'StandIn.ps1')

$failures = [Collections.Generic.List[string]]::new()
$passes = 0
function Test([string] $name, [scriptblock] $body) {
    if ($name -notmatch $Only) { return }
    try { & $body; $script:passes++ }
    catch { $script:failures.Add("$name : $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))") }
}
function Assert-Equal($actual, $expected) { if ($actual -ne $expected) { throw "expected '$expected', got '$actual'" } }
function Assert-Near($actual, [double] $expected, [double] $within) {
    if ($null -eq $actual -or [Math]::Abs($actual - $expected) -gt $within) { throw "expected $expected +- $within, got '$actual'" }
}
function Assert-Throws([scriptblock] $body, [string] $like) {
    try { & $body } catch { if ("$_" -notmatch $like) { throw "threw '$_', not '$like'" }; return }
    throw "did not throw '$like'"
}
function New-Pair { $s = New-StandIn; $s, (New-Mount $s.Transceive) }
$sidereal = 36096000 / 86164.0905

# ---- Task 1: talking and measuring

Test 'a rate is the counts a second times 1024, in sixteen digits' {
    Assert-Equal (Format-Rate $sidereal) '0000000000068BB0'
    Assert-Equal (Format-Rate (-$sidereal)) 'FFFFFFFFFFF97450'
}

Test 'the identity is read from the mount' {
    $s, $mount = New-Pair
    $id = Get-Identity $mount
    Assert-Equal $id.Firmware '3.47'
    Assert-Equal $id.Model 0x24
    Assert-Equal $id.CountsPerRev[0] 36096000
    Assert-Equal $id.Advanced $true
}

Test 'old and excluded firmware is not advanced' {
    foreach ($version in '032200', '038207', '0327A5') {
        $s, $mount = New-Pair
        $s.State.Version = $version
        Assert-Equal (Get-Identity $mount).Advanced $false
    }
}

Test 'a sample is both axes and the controller clock' {
    $mount = New-Mount { param($c) "=0089B2020089B20000000000E93FB8DA`r" }
    $sample = Read-Sample $mount
    Assert-Equal $sample.Axis1 9024002
    Assert-Equal $sample.Axis2 9024000
    Assert-Equal $sample.Micros 3913267418
}

Test 'counts below zero are read as such' {
    $mount = New-Mount { param($c) "=FFFFFFFF800000000000000000000001`r" }
    $sample = Read-Sample $mount
    Assert-Equal $sample.Axis1 -1
    Assert-Equal $sample.Axis2 ([int]::MinValue)
}

Test 'speed is fitted against the controller clock' {
    $s, $mount = New-Pair
    [void](Send-Mount $mount ('X102' + (Format-Rate $sidereal)))
    $measured = Measure-Speed $mount 1 2
    Assert-Near $measured.Speed $sidereal 0.5
    if ($measured.Samples -lt 6) { throw "only $($measured.Samples) samples" }
}

Test 'speed is right across the clock wrapping' {
    $state = @{ n = 0 }
    $mount = New-Mount {
        param($c)
        $state.n++
        $micros = (4294967296 - 300000 + $state.n * 100000) % 4294967296
        "={0:X8}{1:X8}{2:X16}`r" -f (1000 + $state.n * 40), 0, [uint64] $micros
    }.GetNewClosure()
    Assert-Near (Measure-Speed $mount 1 1).Speed 400 0.01
}

Test 'too few samples give no speed' {
    $s, $mount = New-Pair
    $slow = New-Mount { param($c) Start-Sleep -Milliseconds 300; & $s.Transceive $c }.GetNewClosure()
    Assert-Equal (Measure-Speed $slow 1 0.7).Speed $null
}

Test 'an echoed command is passed over' {
    $s, $mount = New-Pair
    $s.State.Echo = $true
    Assert-Equal (Send-Mount $mount 'e1') '032F24'
}

Test 'a refusal names its code' {
    $s, $mount = New-Pair
    $s.State.RefuseK = $true
    Assert-Throws { Send-Mount $mount 'K1' } '!2'
}

Test 'a read is asked three times and a motion command once' {
    $s, $mount = New-Pair
    $s.State.Silent = '.'
    Assert-Throws { Send-Mount $mount 'X10001' } 'no reply'
    Assert-Equal $s.State.Received.Count 3
    $s.State.Received.Clear()
    Assert-Throws { Send-Mount $mount ('X102' + (Format-Rate 1)) } 'no reply'
    Assert-Equal $s.State.Received.Count 1
}

Test 'the bootloader command is never sent' {
    $s, $mount = New-Pair
    Assert-Throws { Send-Mount $mount 'Q1' } 'never'
    Assert-Equal $s.State.Received.Count 0
}

# ---- Task 2: moving it safely

function New-Ready { $s, $mount = New-Pair; Initialize-Mount $mount; $s, $mount }
function Get-Motion($s) { @($s.State.Received | Where-Object { $_ -match '^:(K|L|X[12](02|04|05))' }) }
$degree = 36096000 / 360

Test 'initialising learns the mount and where it starts' {
    $s, $mount = New-Ready
    Assert-Equal $mount.Identity.Firmware '3.47'
    Assert-Equal $mount.Origin.Axis1 9024002
    Assert-Equal (Get-Motion $s).Count 0
}

Test 'an axis that is not energised is energised' {
    $s, $mount = New-Pair
    $s.State.Axes['2'].Energised = $false
    Initialize-Mount $mount
    Assert-Equal ((Get-Motion $s) -join ' ') ':X20505'
}

Test 'a mount that is moving is refused before anything is sent to move it' {
    $s, $mount = New-Pair
    $s.State.Axes['1'].Running = $true
    Assert-Throws { Initialize-Mount $mount } 'moving'
    Assert-Equal (Get-Motion $s).Count 0
}

Test 'a mount without the advanced set is refused' {
    $s, $mount = New-Pair
    $s.State.Version = '032200'
    Assert-Throws { Initialize-Mount $mount } 'advanced'
    Assert-Equal (Get-Motion $s).Count 0
}

Test 'start then stop leaves the axis stopped' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    Assert-Equal $s.State.Axes['1'].Running $true
    Stop-Axis $mount 1
    Assert-Equal $s.State.Axes['1'].Running $false
}

Test 'an axis that will not stop is said so' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.NeverStops = $true
    Assert-Throws { Stop-Axis $mount 1 -Timeout 1 } 'did not stop'
}

Test 'twenty degrees is as far as either axis may be' {
    $s, $mount = New-Ready
    foreach ($axis in '1', '2') {
        $s, $mount = New-Ready
        $s.State.Axes[$axis].Position += 19 * $degree
        [void](Read-Sample $mount)
        $s.State.Axes[$axis].Position -= 40 * $degree
        Assert-Throws { Read-Sample $mount } '20 degrees'
    }
}

Test 'an axis far out is brought back no faster than eight times sidereal' {
    $s, $mount = New-Ready
    $s.State.TimeScale = 100
    $s.State.Axes['1'].Position += 16 * $degree
    $s.State.Axes['2'].Position -= 16 * $degree
    Reset-Travel $mount
    Assert-Near ($s.State.Axes['1'].Position - $mount.Origin.Axis1) 0 $degree
    Assert-Near ($s.State.Axes['2'].Position - $mount.Origin.Axis2) 0 $degree
    foreach ($c in $s.State.Received | Where-Object { $_ -match '^:X[12]02' }) {
        $speed = [Math]::Abs([Convert]::ToInt64($c.Substring(5), 16) / 1024)
        if ($speed -gt 8.001 * $sidereal) { throw "commanded $speed" }
    }
    Assert-Equal $s.State.Axes['1'].Running $false
    Assert-Equal $s.State.Axes['2'].Running $false
}

Test 'an axis near enough is left where it is' {
    $s, $mount = New-Ready
    $s.State.Axes['1'].Position += 14 * $degree
    Reset-Travel $mount
    Assert-Equal (Get-Motion $s).Count 0
}

Test 'stopping everything falls back to stopping at once, and never throws' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.Received.Clear()
    $s.State.RefuseK = $true
    Assert-Equal (Stop-All $mount) $true
    Assert-Equal ((Get-Motion $s) -join ' ') ':K1 :L1 :K2 :L2'
    Assert-Equal $s.State.Axes['1'].Running $false
    $s.State.Silent = '.'
    Assert-Equal (Stop-All $mount -Timeout 1 -Grace 0.2 3> $null) $false
}

# ---- Task 3: conditions, trials and what is written

$out = Join-Path ([IO.Path]::GetTempPath()) "rate-test-$([guid]::NewGuid().ToString('N'))"
function Invoke-Run($s, [string] $name, [hashtable] $with = @{}) {
    $s.State.TimeScale = 20
    $folder = Join-Path $out $name
    $arguments = @{ MountIsClear = $true; Transceive = $s.Transceive; OutDir = $folder; Pace = 0.2; MeasureSeconds = 1; Repeats = 1; Seed = 7; Ask = { 'yes' } }
    foreach ($k in $with.Keys) { $arguments[$k] = $with[$k] }
    & $script @arguments 6> $null
    $folder
}
function Get-Trials($folder) { @(Import-Csv (Join-Path $folder 'trials.csv')) }

Test 'a fault given to a running axis is found, sized, and repaired by stopping first' {
    $s = New-StandIn
    $s.State.FaultFactor = 1.00167
    $folder = Invoke-Run $s 'fast' @{ Groups = 'control', 'same', 'workaround'; Repeats = 2 }
    $trials = Get-Trials $folder
    foreach ($t in $trials | Where-Object Condition -EQ 'control') { Assert-Equal $t.Result 'ok' }
    $resent = @($trials | Where-Object Condition -EQ 'resend-3.5')
    Assert-Equal $resent.Count 2
    foreach ($t in $resent) {
        Assert-Equal $t.Result 'WRONG'
        Assert-Near ([double]$t.ErrorPercent) 0.167 0.01
        Assert-Equal $t.RepairResult 'ok'
    }
    foreach ($t in $trials | Where-Object { $_.Condition -in 'stop-first-same', 'stop-first-change', 'other-axis' }) {
        Assert-Equal $t.Result 'ok'
    }
    $summary = Get-Content (Join-Path $folder 'summary.md') -Raw
    foreach ($want in '3\.47', 'completed', '\| resend-3\.5 \| 2 \| 2 \| 0 of 2 \| 2 \(\+0\.1[67]\d* to \+0\.1[67]\d*\) \| 0 \| 0 \| 2 \|', '\| control \| 2 \| 0 \|') {
        if ($summary -notmatch $want) { throw "summary lacks $want" }
    }
    if (-not (Select-String -Path (Join-Path $folder 'trace.log') -Pattern ':X10F00000000 =' -Quiet)) { throw 'no trace' }
    Assert-Equal $s.State.Axes['1'].Running $false
    Assert-Equal $s.State.Axes['2'].Running $false
}

Test 'a slow fault is recorded with its sign' {
    $s = New-StandIn
    $s.State.FaultFactor = 0.99710
    $trials = Get-Trials (Invoke-Run $s 'slow' @{ Groups = 'same' })
    foreach ($t in $trials) { Assert-Near ([double]$t.ErrorPercent) -0.29 0.01 }
}

Test 'every condition runs the asked number of times, in an order its seed fixes' {
    $names = { param($folder) (Get-Trials $folder | ForEach-Object Condition) -join ',' }
    $one = & $names (Invoke-Run (New-StandIn) 'order1' @{ Groups = 'control', 'same', 'dec'; Repeats = 2 })
    $two = & $names (Invoke-Run (New-StandIn) 'order2' @{ Groups = 'control', 'same', 'dec'; Repeats = 2 })
    Assert-Equal $one $two
    $counted = @($one -split ',' | Group-Object)
    Assert-Equal $counted.Count 8
    foreach ($g in $counted) { Assert-Equal $g.Count 2 }
}

Test 'without the goto group there is no GoTo and nothing faster than eight times sidereal' {
    $s = New-StandIn
    $trials = Get-Trials (Invoke-Run $s 'all')
    Assert-Equal $trials.Count (@(Get-Conditions | Where-Object Group -NE 'goto').Count)
    foreach ($t in $trials) { if ($t.Result -ne 'ok') { throw "$($t.Condition) $($t.Result) $($t.ErrorPercent)" } }
    if ($s.State.Received -match '^:X[12]04') { throw 'sent a GoTo' }
    foreach ($c in $s.State.Received | Where-Object { $_ -match '^:X[12]02' }) {
        if ([Math]::Abs([Convert]::ToInt64($c.Substring(5), 16) / 1024) -gt 8.001 * $sidereal) { throw "commanded $c" }
    }
}

Test 'the goto group runs when asked' {
    $s = New-StandIn
    $trials = Get-Trials (Invoke-Run $s 'goto' @{ Groups = 'goto'; IncludeGoTo = $true })
    Assert-Equal $trials.Count 2
    Assert-Equal (@($s.State.Received -match '^:X104')).Count 2
}

Test 'the goto group is not run by naming it alone, nor an unknown group' {
    $s = New-StandIn
    Assert-Throws { Invoke-Run $s 'no-goto' @{ Groups = 'goto' } } 'IncludeGoTo'
    Assert-Throws { Invoke-Run $s 'unknown' @{ Groups = 'nonsense' } } 'nonsense'
    Assert-Equal $s.State.Received.Count 0
}

Test 'without the switch nothing is sent' {
    $s = New-StandIn
    Assert-Throws { & $script -Transceive $s.Transceive } 'MountIsClear'
    Assert-Equal $s.State.Received.Count 0
}

Test 'a mount that is moving is left moving' {
    $s = New-StandIn
    $s.State.Axes['1'].Running = $true
    Assert-Throws { Invoke-Run $s 'busy' } 'moving'
    if ($s.State.Received -match '^:(K|L)') { throw 'stopped a mount it had not started' }
}

Test 'a mount that falls silent ends the run, is told to stop, and keeps what was done' {
    $s = New-StandIn
    $s.State.DiesAfter = 150
    $folder = Join-Path $out 'silent'
    Assert-Throws { Invoke-Run $s 'silent' @{ Groups = 'control', 'same'; Repeats = 5 } 3> $null } 'no reply'
    foreach ($want in ':K1', ':L1', ':K2', ':L2') { if ($s.State.Received -cnotcontains $want) { throw "never sent $want" } }
    if ((Get-Trials $folder).Count -lt 1) { throw 'no finished trials kept' }
    if ((Get-Content (Join-Path $folder 'summary.md') -Raw) -notmatch 'stopped early') { throw 'summary does not say so' }
}

Test 'a trace that can no longer be written does not keep the axes from being stopped' {
    $s = New-StandIn
    $inner = $s.Transceive
    $sent = @{ Count = 0 }
    # The run's own trace is closed under it at the fortieth command, as a full disk or a folder gone would do.
    $s.Transceive = { param([string] $command) if (++$sent.Count -eq 40) { $trace.Dispose() }; & $inner $command }
    $folder = Join-Path $out 'notrace'
    $warned = [Collections.Generic.List[string]]::new()
    # At this pace the run gives the stop 30 seconds to be seen in, which it needs a fraction of.
    $with = @{ Groups = 'control'; Repeats = 5; Pace = 0.5 }
    Assert-Throws { Invoke-Run $s 'notrace' $with 3>&1 | ForEach-Object { $warned.Add("$_") } } 'closed'
    foreach ($want in ':K1', ':K2') { if ($s.State.Received -cnotcontains $want) { throw "never sent $want" } }
    # The stop is seen as well as sent. A trace not let go of would throw away every reply to it: the stop would be
    # sent over and over, and the run would end saying an axis may still be moving, of a mount that stopped at once.
    if (-not ($warned -match 'trace can no longer be written')) { throw "warned: $warned" }
    if ($warned -match 'may still be moving') { throw "warned: $warned" }
    $summary = Get-Content (Join-Path $folder 'summary.md') -Raw
    if ($summary -notmatch 'stopped early') { throw 'summary does not say so' }
    $want = '(?m)^Left at: axis 1 [+-]\d+\.\d\d degrees, axis 2 [+-]\d+\.\d\d degrees from where the run started\r?$'
    if ($summary -notmatch $want) { throw "summary: $summary" }
}

Test 'too few readings are unmeasured, not ok' {
    $s, $mount = New-Ready
    $slow = New-Mount { param($c) Start-Sleep -Milliseconds 300; & $s.Transceive $c }.GetNewClosure()
    $slow.Identity = $mount.Identity; $slow.Origin = $mount.Origin
    $trial = Invoke-Trial $slow (Get-Conditions | Where-Object Name -EQ 'control') -MeasureSeconds 0.7 -Pace 0.1
    Assert-Equal $trial.Result 'unmeasured'
}

Test 'groups can be given as one comma separated word, as from a command prompt' {
    $folder = Invoke-Run (New-StandIn) 'comma' @{ Groups = 'control,dec' }
    Assert-Equal (Get-Trials $folder).Count 3
}

Test 'a port that is not there is said plainly' {
    Assert-Throws { & $script -Port NOSUCHPORT -MountIsClear -OutDir (Join-Path $out 'noport') } 'NOSUCHPORT'
}

# ---- what the review found

Test 'a speed fitted too loosely to judge is unmeasured, never wrong or ok' {
    $s = New-StandIn
    $s.State.Noise = 400
    $trials = Get-Trials (Invoke-Run $s 'noisy' @{ Groups = 'control'; Repeats = 3 })
    foreach ($t in $trials) {
        Assert-Equal $t.Result 'unmeasured'
        if ([double]$t.UncertaintyPercent -le 0.01) { throw "uncertainty $($t.UncertaintyPercent)" }
        if ([int]$t.Samples -lt 6) { throw "samples $($t.Samples)" }
    }
}

Test 'an axis already wrong before the action is shown as such, fast and slow apart' {
    $s = New-StandIn
    $s.State.StartFactor = 0.99710
    $folder = Invoke-Run $s 'startslow' @{ Groups = 'same' }
    $t = Get-Trials $folder | Where-Object Condition -EQ 'resend-3.5'
    Assert-Equal $t.BeforeResult 'WRONG'
    # The short look before the action is judged with up to 0.025 % of doubt, so no closer than that can be asked.
    Assert-Near ([double]$t.BeforeErrorPercent) -0.29 0.03
    $s = New-StandIn
    $s.State.StartFactor = 0.99710
    $folder = Invoke-Run $s 'startslow2' @{ Groups = 'control'; Repeats = 2 }
    $summary = Get-Content (Join-Path $folder 'summary.md') -Raw
    $want = '\| control \| 2 \| 2 \| 2 of 2 \| 0 \| 2 \(-0\.(28|29)\d* to -0\.(28|29)\d*\) \| 0 \|'
    if ($summary -notmatch $want) { throw "summary: $summary" }
}

Test 'the sequence the mount was seen to fail on is tried: the rate again, then a slow declination rate' {
    $s = New-StandIn
    $condition = Get-Conditions | Where-Object Name -EQ 'resend-as-seen'
    Assert-Equal $condition.Group 'same'
    Invoke-Run $s 'seen' @{ Groups = 'same' } | Out-Null
    $motion = (Get-Motion $s) -join ' '
    if ($motion -cnotmatch ':X1020000000000068BB0 :X2020000000000000592') { throw $motion }
}

Test 'pPEC on or training is refused before anything moves' {
    foreach ($bits in '227000', '127000') {
        $s = New-StandIn
        $s.State.Capabilities = $bits
        Assert-Throws { Invoke-Run $s "ppec$bits" @{ Groups = 'control' } } 'pPEC'
        Assert-Equal (Get-Motion $s).Count 0
    }
    $s = New-StandIn
    $s.State.Capabilities = '027000'
    Assert-Equal (Get-Trials (Invoke-Run $s 'ppecoff' @{ Groups = 'control' })).Count 1
}

Test 'a finished run brings the mount back to where it started and says where it left it' {
    $s = New-StandIn
    $folder = Invoke-Run $s 'home' @{ Groups = 'control'; Repeats = 4 }
    foreach ($axis in '1', '2') {
        $start = $axis -eq '1' ? 9024002 : 9024000
        Assert-Near (($s.State.Axes[$axis].Position - $start) / $degree) 0 0.15
        Assert-Equal $s.State.Axes[$axis].Running $false
    }
    $summary = Get-Content (Join-Path $folder 'summary.md') -Raw
    if ($summary -notmatch 'Left at: axis 1 [+-]?\d\.\d+ degrees, axis 2 [+-]?\d\.\d+ degrees from where the run started') { throw $summary }
}

Test 'a run that stops early says it does not know where the mount was left when it cannot read it' {
    $s = New-StandIn
    $s.State.DiesAfter = 30
    $folder = Join-Path $out 'lost'
    Assert-Throws { Invoke-Run $s 'lost' @{ Groups = 'control' } 3> $null } 'no reply'
    if ((Get-Content (Join-Path $folder 'summary.md') -Raw) -notmatch 'Left at: unknown') { throw 'not said' }
}

# ---- what the second review found

Test 'a stop the mount only says it took is followed by a stop at once' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.NeverStops = $true
    Assert-Equal (Stop-All $mount -Timeout 30 -Grace 0.3 3> $null) $true
    Assert-Equal $s.State.Axes['1'].Running $false
}

Test 'an axis that will not stop at all is warned of' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.NeverStops = $true
    $s.State.IgnoresL = $true
    $said = @(Stop-All $mount -Timeout 1 -Grace 0.2 3>&1)
    Assert-Equal $said[-1] $false
    if (($said -join ' ') -notmatch 'AXIS 1 MAY STILL BE MOVING') { throw "said $said" }
    if (($said -join ' ') -match 'AXIS 2 MAY') { throw 'axis 2 is still' }
}

Test 'stopping is kept up until a quiet line comes back' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.SilentUntil = $s.State.Received.Count + 12
    Assert-Equal (Stop-All $mount -Timeout 30 -Grace 0.2 3> $null) $true
    Assert-Equal $s.State.Axes['1'].Running $false
}

Test 'a reply cut short or out of turn is not taken' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.Clip = '^:X10001'
    Assert-Throws { Get-Running $mount 1 } 'whole'
    $late = New-Mount { param($c) "=00000041`r" }
    Assert-Throws { Send-Mount $late 'K1' } 'whole'
}

Test 'counts a revolution that do not read the same twice are refused' {
    $s, $mount = New-Pair
    $script:asked = 0
    $glitch = New-Mount {
        param($c)
        if ($c -eq ':X10002' -and ($script:asked++) -eq 0) { return "=0226C900`r" }
        & $s.Transceive $c
    }.GetNewClosure()
    Assert-Throws { Initialize-Mount $glitch } 'revolution'
    Assert-Equal (Get-Motion $s).Count 0
}

Test 'a run shows where it starts and moves nothing unless the answer is yes' {
    $s = New-StandIn
    $heard = @{}
    # Made here: a closure takes only the variables of the scope it is made in.
    $no = { param($q) $heard.Question = $q; 'no' }.GetNewClosure()
    Assert-Throws { Invoke-Run $s 'declined' @{ Groups = 'control'; Ask = $no } } 'Not confirmed'
    if ("$($heard.Question)" -notmatch 'axis 1 \+90\.00 degrees, axis 2 \+90\.00 degrees') { throw "asked: $($heard.Question)" }
    Assert-Equal (Get-Motion $s).Count 0
}

Test 'an axis that does not come back is given up on' {
    $s, $mount = New-Ready
    $s.State.Frozen = $true
    $s.State.Axes['1'].Position += 16 * $degree
    Assert-Throws { Reset-Travel $mount -StallSeconds 1 } 'not coming back'
}

Test 'a long measurement brings an axis back sooner' {
    Assert-Equal (Get-ReturnBeyond 10) 15
    $beyond = Get-ReturnBeyond 100
    # Two windows of 100 s at eight times sidereal are 6.7 degrees.
    if ($beyond -gt 20 - 6.9) { throw "returns only beyond $beyond" }
}

Test 'a speed before the action that was never judged is not shown as none wrong' {
    $folder = Invoke-Run (New-StandIn) 'unjudged' @{ Groups = 'same' }
    $summary = Get-Content (Join-Path $folder 'summary.md') -Raw
    if ($summary -notmatch '\| resend-1 \| 1 \| 0 \| not measured \|') { throw "summary: $summary" }
    if ($summary -notmatch '\| resend-3\.5 \| 1 \| 0 \| 0 of 1 \|') { throw "summary: $summary" }
}

Test 'half sidereal is watched long enough before the action to be judged' {
    foreach ($condition in Get-Conditions | Where-Object Name -Like '*-0.5x') { if ($condition.At -lt 10) { throw "$($condition.Name) $($condition.At)" } }
}

Test 'one bad clock reading makes a speed unmeasured, not wrong' {
    foreach ($bad in -1000000, 100000000) {
        $state = @{ n = 0 }
        $mount = New-Mount {
            param($c)
            $state.n++
            $micros = 5000000 + $state.n * 100000 + ($state.n -eq 5 ? $bad : 0)
            "={0:X8}{1:X8}{2:X16}`r" -f (1000 + $state.n * 40), 0, [uint64] $micros
        }.GetNewClosure()
        Assert-Equal (Measure-Speed $mount 1 1).Speed $null
    }
}

Test 'a low supply voltage is reported' {
    $s = New-StandIn
    $s.State.LowVoltage = $true
    $summary = Get-Content (Join-Path (Invoke-Run $s 'volts' @{ Groups = 'control' }) 'summary.md') -Raw
    if ($summary -notmatch 'low voltage during the run: yes') { throw "summary: $summary" }
    $summary = Get-Content (Join-Path (Invoke-Run (New-StandIn) 'volts-ok' @{ Groups = 'control' }) 'summary.md') -Raw
    if ($summary -notmatch 'low voltage during the run: no') { throw "summary: $summary" }
}

Test 'pPEC that cannot be read stops the run, unless the mount has no such question' {
    $s = New-StandIn
    $s.State.Silent = '^:q'
    Assert-Throws { Invoke-Run $s 'noq' @{ Groups = 'control' } } 'no reply'
    Assert-Equal (Get-Motion $s).Count 0
    $s = New-StandIn
    $s.State.RefuseQ = '0'
    $summary = Get-Content (Join-Path (Invoke-Run $s 'refq' @{ Groups = 'control' }) 'summary.md') -Raw
    if ($summary -notmatch 'capabilities not given by this mount') { throw "summary: $summary" }
}

Test 'trials are marked in the trace and a folder with results is not written over' {
    $folder = Invoke-Run (New-StandIn) 'marked' @{ Groups = 'control'; Repeats = 2 }
    if (-not (Select-String -Path (Join-Path $folder 'trace.log') -Pattern '^# \d{4}-\d\d-\d\d .* trial 2 of 2: control' -Quiet)) { throw 'no marker' }
    Assert-Equal ((Get-Trials $folder | ForEach-Object Trial) -join ',') '1,2'
    $s = New-StandIn
    Assert-Throws { Invoke-Run $s 'marked' @{ Groups = 'control' } } 'already'
    Assert-Equal $s.State.Received.Count 0
}

Test 'what else the port sent is handed on to be traced' {
    $port = [pscustomobject]@{ Lines = [Collections.Generic.Queue[string]]::new() }
    $port.Lines.Enqueue(':e1'); $port.Lines.Enqueue('=032F24')
    $port | Add-Member ScriptMethod ReadExisting { "=00`r" }
    $port | Add-Member ScriptMethod Write { param($text) }
    $port | Add-Member ScriptMethod ReadLine { $this.Lines.Dequeue() }
    $mount = New-Mount (Get-SerialTransceive $port)
    $written = [IO.StringWriter]::new()
    $mount.Trace = $written
    Assert-Equal (Send-Mount $mount 'e1') '032F24'
    if ("$written" -notmatch '=032F24.*left over.*=00') { throw "traced: $written" }
}

Test 'a GoTo is not taken as finished before the mount gets there' {
    $s, $mount = New-Ready
    $s.State.GoToLag = 0.6
    Invoke-GoTo $mount 2
    Assert-Near (($s.State.Axes['1'].Position - $mount.Origin.Axis1) / $degree) 2 0.1
}

Test 'an axis a hair behind its start is not shown with two signs' {
    $s, $mount = New-Ready
    $s.State.Axes['1'].Position -= 1
    Assert-Equal (Get-Whereabouts $mount) 'axis 1 +0.00 degrees, axis 2 +0.00 degrees from where the run started'
}

Test 'the short look before the action allows a good axis its scatter' {
    $s = New-StandIn
    # 0.075 % slow: more than the long measurement allows, less than the short look can tell apart from scatter.
    $s.State.StartFactor = 0.99925
    $folder = Invoke-Run $s 'scatter' @{ Groups = 'control' }
    $trial = Get-Trials $folder
    Assert-Equal $trial.BeforeResult 'ok'
    Assert-Equal $trial.Result 'WRONG'
    if ((Get-Content (Join-Path $folder 'summary.md') -Raw) -notmatch 'before the action is judged against 0\.1 %') { throw 'not said' }
}

# ---- what the review of the fixes found

Test 'one reading that says stopped is not taken for a stop' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.NeverStops = $true
    $asked = @{ Count = 0 }
    # The first status reply for axis 1 arrives with its last digit damaged: 41, running, reads as 40, stopped.
    $damaged = New-Mount {
        param($c)
        $reply = & $s.Transceive $c
        if ($c -eq ':X10001' -and ++$asked.Count -eq 1) { return "=00000040`r" }
        $reply
    }.GetNewClosure()
    Assert-Equal (Stop-All $damaged -Timeout 30 -Grace 0.3 3> $null) $true
    Assert-Equal $s.State.Axes['1'].Running $false
}

Test 'an axis that says it stopped and is still turning is not taken as stopped' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.TimeScale = 20
    $s.State.NeverStops = $true
    $s.State.IgnoresL = $true
    $lying = New-Mount { param($c) $reply = & $s.Transceive $c; $c -eq ':X10001' ? "=00000040`r" : $reply }.GetNewClosure()
    $said = @(Stop-All $lying -Timeout 1 -Grace 0.2 3>&1)
    Assert-Equal $said[-1] $false
    if (($said -join ' ') -notmatch 'AXIS 1 MAY STILL BE MOVING') { throw "said $said" }
    if (($said -join ' ') -match 'AXIS 2 MAY') { throw 'axis 2 is still' }
}

Test 'an axis far out of its bound can still be seen to stop' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.Axes['1'].Position += 25 * $degree
    Assert-Equal (Stop-All $mount -Timeout 30 -Grace 0.3 3> $null) $true
}

Test 'warnings made into errors do not end the stopping' {
    $s, $mount = New-Ready
    Start-Axis $mount 1 $sidereal
    $s.State.NeverStops = $true
    $WarningPreference = 'Stop'
    Assert-Equal (Stop-All $mount -Timeout 30 -Grace 0.3 3> $null) $true
    Assert-Equal $s.State.Axes['1'].Running $false
    # And in a whole run: the error that ended it is the one reported, and the stop at once is still sent.
    $s = New-StandIn
    $s.State.DiesAfter = 150
    Assert-Throws { Invoke-Run $s 'warnstop' @{ Groups = 'control', 'same'; Repeats = 5 } 3> $null } 'no reply'
    foreach ($want in ':K1', ':L1', ':K2', ':L2') { if ($s.State.Received -cnotcontains $want) { throw "never sent $want" } }
}

Test 'warnings made into errors do not keep the stop from a run that has lost its trace' {
    $s = New-StandIn
    $inner = $s.Transceive
    $lost = @{ At = 0 }
    # The run's own trace is closed under it with axis 1 turning: at the first reading of the turning axis from the
    # fortieth command on. The run then warns that the trace is lost before it stops the mount, and that warning must
    # not be the error that ends it.
    $s.Transceive = {
        param([string] $command)
        $count = $s.State.Received.Count + 1
        if (-not $lost.At -and $count -ge 40 -and $command -eq ':X10F00000000' -and $s.State.Axes['1'].Running) {
            $lost.At = $count
            $trace.Dispose()
        }
        & $inner $command
    }
    $WarningPreference = 'Stop'
    Assert-Throws { Invoke-Run $s 'notrace-warnstop' @{ Groups = 'control'; Repeats = 5 } 3> $null } 'closed'
    if (-not $lost.At) { throw 'the trace was never closed' }
    # Only what was sent after the trace was lost counts: every trial sends a stop of its own.
    $after = @($s.State.Received | Select-Object -Skip $lost.At)
    foreach ($want in ':K1', ':K2') { if ($after -cnotcontains $want) { throw "never sent $want; sent $after" } }
    Assert-Equal $s.State.Axes['1'].Running $false
    Assert-Equal $s.State.Axes['2'].Running $false
}

Test 'a summary that cannot be written does not keep the trace open or the outcome unsaid' {
    $s = New-StandIn
    $s.State.TimeScale = 20
    $folder = Join-Path $out 'nosummary'
    # A folder is put where the summary goes, once the run has started.
    $ask = { param($q) [void](New-Item -ItemType Directory -Path (Join-Path $folder 'summary.md')); 'yes' }.GetNewClosure()
    $said = @(& $script -MountIsClear -Transceive $s.Transceive -OutDir $folder -Pace 0.2 -MeasureSeconds 1 -Repeats 1 -Seed 7 -Groups control -Ask $ask 3>&1 6>&1) -join "`n"
    if ($said -notmatch 'Outcome: completed') { throw "said: $said" }
    if ($said -notmatch 'summary could not be written') { throw "said: $said" }
    # The trace is closed: nothing else can open a file that is still being written.
    [IO.File]::Open((Join-Path $folder 'trace.log'), 'Open', 'ReadWrite', 'None').Dispose()
}

Test 'a refusal to say whether pPEC is on, other than not knowing the question, stops the run' {
    foreach ($code in '2', '4', '5') {
        $s = New-StandIn
        $s.State.RefuseQ = $code
        Assert-Throws { Invoke-Run $s "refq$code" @{ Groups = 'control' } } "pPEC.*!$code"
        Assert-Equal (Get-Motion $s).Count 0
    }
}

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

# ---- results

foreach ($f in $failures) { Write-Host "FAIL $f" }
Write-Host "$passes passed, $($failures.Count) failed"
exit ($failures.Count ? 1 : 0)
