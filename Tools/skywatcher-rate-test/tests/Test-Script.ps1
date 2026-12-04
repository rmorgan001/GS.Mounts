#Requires -Version 7
# Tries Test-RateFault.ps1 against a stand-in mount. Run: pwsh -NoProfile -File Test-Script.ps1
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..\Test-RateFault.ps1'
. $script -LoadOnly
. (Join-Path $PSScriptRoot 'StandIn.ps1')

$failures = [Collections.Generic.List[string]]::new()
$passes = 0
function Test([string] $name, [scriptblock] $body) {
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
    $s.State.RefuseK = $true
    Stop-All $mount
    Assert-Equal ((Get-Motion $s) -join ' ') ':K1 :L1 :K2 :L2'
    $s.State.Silent = '.'
    Stop-All $mount
}

# ---- Task 3: conditions, trials and what is written

$out = Join-Path ([IO.Path]::GetTempPath()) "rate-test-$([guid]::NewGuid().ToString('N'))"
function Invoke-Run($s, [string] $name, [hashtable] $with = @{}) {
    $s.State.TimeScale = 20
    $folder = Join-Path $out $name
    $arguments = @{ MountIsClear = $true; Transceive = $s.Transceive; OutDir = $folder; Pace = 0.2; MeasureSeconds = 1; Repeats = 1; Seed = 7 }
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
    foreach ($want in '3\.47', 'completed', '\| resend-3\.5 \| 2 \| 2 \| 0 \| 2 \(\+0\.1[67]\d* to \+0\.1[67]\d*\) \| 0 \| 0 \| 2 \|', '\| control \| 2 \| 0 \|') {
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
    Assert-Near ([double]$t.BeforeErrorPercent) -0.29 0.01
    $s = New-StandIn
    $s.State.StartFactor = 0.99710
    $folder = Invoke-Run $s 'startslow2' @{ Groups = 'control'; Repeats = 2 }
    $summary = Get-Content (Join-Path $folder 'summary.md') -Raw
    $want = '\| control \| 2 \| 2 \| 2 \| 0 \| 2 \(-0\.(28|29)\d* to -0\.(28|29)\d*\) \| 0 \|'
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

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

# ---- results

foreach ($f in $failures) { Write-Host "FAIL $f" }
Write-Host "$passes passed, $($failures.Count) failed"
exit ($failures.Count ? 1 : 0)
