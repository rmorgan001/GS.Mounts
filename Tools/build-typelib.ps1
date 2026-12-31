#Requires -Version 7
# Compiles the mount API's type library, GS.Mounts.Api.tlb, from GS.Mounts.Api.idl. Run it after any change to the
# IDL and commit both files. It needs the Windows SDK and Visual Studio's C++ tools, for midl.exe and cl.exe.
$ErrorActionPreference = 'Stop'

$folder = Join-Path $PSScriptRoot '..\src\GS.Mounts.Api.Contracts\TypeLibrary' | Resolve-Path
$kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10'
$version = Get-ChildItem (Join-Path $kits 'Include') -Directory |
    Where-Object { Test-Path (Join-Path $_.FullName 'um\oaidl.idl') } |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
if (-not $version) { throw 'No Windows SDK was found.' }

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$compiler = & $vswhere -latest -products * -find 'VC\Tools\MSVC\*\bin\Hostx64\x64\cl.exe' | Select-Object -Last 1
if (-not $compiler) { throw "Visual Studio's C++ tools were not found." }

# midl runs the C preprocessor by name, and writes C sources beside the library: those go to a scratch folder.
$env:PATH = "$(Split-Path $compiler);$env:PATH"
$scratch = Join-Path ([IO.Path]::GetTempPath()) "gsm-typelib-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $scratch | Out-Null
try {
    $midl = Join-Path $kits "bin\$($version.Name)\x86\midl.exe"
    & $midl /nologo /x64 /I (Join-Path $version.FullName 'um') /I (Join-Path $version.FullName 'shared') `
        /tlb (Join-Path $folder 'GS.Mounts.Api.tlb') /out $scratch (Join-Path $folder 'GS.Mounts.Api.idl')
    if ($LASTEXITCODE -ne 0) { throw "midl failed with $LASTEXITCODE" }
}
finally {
    Remove-Item -Recurse -Force $scratch -Confirm:$false
}
