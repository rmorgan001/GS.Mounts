#Requires -Version 7
<#
.SYNOPSIS
    Runs the steps of .github/workflows/build.yml on this PC.

.DESCRIPTION
    Builds, tests, publishes and (optionally) packages, installs and checks GS Mounts, the same way the GitHub
    workflow does. Stops at the first failed step, prints a summary table, and exits non-zero on failure.
    Output goes to out\ in the same layout as the CI artifact (test results in out\test-results).

    WHAT EACH SWITCH DOES
      (none)      Build, unit and integration tests, publish.
      -Conform    Conform Universal against the BUILT server, registered for the current user only (no admin).
      -ConformSides
                  Conform Universal against the BUILT server, once for each "GoTo side near the meridian" option
                  at latitude 44 and at -44: eight runs, over three hours. Not part of -Conform or -Full.
      -Soak       Ten-minute fault-injection test.
      -Installer  Build the Inno Setup installer.
      -Install    Install silently, run Conform against the INSTALLED server, uninstall, check the registry.
                  Needs an elevated shell. Replaces, then uninstalls, any installed GS Mounts.
      -Full       All of the above but -ConformSides.

    ONE-TIME SETUP
      1. Save this file as  <repo>\tools\verify.ps1
      2. Unblock it once (files downloaded from the internet are blocked):
             Unblock-File tools\verify.ps1
      3. Install the prerequisites (CI installs these itself; locally they must already be there):
             - .NET SDK 10 (matching global.json)
             - PowerShell 7                      winget install Microsoft.PowerShell
             - ASCOM Platform 7                  https://ascom-standards.org
             - Conform Universal (-Conform)      https://github.com/ASCOMInitiative/ConformU/releases
               (also needed for -ConformSides)
             - Inno Setup 6 (-Installer, -Full)  winget install JRSoftware.InnoSetup

    BEFORE EVERY RUN
      - Exit GS Mounts from the tray icon. The script stops if the server is running.
      - Stop debugging GS.Mounts.LocalServer in Visual Studio (its files are locked). Visual Studio may stay open.
      - Never run during an observing session: the server must be closed, and -Install / -Full uninstall it.
      - For -Conform and -ConformSides: GS Mounts must not be installed and %ProgramData%\GreenSwampMounts must
        not exist (tests\Test-Conform.ps1 refuses rather than touch your data).
        For -Install / -Full: no settings.json there.
      - Real-timing tests can fail on a busy PC. If one fails, rerun when the PC is quiet before investigating.
      - out\ is overwritten on every run. Copy anything you want to keep first.

    RUNNING FROM A TERMINAL (PowerShell 7)
      cd C:\src\GS.Mounts
      pwsh tools\verify.ps1                         # quick: before each commit
      pwsh tools\verify.ps1 -Conform                # before pushing
      pwsh tools\verify.ps1 -Conform -MountTypes GermanPolar,Polar,AltAz
      pwsh tools\verify.ps1 -ConformSides           # every GoTo side option; over three hours
      pwsh tools\verify.ps1 -Soak
      pwsh tools\verify.ps1 -Full                   # before a release; ELEVATED PowerShell 7

    RUNNING FROM VISUAL STUDIO
      Terminal: View > Terminal, then type the commands above (prefix with pwsh; VS defaults to PowerShell 5).
      Tools menu: Tools > External Tools > Add
          Title:              Verify (quick)
          Command:            C:\Program Files\PowerShell\7\pwsh.exe
          Arguments:          -NoProfile -ExecutionPolicy Bypass -File "$(SolutionDir)tools\verify.ps1"
          Initial directory:  $(SolutionDir)
          [x] Use Output window
        Add a second entry "Verify + Conform" with  -Conform  at the end of Arguments.
        Optional shortcut: Tools > Options > Environment > Keyboard, Tools.ExternalCommand1.
      -Full needs admin: run it from a separate elevated PowerShell 7 window rather than an elevated Visual Studio.

    RECOMMENDED ROUTINE
      During development (many times a day)   verify.ps1
      Before pushing                          verify.ps1 -Conform
      Before a release                        verify.ps1 -Full   (not on an observing day, or in Windows Sandbox)

.PARAMETER MountTypes
    Simulator mount types to run Conform against: GermanPolar (default), Polar, AltAz.
.PARAMETER ConformSides
    Run Conform against the built server with the simulated German mount once for each GoTo side option, at
    latitude 44 (N) and -44 (S). The eight runs take over three hours. Each report is in
    out\conform\GermanPolar-<option>-<N or S>. A run fails on a Conform error, or if an issue or error names
    SideOfPier or DestinationSideOfPier; the other runs are still made, and the script then ends with exit code 1.
    -MountTypes does not apply to these runs.
    The build and the whole test suite run first, as always, and a failed test stops the script before any Conform
    run. The eight runs use Conform's default set of tests, without the extended side-of-pier read and write tests.
.PARAMETER ConformPath
    Path to conformu.exe. Default: %ProgramFiles%\ASCOM\ConformU\conformu.exe
.PARAMETER IsccPath
    Path to Inno Setup's ISCC.exe. Default: %ProgramFiles(x86)%\Inno Setup 6\ISCC.exe

.EXAMPLE
    pwsh tools\verify.ps1
    Build, test and publish.
.EXAMPLE
    pwsh tools\verify.ps1 -Conform -MountTypes GermanPolar,Polar,AltAz
    Also run Conform against all three simulated mount types, without installing.
.EXAMPLE
    pwsh tools\verify.ps1 -Full
    Everything CI does, including install and uninstall. Elevated PowerShell 7 required.

.NOTES
    Read these directions any time with:   Get-Help tools\verify.ps1 -Full
#>
[CmdletBinding()]
param(
    [switch]$Conform,
    [switch]$ConformSides,
    [switch]$Soak,
    [switch]$Installer,
    [switch]$Install,
    [switch]$Full,
    [ValidateSet('GermanPolar', 'Polar', 'AltAz')]
    [string[]]$MountTypes = @('GermanPolar'),
    [string]$ConformPath = "$env:ProgramFiles\ASCOM\ConformU\conformu.exe",
    [string]$IsccPath = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)
$ErrorActionPreference = 'Stop'
if ($Full) { $Conform = $Soak = $Installer = $Install = $true }
if ($Install) { $Installer = $true }

$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$out = Join-Path $root 'out'
New-Item -ItemType Directory $out -Force | Out-Null
$results = [System.Collections.Generic.List[object]]::new()
$started = Get-Date

function Step([string]$name, [scriptblock]$action) {
    Write-Host "`n=== $name ===" -ForegroundColor Cyan
    $t = [Diagnostics.Stopwatch]::StartNew()
    try {
        & $action
        $results.Add([pscustomobject]@{ Step = $name; Result = 'OK'; Seconds = [int]$t.Elapsed.TotalSeconds })
    }
    catch {
        $results.Add([pscustomobject]@{ Step = $name; Result = 'FAILED'; Seconds = [int]$t.Elapsed.TotalSeconds })
        Summary
        Write-Host "`n$name failed: $($_.Exception.Message)" -ForegroundColor Red
        exit 1
    }
}
function Run([string]$exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe exited with $LASTEXITCODE" }
}
function Summary {
    Write-Host "`n=== Summary ($([int]((Get-Date) - $started).TotalMinutes) min) ===" -ForegroundColor Cyan
    $results | Format-Table -AutoSize | Out-String | Write-Host
}
function Test-Admin {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).
        IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# ---- Prerequisites (CI installs these; locally they must already be there) ----
Step 'Check prerequisites' {
    Run dotnet @('--version')
    $key = 'HKLM:\SOFTWARE\WOW6432Node\ASCOM\Platform'
    $platform = (Get-ItemProperty $key -ErrorAction SilentlyContinue).'Platform Version'
    if (-not $platform) { throw 'ASCOM Platform is not installed' }
    Write-Host "ASCOM Platform $platform"
    if (($Conform -or $ConformSides) -and -not (Test-Path $ConformPath)) {
        throw "Conform Universal not found at $ConformPath"
    }
    if ($Installer -and -not (Test-Path $IsccPath)) { throw "Inno Setup not found at $IsccPath (winget install JRSoftware.InnoSetup)" }
    if ($Install -and -not (Test-Admin)) { throw '-Install needs an elevated PowerShell' }
    if (Get-Process 'GS.Mounts.LocalServer' -ErrorAction SilentlyContinue) { throw 'GS Mounts is running; exit it from the tray first' }
}

# ---- Same as CI ----
Step 'Build' { Run dotnet @('build', 'GS.Mounts.sln', '-c', 'Release') }

Step 'Test' {
    # One project at a time, as in CI: together they load the PC so that the real-timing tests fail.
    Run dotnet @('test', 'GS.Mounts.sln', '-c', 'Release', '--no-build', '--blame-hang-timeout', '5m', '-m:1',
                 '--logger', 'trx', '--results-directory', "$out\test-results")
}

if ($Soak) {
    Step 'Fault injection for ten minutes' {
        $env:GSM_FAULT_SECONDS = '600'
        try {
            Run dotnet @('test', 'tests/GS.Mounts.Drivers.Tests', '-c', 'Release', '--no-build',
                         '--filter', 'FullyQualifiedName~FaultSoakTests', '--blame-hang-timeout', '15m')
        }
        finally { Remove-Item Env:GSM_FAULT_SECONDS -ErrorAction SilentlyContinue }
    }
}

if ($Conform -and -not $Install) {
    # Built server, registered for this user only; Test-Conform refuses if it would touch existing data.
    foreach ($type in $MountTypes) {
        Step "Conform ($type, built server)" {
            Run pwsh @('-NoProfile', '-File', 'tests/Test-Conform.ps1', '-MountType', $type, '-Conform', $ConformPath)
        }
    }
}

if ($ConformSides) {
    # The built server, as above. Every run is made before the script says which of them failed.
    $sides = 'KeepCurrent', 'Normal', 'NormalKeepSmall', 'Shortest'
    $failed = @()
    foreach ($side in $sides) {
        foreach ($latitude in 44, -44) {
            $hemisphere = if ($latitude -gt 0) { 'N' } else { 'S' }
            $name = "GermanPolar-$side-$hemisphere"
            Write-Host "`n=== Conform ($name, built server) ===" -ForegroundColor Cyan
            $t = [Diagnostics.Stopwatch]::StartNew()
            $outcome = 'OK'
            try {
                # A run that never starts must not leave the last one's report to be read as its own.
                Remove-Item "$out\conform\$name" -Recurse -Force -ErrorAction SilentlyContinue
                Run pwsh @('-NoProfile', '-File', 'tests/Test-Conform.ps1', '-Conform', $ConformPath,
                           '-GotoSide', $side, '-Latitude', "$latitude", '-Out', $name)
                $report = Get-Content "$out\conform\$name\results.json" -Raw | ConvertFrom-Json
                $named = @(@($report.Errors) + @($report.Issues) |
                    Where-Object { (ConvertTo-Json $_ -Compress) -match 'SideOfPier' })
                if ($named) { throw "$($named.Count) issues or errors name the side of the pier" }
            }
            catch {
                $outcome = 'FAILED'
                $failed += $name
                Write-Host "$name failed: $($_.Exception.Message)" -ForegroundColor Red
            }
            $results.Add([pscustomobject]@{
                Step = "Conform ($name)"; Result = $outcome; Seconds = [int]$t.Elapsed.TotalSeconds })
        }
    }
    if ($failed) {
        Summary
        Write-Host "`nConform failed for $($failed -join ', '). Reports are in $out\conform" -ForegroundColor Red
        exit 1
    }
}

Step 'Publish' {
    Run dotnet @('publish', 'src/GS.Mounts.LocalServer', '-c', 'Release', '-o', "$out\server")
    # The window program goes in the installer too, as build.yml publishes it.
    Run dotnet @('publish', 'src/GS.Mounts.Desktop', '-c', 'Release', '-o', "$out\server")
}

if ($Installer) {
    Step 'Build the installer' { Run $IsccPath @('installer\GreenSwampMountsSetup.iss') }
}

if ($Install) {
    Step 'Install silently' {
        $setup = (Get-Item "$out\installer\GSMounts-*Setup.exe" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName
        $run = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', "/LOG=$out\install.log" -Wait -PassThru
        if ($run.ExitCode -ne 0) { throw "Setup ended with $($run.ExitCode)" }
    }
    try {
        if ($Conform) {
            foreach ($type in $MountTypes) {
                Step "Conform ($type, installed server)" {
                    Run pwsh @('-NoProfile', '-File', 'tests/Test-Conform.ps1', '-Installed', '-MountType', $type, '-Conform', $ConformPath)
                }
            }
        }
    }
    finally {
        Step 'Uninstall silently and check the registration is gone' {
            $app = "$env:CommonProgramFiles\ASCOM\Uninstall\Telescope\GreenSwampMounts"
            $run = Start-Process (Get-Item "$app\unins000.exe").FullName '/VERYSILENT /SUPPRESSMSGBOXES' -Wait -PassThru
            if ($run.ExitCode -ne 0) { throw "Uninstall ended with $($run.ExitCode)" }
            Start-Sleep 5
            foreach ($n in 1..6) {
                foreach ($key in "HKLM:\SOFTWARE\Classes\ASCOM.GS.Mount$n.Telescope",
                                 "HKLM:\SOFTWARE\Classes\WOW6432Node\ASCOM.GS.Mount$n.Telescope") {
                    if (Test-Path $key) { throw "$key is still there" }
                }
            }
        }
    }
}

Summary
Write-Host "All steps passed. Output in $out" -ForegroundColor Green
exit 0
