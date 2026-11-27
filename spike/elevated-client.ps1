# Elevated half of Test-Elevated.ps1. Talks to it through files in -Dir.
param([string]$Dir, [string]$ProgId)
$ErrorActionPreference = 'Stop'

function Wait-Until([scriptblock]$condition, $what) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (-not (& $condition)) {
        if ($sw.Elapsed.TotalSeconds -gt 90) { throw "timed out waiting for $what" }
        Start-Sleep -Milliseconds 200
    }
}
function Save-Result($name, $object) {
    $elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    @{ elevated = $elevated; info = $object.Action('ServerInfo', '') } | ConvertTo-Json | Set-Content "$Dir\$name.tmp"
    Rename-Item "$Dir\$name.tmp" "$name.json"
}

try {
    $first = New-Object -ComObject $ProgId
    Save-Result 'first' $first
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($first)

    Wait-Until { Test-Path "$Dir\normal-released" } 'the normal client to release'
    Wait-Until { -not (Get-Process GS.Mounts.LocalServer -ErrorAction SilentlyContinue) } 'the server to exit'

    $second = New-Object -ComObject $ProgId
    Save-Result 'second' $second
    Wait-Until { Test-Path "$Dir\done" } 'the normal client to finish'
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($second)
}
catch {
    "$($_.Exception.Message)" | Set-Content "$Dir\error.txt"
    exit 1
}
