# PowerShell 7 COM client. PowerShell asks for type information, which scripts without it do not.
param([string]$ProgId)
$failed = 0
function Check($name, [scriptblock]$body) {
    try { "  ok   ${name}: $(& $body)" } catch { $script:failed++; "  FAIL ${name}: $($_.Exception.Message)" }
}
$ErrorActionPreference = 'Stop'
$t = $null
Check 'create' { $script:t = New-Object -ComObject $ProgId; 'created' }
Check 'Name' { if (-not $t.Name) { throw 'empty' }; $t.Name }
Check 'Action' { $t.Action('ServerInfo', '') }
Check 'SupportedActions' {
    $list = @($t.SupportedActions) -join ';'
    if ($list -notmatch 'ServerInfo') { throw "got '$list'" }
    $list
}
Check 'DeviceState' { @($t.DeviceState).Count }
exit $failed
