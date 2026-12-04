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

# ---- results

foreach ($f in $failures) { Write-Host "FAIL $f" }
Write-Host "$passes passed, $($failures.Count) failed"
exit ($failures.Count ? 1 : 0)
