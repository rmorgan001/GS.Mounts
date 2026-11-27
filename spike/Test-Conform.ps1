# Conform Universal against slot 1. The direct "conformance <ProgID>" command rejects ProgIDs that end
# in a number, so the ProgID comes from a settings file. The exit code counts issues as well as errors,
# so pass/fail is read from the results file. The server must already be registered.
$root = Split-Path $PSScriptRoot -Parent
$out = "$root\out\conform"
New-Item -ItemType Directory $out -Force | Out-Null
Copy-Item "$PSScriptRoot\conform.settings.json" "$out\conform.settings" -Force
Remove-Item "$out\results.json" -ErrorAction SilentlyContinue
& 'C:\Program Files\ASCOM\ConformU\conformu.exe' conformance-settings -s "$out\conform.settings" -n "$out\conform.log" -r "$out\results.json" *> "$out\console.txt"
if (-not (Test-Path "$out\results.json")) { Get-Content "$out\console.txt" -Tail 10; "Conform did not run"; exit 1 }
$result = Get-Content "$out\results.json" -Raw | ConvertFrom-Json
"errors=$($result.ErrorCount) issues=$($result.IssueCount) $($result.Issues.Key -join ', ')"
Select-String -Path "$out\conform.log" -Pattern 'Creating .* COM device' | Select-Object -First 1 | ForEach-Object Line
exit $result.ErrorCount
