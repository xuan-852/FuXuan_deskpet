<#
.SYNOPSIS
    Launch the Windows WebView2 window for Fu Xuan's authenticated local Bridge.
#>
param(
    [string]$Theme = "auto",
    [string]$View = "chat",
    [ValidateRange(420,2200)][int]$Width = 940,
    [ValidateRange(350,1700)][int]$Height = 660,
    [ValidateRange(1,65535)][int]$Port = 19876,
    # Optional clean local release layout. The destination must not already exist.
    [string]$StageDirectory,
    [switch]$StageOnly
)

$ErrorActionPreference = "Stop"
if ($Theme -notmatch '^[a-z_]+$' -or $View -notmatch '^[a-z_]+$') {
    throw "Theme and view must be application identifiers."
}

$hostRoot = Join-Path $PSScriptRoot 'host'
$exe = Join-Path $hostRoot 'bin\Release\FuXuan.WebView.exe'
$project = Join-Path $hostRoot 'FuXuan.WebView.csproj'
$buildNeeded = !(Test-Path -LiteralPath $exe)
if (!$buildNeeded -and (Test-Path -LiteralPath $project)) {
    # A partial class can change the wire protocol independently of Program.cs.
    $builtAt = (Get-Item -LiteralPath $exe).LastWriteTimeUtc
    $inputs = @(Get-Item -LiteralPath $project) + @(Get-ChildItem -LiteralPath $hostRoot -File -Filter '*.cs')
    $buildNeeded = @($inputs | Where-Object { $_.LastWriteTimeUtc -gt $builtAt }).Count -gt 0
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

if ($StageOnly -and !$StageDirectory) { throw "StageOnly requires StageDirectory." }
if ($StageDirectory) {
    $sourceBin = Split-Path -Parent $exe
    $destination = [IO.Path]::GetFullPath($StageDirectory)
    if ($destination.StartsWith('\\') -or !(Test-Path -LiteralPath (Split-Path -Parent $destination) -PathType Container)) {
        throw "Choose a new directory under an existing local output folder."
    }
    $files = @('FuXuan.WebView.exe', 'Microsoft.Web.WebView2.Core.dll',
               'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')
    foreach ($file in $files) {
        if (!(Test-Path -LiteralPath (Join-Path $sourceBin $file) -PathType Leaf)) {
            throw "Incomplete WebView2 build: $file"
        }
    }
    New-Item -ItemType Directory -Path $destination -ErrorAction Stop | Out-Null
    foreach ($file in $files) {
        $from = Join-Path $sourceBin $file
        $to = Join-Path $destination $file
        [IO.File]::Copy($from, $to, $false)
        if ((Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) {
            throw "WebView2 package verification failed: $file"
        }
    }
    $exe = Join-Path $destination 'FuXuan.WebView.exe'
    if ($StageOnly) { Write-Output $exe; return }
}
$window = Start-Process -FilePath $exe -ArgumentList @($Port, $Width, $Height, $Theme, $View) -PassThru
Write-Host "[Launch] WebView2 process $($window.Id) ($View, loopback port $Port); connection pending."
