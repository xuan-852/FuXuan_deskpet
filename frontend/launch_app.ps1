<#
.SYNOPSIS
    Launch the Windows WebView2 window for Fu Xuan's authenticated local Bridge.
#>
param(
    [string]$Theme = "auto",
    [string]$View = "chat",
    [ValidateRange(420,2200)][int]$Width = 940,
    [ValidateRange(350,1700)][int]$Height = 660,
    [ValidateRange(1,65535)][int]$Port = 19876
)

$ErrorActionPreference = "Stop"
if ($Theme -notmatch '^[a-z_]+$' -or $View -notmatch '^[a-z_]+$') {
    throw "Theme and view must be application identifiers."
}

$hostRoot = Join-Path $PSScriptRoot 'host'
$exe = Join-Path $hostRoot 'bin\Release\FuXuan.WebView.exe'
$project = Join-Path $hostRoot 'FuXuan.WebView.csproj'
$source = Join-Path $hostRoot 'Program.cs'
$buildNeeded = !(Test-Path -LiteralPath $exe)
if (!$buildNeeded -and (Test-Path -LiteralPath $source)) {
    $buildNeeded = (Get-Item -LiteralPath $source).LastWriteTimeUtc -gt (Get-Item -LiteralPath $exe).LastWriteTimeUtc
}

if ($buildNeeded) {
    $vswhere = Join-Path "${env:ProgramFiles(x86)}" 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = Get-Command msbuild.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1
    if (!$msbuild -and (Test-Path -LiteralPath $vswhere)) {
        $msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\MSBuild.exe' |
            Select-Object -First 1
    }
    if (!$msbuild -or !(Test-Path -LiteralPath $project)) {
        throw "WebView2 host is missing. Build frontend/host/FuXuan.WebView.csproj with Visual Studio MSBuild and .NET Framework 4.8 targeting pack."
    }
    & $msbuild $project -restore '-p:Configuration=Release' -nologo -verbosity:minimal
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $exe)) { throw "WebView2 host build failed." }
}

Start-Process -FilePath $exe -ArgumentList @($Port, $Width, $Height, $Theme, $View)
Write-Host "[OK] WebView2 started ($View, loopback port $Port)"
