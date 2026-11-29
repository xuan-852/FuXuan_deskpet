[CmdletBinding()]
param(
    [string]$UnityExe = $env:TUANJIE_EXE,
    [string]$Python = 'python',
    [string]$DatasetRoot,
    [switch]$UseStagedOnly
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($UnityExe)) {
    $editor = Get-Command Tuanjie.exe -ErrorAction SilentlyContinue
    if ($editor) { $UnityExe = $editor.Source }
}
if ([string]::IsNullOrWhiteSpace($UnityExe) -or !(Test-Path -LiteralPath $UnityExe -PathType Leaf)) {
    throw 'Supply -UnityExe with the path to Tuanjie.exe, or set TUANJIE_EXE.'
}
$UnityExe = (Resolve-Path -LiteralPath $UnityExe).Path
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $repo 'code/desktop_unity'
$logs = Join-Path $repo 'logs/build/goal_audit'
$pipeline = Join-Path $PSScriptRoot 'scripts/pipeline.py'
$validator = Join-Path $PSScriptRoot 'scripts/validate.py'
New-Item -ItemType Directory -Force -Path $logs | Out-Null

function Invoke-MotionEditor([string]$method, [string]$logName) {
    $log = Join-Path $logs $logName
    $arguments = '-batchmode -nographics -quit -projectPath "{0}" -executeMethod {1} -logFile "{2}"' -f $project,$method,$log
    $process = Start-Process -FilePath $UnityExe -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "$method failed. See $log" }
    Select-String -LiteralPath $log -SimpleMatch '[M4.1]' | ForEach-Object Line
}

$source = @()
if ($DatasetRoot) { $source += @('--dataset-root', $DatasetRoot) }
elseif (!$UseStagedOnly) { $source += '--download' }

Invoke-MotionEditor 'M41RigExporter.Export' 'm41-rig-build.log'
& $Python $pipeline @source
if ($LASTEXITCODE -ne 0) { throw 'BVH normalization failed.' }
& $Python $validator
if ($LASTEXITCODE -ne 0) { throw 'Feature validation failed.' }
Invoke-MotionEditor 'M41RetargetVerifyBuilder.BuildPlayer' 'm41-verify-build.log'
