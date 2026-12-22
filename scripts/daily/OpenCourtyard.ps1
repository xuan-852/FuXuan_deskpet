#requires -Version 5.1
<#
.SYNOPSIS
打开独立洞天预览。右键画面收回到桌面，F8 切换视角，F9 显隐角色。
.PARAMETER EmptyRoom
只看环境。想用 F9 对照角色时，请使用普通模式。
.PARAMETER Study
在手绘书阁中启用独立的无声互动。点击人物、案卷、灯或信匣。
.PARAMETER Layout
仅改变书阁初始摆放。exchange 交换两件物品，open 打开远处的匣盖。
.PARAMETER Balance
在单幅书阁中只让身体需要、环境和观察结果发起日常。
.PARAMETER Threshold
在书阁中央透出下方的真实桌面，不读取屏幕像素。
.PARAMETER Wings
将书阁分置于桌面两侧。
.PARAMETER Plain
隐藏回想光迹，保留相同的行为机制。
.PARAMETER Reverie
允许在两翼试用版的闲暇中回想刚看到的图形。
.PARAMETER East
从右侧书阁开始。只改变出生位置，不改变活动选择。
.PARAMETER Observe
仅搭配 Threshold。授权这个隔离实例根据本机窗口的粗略位置变化产生兴趣。
.PARAMETER Compare
在同一窗口实时显示原版与三种美术方案。下排两格共用实体家具。
#>
[CmdletBinding()]
param([switch]$Balance, [switch]$EmptyRoom, [switch]$Compare, [switch]$Study, [switch]$Threshold, [switch]$Observe, [switch]$Wings, [switch]$East, [switch]$Reverie, [switch]$Plain,
    [ValidateSet('closed','open','exchange','exchange-open')][string]$Layout = 'open')

$ErrorActionPreference = 'Stop'
if ($Balance -and (!$Study -or $Threshold -or $Compare -or $EmptyRoom)) { throw '自主日常需要单幅书阁 -Study。' }
if ($Threshold -and (!$Study -or $Compare -or $EmptyRoom)) { throw '观景窗需要单幅书阁 -Study。' }
if ($Reverie -and !$Wings) { throw '回想需要 -Wings。' }
if ($East -and !$Wings) { throw '右侧起步需要 -Wings。' }
if ($Wings -and !$Threshold) { throw '两侧书阁需要 -Threshold。' }
if ($Observe -and !$Threshold) { throw '窗口位置权限仅适用于 -Threshold。' }
$entry = Join-Path $PSScriptRoot 'FuXuan.exe'
$scratch = 'E:\FuXuanLab\scratch'
foreach ($file in @($entry, (Join-Path $PSScriptRoot 'DesktopPet.exe'))) {
    if (-not [IO.File]::Exists($file) -or
        ([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint)) {
        throw '请从完整解压的洞天预览目录启动。'
    }
}
if (-not [IO.Directory]::Exists((Join-Path $PSScriptRoot 'Motion'))) {
    throw '预览包缺少 Motion 目录。'
}
for ($dir = [IO.DirectoryInfo]::new($scratch); $null -ne $dir; $dir = $dir.Parent) {
    if (-not $dir.Exists -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw '找不到未重定向的本机隔离目录 E:\FuXuanLab\scratch。'
    }
}

$now = Get-Date
$day = $now.ToString('yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture)
$id = [guid]::NewGuid().ToString('N').Substring(0, 12)
$profilePath = Join-Path $scratch "$day-courtyard-view-$id"
$null = New-Item -ItemType Directory -Path $profilePath
$utf8 = [Text.UTF8Encoding]::new($false)
$manifest = [ordered]@{
    owner = 'BlueLake'
    task = 'Isolated courtyard preview'
    created = $now.ToString('s')
    expires = $now.AddDays(7).ToString('s')
}
[IO.File]::WriteAllText((Join-Path $profilePath 'MANIFEST.json'), ($manifest | ConvertTo-Json), $utf8)
$null = New-Item -ItemType File -Path (Join-Path $profilePath '.test_mode')
[IO.File]::WriteAllText((Join-Path $profilePath 'life-focus.json'),
    (@{ muteWindows = !$Observe.IsPresent; hideLight = $true; stayNearby = $false } | ConvertTo-Json -Compress), $utf8)

$settings = @{
    FU_XUAN_DATA = $profilePath
    FU_XUAN_NO_CLOUD = '1'
    TEMP = $profilePath
    TMP = $profilePath
    FX_COURTYARD = '1'
    FX_COURTYARD_STUDY = [string][int]($Study.IsPresent -and !$Compare.IsPresent)
    FX_STUDY_LAYOUT = if ($Study) { $Layout } else { [NullString]::Value }
    FX_COURTYARD_QUAD = [string][int]$Compare.IsPresent
    FX_COURTYARD_VACANT = [string][int]$EmptyRoom.IsPresent
    FX_R38_MODE = if ($Balance) { 'balance' } else { [NullString]::Value }
    FX_R26_REVIEW = '1'
    FX_R26_EMPTY = '1'
    FX_R26_SEED = [string](Get-Random -Minimum 1 -Maximum 2147483646)
    FX_R26_SECONDS = [NullString]::Value
    FX_R26_BASELINE = '0'
    FX_COURTYARD_THRESHOLD = [string][int]$Threshold.IsPresent
    FX_R37_PLAIN = [string][int]$Plain.IsPresent
    FX_R37_REVERIE = [string][int]$Reverie.IsPresent
    FX_R36_EAST = [string][int]$East.IsPresent
    FX_R36_WINGS = [string][int]$Wings.IsPresent
    FX_R35_PRIVATE_DESKTOP = [NullString]::Value
    FX_R27_GEOMETRY = [string][int]$Observe.IsPresent
    FX_R27_CONTROL = '0'
}
$original = @{}
try {
    foreach ($key in $settings.Keys) {
        $previous = [Environment]::GetEnvironmentVariable($key, 'Process')
        # Preserve absence even on PowerShell versions that distinguish it from "".
        if ($null -eq $previous) { $previous = [NullString]::Value }
        $original[$key] = $previous
        [Environment]::SetEnvironmentVariable($key, $settings[$key], 'Process')
    }
    $log = Join-Path $profilePath 'player.log'
    Start-Process -FilePath $entry -WorkingDirectory $PSScriptRoot -WindowStyle Hidden `
        -ArgumentList ('--no-cloud --ollama -logFile "' + $log + '"')
}
finally {
    foreach ($key in $original.Keys) {
        [Environment]::SetEnvironmentVariable($key, $original[$key], 'Process')
    }
}
Write-Host "独立预览账户 $profilePath"
if ($Threshold) {
    Write-Host '中间留空处直接使用下方桌面。右键点两翼收阁，按 F8 展开，Shift + 右键点两翼退出。'
    if ($Observe) { Write-Host '窗口几何观察已开启。收阁或隐身即暂停。' }
    else { Write-Host '仅展示。没有开启窗口观察。' }
}
if ($Study -and !$Compare) { Write-Host '等角色动作就绪后，点击头部或胸前轻唤。点案面、灯或信匣改变物件。' }
if ($Compare) { Write-Host '上排为原版与 A，下排为 B 和 C。点下排的灯、书案或信匣观察变化。' }
Write-Host '左键试投光点。右键收回到桌面，F8 切换视角，F9 显隐角色，Shift + 右键退出预览。'
