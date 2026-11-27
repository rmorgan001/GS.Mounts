# Runs every client against one ProgID. The server must already be registered.
param([string]$ProgId = 'ASCOM.GS.Mounts.Telescope1')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$fx = "$root\out\clients\netfx"
New-Item -ItemType Directory $fx -Force | Out-Null
$ascom = 'C:\Program Files (x86)\ASCOM\Developer\Components\Platform'
Copy-Item "$ascom\*.dll" $fx -Force
$refs = 'ASCOM.DeviceInterfaces','ASCOM.DriverAccess' | ForEach-Object { "/r:$fx\$_.dll" }
foreach ($bits in 'x64','x86') {
    & C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /platform:$bits /out:"$fx\client-$bits.exe" $refs "$PSScriptRoot\clients\netfx\Client.cs"
    if ($LASTEXITCODE) { throw 'netfx client build failed' }
}
dotnet build "$PSScriptRoot\clients\net10" -c Release -o "$root\out\clients\net10" --nologo -v q | Out-Null
if ($LASTEXITCODE) { throw 'net10 client build failed' }
$bad = 0
function Invoke-Client($title, [scriptblock]$run) {
    "== $title"
    & $run 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE) { $script:bad++; "   -> FAILED" } else { "   -> passed" }
}
Invoke-Client 'VBScript late-bound 64-bit' { & "$env:windir\System32\cscript.exe" //nologo "$PSScriptRoot\latebound.vbs" }
Invoke-Client 'VBScript late-bound 32-bit' { & "$env:windir\SysWOW64\cscript.exe" //nologo "$PSScriptRoot\latebound.vbs" }
Invoke-Client '.NET Framework early-bound x64' { & "$fx\client-x64.exe" $ProgId early }
Invoke-Client '.NET Framework early-bound x86' { & "$fx\client-x86.exe" $ProgId early }
Invoke-Client '.NET Framework DriverAccess x64' { & "$fx\client-x64.exe" $ProgId access }
Invoke-Client '.NET Framework DriverAccess x86' { & "$fx\client-x86.exe" $ProgId access }
Invoke-Client '.NET 10 ASCOM.Com 3.1.0 (NINA)' { & "$root\out\clients\net10\Net10Client.exe" $ProgId }
Invoke-Client 'PowerShell 7' { pwsh -NoProfile -File "$PSScriptRoot\powershell-client.ps1" -ProgId $ProgId }
"failed clients: $bad"
exit $bad
