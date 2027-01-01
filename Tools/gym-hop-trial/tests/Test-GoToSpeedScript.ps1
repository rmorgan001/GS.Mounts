#Requires -Version 7
# Tries Test-GoToSpeed.ps1 against a stand-in for the mount's controller. Nothing is connected and nothing moves.
# Run: pwsh -NoProfile -File Test-GoToSpeedScript.ps1
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..\Test-GoToSpeed.ps1'
$outDir = Join-Path ([IO.Path]::GetTempPath()) "goto-speed-$([guid]::NewGuid())"
$failures = [Collections.Generic.List[string]]::new()
$passes = 0
function Test([string] $name, [scriptblock] $body) {
    try { & $body; $script:passes++ }
    catch { $script:failures.Add("$name : $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))") }
}
function Assert-True($value, [string] $what) { if (-not $value) { throw $what } }
function Assert-Equal($actual, $expected) { if ($actual -ne $expected) { throw "expected '$expected', got '$actual'" } }

# The controller's own clock goes on 0.05 s at every reading, so nothing depends on the speed of the computer.
function New-StandIn([string] $manner = 'keeps') {
    $s = @{
        Manner = $manner; Micros = 1000000.0; At = @(0.0, 9024000.0, 9024000.0); Target = $null; Axis = 0; Speed = 0.0
        PerDegree = 36096000 / 360.0; Moves = [Collections.Generic.List[string]]::new()
        Stops = [Collections.Generic.List[string]]::new(); Furthest = 0.0
    }
    $transceive = {
        param([string] $command)
        $body = $command.Substring(1)
        $reply = switch -Regex -CaseSensitive ($body) {
            '^e1' { '=032F24'; break }
            '^a' { '=00B289'; break }
            '^b' { '=0024F4'; break }
            '^q' { '=007000'; break }
            '^[KL](.)' { $s.Stops.Add($body); $s.Target = $null; '='; break }
            '^X.0001' { $s.Target -ne $null -and $body[1] -eq "$($s.Axis)" ? '=00000041' : '=00000040'; break }
            '^X.0002' { '=0226C800'; break }
            '^X10F' {
                $s.Micros += 50000
                if ($null -ne $s.Target) {
                    $left = $s.Target - $s.At[$s.Axis]
                    $step = [Math]::Sign($left) * [Math]::Min([Math]::Abs($left), $s.Speed * 0.05)
                    if ($s.Manner -eq 'runs on') { $step = $s.Speed * 0.05 }
                    if ($s.Manner -eq 'wrong way') { $step = -$step }
                    $s.At[$s.Axis] += $step
                    $s.Furthest = [Math]::Max($s.Furthest, [Math]::Abs($s.At[$s.Axis] - 9024000) / $s.PerDegree)
                    if ($s.Manner -ne 'runs on' -and [Math]::Abs($s.Target - $s.At[$s.Axis]) -lt 1) { $s.Target = $null }
                }
                '={0:X8}{1:X8}{2:X16}' -f [int]$s.At[1], [int]$s.At[2], [uint64]$s.Micros; break
            }
            '^X(.)04(.{8})(.{16})' {
                $rate = [Convert]::ToInt64($Matches[3], 16) / 1024.0
                $s.Axis = [int]$Matches[1]
                $s.Target = [double][Convert]::ToInt32($Matches[2], 16)
                $asked = $rate / $s.PerDegree
                $s.Moves.Add(('{0} {1:F2} {2:F2}' -f $s.Axis, (($s.Target - 9024000) / $s.PerDegree), $asked))
                $own = 2.0
                $s.Speed = $s.PerDegree * ($rate -eq 0 -or $s.Manner -eq 'ignores' ? $own : ($s.Manner -eq 'races' ? 4.0 : $asked))
                if ($s.Manner -eq 'refuses' -and $rate -ne 0) { $s.Target = $null; '!3' } else { '=' }
                break
            }
            default { '!0' }
        }
        "$reply`r"
    }.GetNewClosure()
    [pscustomobject]@{ S = $s; Transceive = $transceive }
}
function Invoke-Trial($stand, [hashtable] $more = @{}, [string] $answer = 'BARE') {
    $arguments = @{ Transceive = $stand.Transceive; OutDir = $outDir; Ask = { $answer }.GetNewClosure() }
    foreach ($key in $more.Keys) { $arguments[$key] = $more[$key] }
    try { & $script @arguments 6>$null 3>$null | Out-Null } catch { return "$_" }
}
function Assert-Stopped($stand) {
    Assert-True (($stand.S.Stops -contains 'K1') -and ($stand.S.Stops -contains 'K2')) 'both axes are stopped'
}

Test 'a mount that keeps to the speed makes every move, and the long one' {
    $m = New-StandIn
    Assert-Equal (Invoke-Trial $m) $null
    Assert-Equal ($m.S.Moves -join ', ') ('1 2.50 0.00, 1 0.00 0.00, 1 2.50 0.25, 1 0.00 0.25, 1 2.50 0.50, 1 0.00 0.50, ' +
        '1 2.50 1.00, 1 0.00 1.00, 1 10.00 0.50, 1 0.00 0.50')
    $rows = @(Import-Csv (Get-ChildItem $outDir -Recurse -Filter moves.csv | Sort-Object FullName | Select-Object -Last 1))
    Assert-Equal @($rows | Where-Object Kept -EQ 'yes').Count 8
    Assert-Stopped $m
}
Test 'a mount that ignores the speed is not sent on the long move' {
    $m = New-StandIn 'ignores'
    Assert-Equal (Invoke-Trial $m) $null
    Assert-Equal $m.S.Moves.Count 8
    Assert-Stopped $m
}
Test 'both axes, one after the other' {
    $m = New-StandIn
    Assert-Equal (Invoke-Trial $m @{ Axis = 'Both' }) $null
    Assert-Equal $m.S.Moves.Count 20
    Assert-Equal $m.S.Moves[18] '2 10.00 0.50'
}
foreach ($case in @(@{ M = 'races'; Like = 'too fast' }, @{ M = 'runs on'; Like = 'beyond' },
        @{ M = 'wrong way'; Like = 'wrong way' }, @{ M = 'refuses'; Like = 'refused' })) {
    Test "stops everything: $($case.M)" {
        $m = New-StandIn $case.M
        $threw = Invoke-Trial $m
        Assert-True ($threw -match $case.Like) "threw '$threw'"
        Assert-True ($m.S.Furthest -lt 4) "it got $($m.S.Furthest) degrees out"
        Assert-Stopped $m
    }
}
Test 'nothing moves without the typed word' {
    $m = New-StandIn
    $null = Invoke-Trial $m @{} 'yes'
    Assert-Equal $m.S.Moves.Count 0
}
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
"$passes passed, $($failures.Count) failed"
$failures
if ($failures.Count) { exit 1 }
