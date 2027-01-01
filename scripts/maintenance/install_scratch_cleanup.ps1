[CmdletBinding()]
param([switch]$Install, [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$ExpectedSha256,
      [string]$PythonExe = "$HOME\scoop\apps\python313\3.13.14\python.exe")
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
function Assert-PlainPath([string]$Path, [switch]$AllowMissing) {
    if ($Path -notmatch '^[a-zA-Z]:\\[^:"%]+$' -or [IO.Path]::GetFullPath($Path) -ne $Path) { throw "需要本地绝对路径 $Path" }
    $node = [IO.Path]::GetPathRoot($Path)
    foreach ($part in $Path.Substring(3).Split('\')) {
        $node = Join-Path $node $part
        try { $item = Get-Item -LiteralPath $node -Force -ErrorAction Stop }
        catch [System.Management.Automation.ItemNotFoundException] { if ($AllowMissing) { return }; throw }
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "拒绝重解析点 $node" }
        if ($node -ne $Path -and !$item.PSIsContainer) { throw "目录冲突 $node" }
    }
}
$name = 'FuXuan-ScratchCleanup'
$task = Get-ScheduledTask -TaskName $name -TaskPath '\'
$user = $task.Principal.UserId
$sid = if ($user -match '^S-1-') { $user } else { ([Security.Principal.NTAccount]::new($user)).Translate([Security.Principal.SecurityIdentifier]).Value }
if ($sid -ne [Security.Principal.WindowsIdentity]::GetCurrent().User.Value -or $task.Principal.RunLevel -ne 'Limited') {
    throw '任务并非当前用户的普通权限任务'
}
if ($task.State -in 'Running','Queued' -or @($task.Actions).Count -ne 1) { throw '任务正在执行或有多项操作' }
$old = $task.Actions[0]
if ($old.Arguments -notmatch '\\scratch_cleanup(?:-[0-9a-f]{64})?\.py"?\s+--(?:apply|scheduled)\s*$') { throw '已有任务操作无法识别' }
$src = Join-Path $PSScriptRoot 'scratch_cleanup.py'
Assert-PlainPath $src
Assert-PlainPath $PythonExe
if ([IO.Path]::GetFileName($PythonExe) -ne 'python.exe') { throw '需要真实 python.exe' }
$hash = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
if ($ExpectedSha256 -and $hash -ne $ExpectedSha256) { throw '发布源与审核摘要不符' }
$probe = "import ast, pathlib, sys; p=pathlib.Path(sys.argv[1]); t=ast.parse(p.read_bytes()); compile(t,str(p),'exec'); sys.exit(0 if any(isinstance(n,ast.Constant) and n.value=='--scheduled' for n in ast.walk(t)) else 1)"
& $PythonExe -I -B -X utf8 -c $probe $src
if ($LASTEXITCODE -ne 0) { throw '编译检查未通过或未声明 --scheduled' }
$dir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'FuXuan\StorageMaintenance'
$dest = Join-Path $dir "scratch_cleanup-$hash.py"
Assert-PlainPath $dest -AllowMissing
if ((Test-Path -LiteralPath $dest) -and (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $hash) { throw '版本文件冲突' }
$arguments = '-I -B -X utf8 "' + $dest + '" --scheduled'
$action = New-ScheduledTaskAction -Execute $PythonExe -Argument $arguments -WorkingDirectory $dir
[pscustomobject]@{ Task=$name; InstallRequested=[bool]$Install; Execute=$PythonExe; Arguments=$arguments; WorkingDirectory=$dir; SHA256=$hash }
if (!$Install) { return }

[void][IO.Directory]::CreateDirectory($dir)
Assert-PlainPath $dir
if (!(Test-Path -LiteralPath $dest)) { [IO.File]::Copy($src,$dest,$false) }
Assert-PlainPath $dest
if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $hash) { throw '落盘摘要不符，未更改任务' }
$now = Get-ScheduledTask -TaskName $name -TaskPath '\'
if ($now.State -in 'Running','Queued' -or $now.Principal.UserId -ne $user -or $now.Principal.RunLevel -ne 'Limited' -or
    @($now.Actions).Count -ne 1 -or $now.Actions[0].Execute -ne $old.Execute -or $now.Actions[0].Arguments -ne $old.Arguments -or
    $now.Actions[0].WorkingDirectory -ne $old.WorkingDirectory) { throw '任务已变更，停止安装' }
# 沿用触发器、用户和权限。错过凌晨计划时，登录且接通电源后补跑。
$settings = $now.Settings
$settings.StartWhenAvailable = $true
Set-ScheduledTask -TaskName $name -TaskPath '\' -Action $action -Settings $settings | Out-Null
$saved = Get-ScheduledTask -TaskName $name -TaskPath '\'
if (!$saved.Settings.StartWhenAvailable -or $saved.Actions[0].Execute -ne $PythonExe -or $saved.Actions[0].Arguments -ne $arguments -or
    $saved.Actions[0].WorkingDirectory -ne $dir -or $saved.Principal.UserId -ne $user -or
    $saved.Principal.RunLevel -ne 'Limited') { throw '任务已提交，但回读校验未通过' }
'已更新操作并回读核验，未启动任务'
