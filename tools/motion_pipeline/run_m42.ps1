[CmdletBinding()]
param(
    [string]$UnityExe = $env:TUANJIE_EXE,
    [string]$Python = 'python',
    [string]$DatasetRoot,
    [switch]$UseStagedOnly
)

$ErrorActionPreference = 'Stop'
if (!$UnityExe) {
    $editor = Get-Command Tuanjie.exe -ErrorAction SilentlyContinue
    if ($editor) { $UnityExe = $editor.Source }
}
if (!$UnityExe -or !(Test-Path -LiteralPath $UnityExe -PathType Leaf)) {
    throw 'Supply -UnityExe with the path to Tuanjie.exe, or set TUANJIE_EXE.'
}
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $repository 'code/desktop_unity'
$logs = Join-Path $repository 'logs/build/goal_audit'
New-Item -ItemType Directory -Force -Path $logs | Out-Null

function Invoke-M42Editor([string]$method, [string]$logName) {
    $log = Join-Path $logs $logName
    $arguments = '-batchmode -nographics -quit -projectPath "{0}" -executeMethod {1} -logFile "{2}"' -f $project,$method,$log
    $process = Start-Process -FilePath $UnityExe -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "$method failed. See $log" }
}

Invoke-M42Editor 'M41RigExporter.Export' 'm42-rig.log'
$sources = @()
if ($DatasetRoot) { $sources = @('--dataset-root', $DatasetRoot) }
elseif (!$UseStagedOnly) { $sources = @('--download') }
& $Python (Join-Path $PSScriptRoot 'scripts/build_motion_database.py') @sources
if ($LASTEXITCODE -ne 0) { throw 'M4.2 database build failed.' }
Invoke-M42Editor 'M42MotionReviewBuilder.Build' 'm42-build.log'
Write-Host (Join-Path $repository 'Build/M42MotionReview/M42MotionReview.exe')
