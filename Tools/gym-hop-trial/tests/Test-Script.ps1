#Requires -Version 7
# Tries Test-GymHops.ps1 against a stand-in for the mount API. Nothing is connected and nothing moves.
# Run: pwsh -NoProfile -File Test-Script.ps1
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..\Test-GymHops.ps1'
$outDir = Join-Path ([IO.Path]::GetTempPath()) "gym-hops-$([guid]::NewGuid())"

$failures = [Collections.Generic.List[string]]::new()
$passes = 0
function Test([string] $name, [scriptblock] $body) {
    try { & $body; $script:passes++ }
    catch { $script:failures.Add("$name : $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))") }
}
function Assert-True($value, [string] $what) { if (-not $value) { throw $what } }
function Assert-Equal($actual, $expected) { if ($actual -ne $expected) { throw "expected '$expected', got '$actual'" } }

# A mount whose own clock goes on by 0.1 s at every reading, so nothing here depends on the speed of the computer.
function New-StandIn([hashtable] $with = @{}) {
    $s = @{
        Time = [datetime]::new(2027, 1, 1, 12, 0, 0); At = @(0.0, 90.0, 90.0); Target = $null; Axis = 0
        Speed = 0.8; Control = 'Shared'; AtPark = $false; Tracking = $false; AtHome = $true; Slewing = $false
        Fault = ''; GoTos = [Collections.Generic.List[string]]::new(); Stops = [Collections.Generic.List[int]]::new()
        # After this many GoTos: what goes wrong.
        WrongFrom = 5; Wrong = ''; Connected = $false; IgnoresStop = $false
    }
    foreach ($key in $with.Keys) { $s[$key] = $with[$key] }
    $api = [pscustomobject]@{ S = $s; DriverId = 'Simulator'; DisplayName = 'Stand-in'; Extension = $null }
    $api | Add-Member ScriptProperty ControlMode { $this.S.Control }
    $api | Add-Member ScriptProperty IsConnected { $this.S.Connected }
    $api | Add-Member ScriptMethod Connect { $this.S.Connected = $true }
    $api | Add-Member ScriptMethod Disconnect { $this.S.Connected = $false }
    $api | Add-Member ScriptMethod GetLastFault { $this.S.Fault }
    $api | Add-Member ScriptMethod AxisGoTo {
        param($axis, $degrees)
        $s = $this.S
        if ($s.Slewing) { throw 'A move was sent during a move' }
        $s.GoTos.Add("$axis $degrees"); $s.Axis = $axis; $s.Target = [double]$degrees; $s.Slewing = $true
    }
    $api | Add-Member ScriptMethod AxisStop {
        param($axis)
        $this.S.Stops.Add($axis)
        if (-not $this.S.IgnoresStop) { $this.S.Slewing = $false }
    }
    $api | Add-Member ScriptMethod GetPositionsAndTime {
        $s = $this.S
        $s.Time = $s.Time.AddSeconds(0.1)
        if ($s.Slewing) {
            $wrong = if ($s.GoTos.Count -ge $s.WrongFrom) { $s.Wrong } else { '' }
            $left = $s.Target - $s.At[$s.Axis]
            $step = [Math]::Sign($left) * [Math]::Min([Math]::Abs($left), $s.Speed * 0.1)
            switch ($wrong) {
                'overshoot' { $s.At[$s.Axis] += 0.3 }
                'backwards' { $s.At[$s.Axis] -= 0.3 }
                'stuck' { }
                'short' { $s.Slewing = $false }
                'fault' { $s.Fault = 'The motor stalled' }
                'other' { $s.At[3 - $s.Axis] += 0.3 }
                default {
                    $s.At[$s.Axis] += $step
                    if ([Math]::Abs($s.Target - $s.At[$s.Axis]) -lt 1e-9) { $s.Slewing = $false }
                }
            }
        }
        [pscustomobject]@{ SampleUtc = $s.Time; SampleUncertaintyMs = 1.0; Axis1Degrees = $s.At[1]; Axis2Degrees = $s.At[2] }
    }
    $api | Add-Member ScriptMethod GetSnapshot {
        $s = $this.S
        [pscustomobject]@{
            Slewing = $s.Slewing; AtPark = $s.AtPark; AtHome = $s.AtHome; Tracking = $s.Tracking
            IsPulseGuiding = $false; FaultMessage = ''; Axis1Degrees = $s.At[1]; Axis2Degrees = $s.At[2]
        }
    }
    $api
}

# Runs the script; gives what was thrown, or nothing.
function Invoke-Trial($api, [hashtable] $more = @{}, [string] $answer = 'BARE') {
    $arguments = @{ Mount = 1; Api = $api; OutDir = $outDir; Ask = { $answer }.GetNewClosure() }
    foreach ($key in $more.Keys) { $arguments[$key] = $more[$key] }
    try { & $script @arguments 6>$null | Out-Null } catch { return "$_" }
}
function Get-Latest([string] $like) { Get-ChildItem $outDir -Recurse -Filter $like | Sort-Object FullName | Select-Object -Last 1 }

Test 'a whole run is 32 hops, each axis out 20 degrees and home' {
    $api = New-StandIn
    Assert-Equal (Invoke-Trial $api) $null
    Assert-Equal $api.S.GoTos.Count 32
    Assert-Equal $api.S.GoTos[0] '1 92.5'
    Assert-Equal $api.S.GoTos[7] '1 110'
    Assert-Equal $api.S.GoTos[15] '1 90'
    Assert-Equal $api.S.GoTos[23] '2 110'
    Assert-Equal $api.S.GoTos[31] '2 90'
    $rows = @(Import-Csv (Get-Latest 'hops.csv'))
    Assert-Equal $rows.Count 32
    foreach ($row in $rows) {
        $speed = [double]::Parse($row.HighestDegreesPerSecond, [cultureinfo]::InvariantCulture)
        Assert-True ([Math]::Abs($speed - 0.8) -lt 0.01) "highest speed $speed, not 0.8"
    }
    Assert-True (($api.S.Stops -contains 1) -and ($api.S.Stops -contains 2)) 'both axes are stopped at the end'
    Assert-Equal $api.S.Connected $false
}

Test 'one axis can be run alone' {
    $api = New-StandIn
    Assert-Equal (Invoke-Trial $api @{ Axis = '2'; Hops = 2 }) $null
    Assert-Equal ($api.S.GoTos -join ',') '2 92.5,2 95,2 92.5,2 90'
}

Test 'numbers are written with a point whatever the language of the computer' {
    $before = [cultureinfo]::CurrentCulture
    try {
        [cultureinfo]::CurrentCulture = 'de-DE'
        Assert-Equal (Invoke-Trial (New-StandIn) @{ Axis = '1'; Hops = 1 }) $null
        Assert-Equal @(Import-Csv (Get-Latest 'hops.csv'))[0].Degrees '2.500'
    }
    finally { [cultureinfo]::CurrentCulture = $before }
}

foreach ($case in @(
        @{ Wrong = 'overshoot'; Like = 'beyond' }, @{ Wrong = 'backwards'; Like = 'wrong way' },
        @{ Wrong = 'fault'; Like = 'The motor stalled' }, @{ Wrong = 'short'; Like = 'short of' },
        @{ Wrong = 'other'; Like = 'other axis' })) {
    Test "stops everything: $($case.Wrong)" {
        $api = New-StandIn @{ Wrong = $case.Wrong }
        $threw = Invoke-Trial $api
        Assert-True ($threw -match $case.Like) "threw '$threw'"
        Assert-Equal $api.S.GoTos.Count 5
        Assert-True (($api.S.Stops -contains 1) -and ($api.S.Stops -contains 2)) 'both axes are stopped'
        Assert-Equal @(Import-Csv (Get-Latest 'hops.csv')).Count 4
        # The fifth hop is from 100 to 102.5. An axis that strays is stopped within a reading or two of one degree.
        Assert-True ($api.S.At[1] -gt 98 -and $api.S.At[1] -lt 104.5) "axis 1 got to $($api.S.At[1])"
        Assert-True ($api.S.At[2] -lt 92) "axis 2 got to $($api.S.At[2])"
    }
}

Test 'stops everything when a hop takes too long' {
    $api = New-StandIn @{ Wrong = 'stuck' }
    $threw = Invoke-Trial $api @{ HopTimeoutSeconds = 1 }
    Assert-True ($threw -match 'took over') "threw '$threw'"
    Assert-Equal $api.S.GoTos.Count 5
    Assert-True (($api.S.Stops -contains 1) -and ($api.S.Stops -contains 2)) 'both axes are stopped'
}

foreach ($case in @(
        @{ Set = @{ Control = 'AscomOnly' }; Like = 'ASCOM' }, @{ Set = @{ AtPark = $true }; Like = 'parked' },
        @{ Set = @{ Tracking = $true }; Like = 'tracking' }, @{ Set = @{ AtHome = $false }; Like = 'home' },
        @{ Set = @{ Slewing = $true; Target = 91.0; Axis = 1 }; Like = 'moving' })) {
    Test "refuses to start: $($case.Like)" {
        $api = New-StandIn $case.Set
        $threw = Invoke-Trial $api
        Assert-True ($threw -match $case.Like) "threw '$threw'"
        Assert-Equal $api.S.GoTos.Count 0
        # What was there before the trial began is not the trial's to stop.
        Assert-Equal $api.S.Stops.Count 0
    }
}

Test 'nothing moves without the typed word' {
    foreach ($answer in '', 'yes', 'bar') {
        $api = New-StandIn
        $null = Invoke-Trial $api @{} $answer
        Assert-Equal $api.S.GoTos.Count 0
    }
}

Test 'many short hops go no further than 20 degrees' {
    $api = New-StandIn
    Assert-Equal (Invoke-Trial $api @{ Axis = '1'; HopDegrees = 0.5; Hops = 40 }) $null
    Assert-Equal $api.S.GoTos.Count 80
    Assert-Equal $api.S.GoTos[39] '1 110'
    Assert-Equal $api.S.GoTos[79] '1 90'
}

Test 'longer hops, and hops beyond 20 degrees, are refused' {
    foreach ($more in @{ HopDegrees = 2.6 }, @{ Hops = 9 }, @{ HopDegrees = 0 }, @{ HopDegrees = 0.5; Hops = 41 }) {
        $api = New-StandIn
        Assert-True (Invoke-Trial $api $more) 'nothing was thrown'
        Assert-Equal $api.S.GoTos.Count 0
    }
}

if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
"$passes passed, $($failures.Count) failed"
$failures
if ($failures.Count) { exit 1 }
