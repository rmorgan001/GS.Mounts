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

# ---- results

foreach ($f in $failures) { Write-Host "FAIL $f" }
Write-Host "$passes passed, $($failures.Count) failed"
exit ($failures.Count ? 1 : 0)
