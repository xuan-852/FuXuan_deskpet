param([string]$VcVars = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'logs/build/goal_audit/n3-dependencies'
$runtime = Join-Path $work 'microsoft.ml.onnxruntime'
$version = '1.22.1'
$plugins = Join-Path $root 'code/desktop_unity/Assets/Plugins/FuXuanMotion'
if (-not (Test-Path (Join-Path $runtime 'build/native/include/onnxruntime_cxx_api.h'))) {
    New-Item -ItemType Directory -Path $work -Force | Out-Null
    $zip = Join-Path $work 'microsoft.ml.onnxruntime.zip'
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime/$version/microsoft.ml.onnxruntime.$version.nupkg" -OutFile $zip
    $expectedHash = '7B091E012DCFEF2F9CC965F2252041101B1840C748FFBC1C18BA047BD6508B1C'
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $expectedHash) {
        throw 'ONNX Runtime package SHA-256 mismatch.'
    }
    Expand-Archive $zip $runtime -Force
}
if (-not $VcVars) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $vs) { throw 'Visual Studio C++ x86/x64 build tools are required.' }
    $VcVars = Join-Path $vs 'VC/Auxiliary/Build/vcvarsall.bat'
}
$include = Join-Path $runtime 'build/native/include'
$source = Join-Path $PSScriptRoot 'native/fuxuan_ort.cpp'
$native = Join-Path $runtime 'runtimes/win-x86/native'
$binary = Join-Path $work 'FuXuanMotionOrt.dll'
$command = 'call "{0}" x64_x86 && cd /d "{1}" && cl /nologo /std:c++17 /EHsc /MT /O2 /LD /I"{2}" "{3}" "{4}" /link /OUT:"{5}"' -f $VcVars,$work,$include,$source,(Join-Path $native 'onnxruntime.lib'),$binary
cmd.exe /d /c $command
if ($LASTEXITCODE -ne 0) { throw 'FuXuanMotionOrt x86 build failed.' }
$destination = Join-Path $plugins 'x86'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
Copy-Item $binary,(Join-Path $native 'onnxruntime.dll') -Destination $destination -Force
Copy-Item (Join-Path $runtime 'LICENSE') -Destination (Join-Path $plugins 'ONNX-Runtime-LICENSE.txt') -Force
Copy-Item (Join-Path $runtime 'ThirdPartyNotices.txt') -Destination (Join-Path $plugins 'ONNX-Runtime-ThirdPartyNotices.txt') -Force
