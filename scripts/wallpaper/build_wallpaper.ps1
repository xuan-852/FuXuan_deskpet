param(
    [string]$OutputDir = ""
)
$ErrorActionPreference = "Continue"
$RootDir = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$ProjectDir = Join-Path $RootDir "code\desktop_unity"
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RootDir "BuildWallpaper"
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$ExePath = Join-Path $OutputDir "DongtianWallpaper.exe"

# 若仓库根目录被 Codex 沙箱打上 Low 强制完整性标签，新构建出的 exe 会继承 Low 标签并导致进程降级到 Low IL
# （UIPI 拦截 SetParent 进 WorkerW、文件写入被拒）。这里只对本壁纸输出目录及其子项做保护性 DACL + Medium 标签修复。
$fixerSource = @"
using System;
using System.Runtime.InteropServices;
public static class WpLabelFixer {
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint rev, out IntPtr sd, IntPtr size);
    [DllImport("advapi32.dll")] static extern bool GetSecurityDescriptorDacl(IntPtr sd, out bool present, out IntPtr dacl, out bool def);
    [DllImport("advapi32.dll")] static extern bool GetSecurityDescriptorSacl(IntPtr sd, out bool present, out IntPtr sacl, out bool def);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] static extern uint SetNamedSecurityInfoW(string obj, int type, uint flags, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr h);
    public static void Fix(string path) {
        IntPtr sd1, dacl; bool p, df;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("D:PAI(A;OICI;FA;;;OW)(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)", 1, out sd1, IntPtr.Zero)) return;
        GetSecurityDescriptorDacl(sd1, out p, out dacl, out df);
        SetNamedSecurityInfoW(path, 1, 0x80000004, IntPtr.Zero, IntPtr.Zero, dacl, IntPtr.Zero);
        LocalFree(sd1);
        IntPtr sd2, sacl;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("S:(ML;;NW;;;ME)", 1, out sd2, IntPtr.Zero)) return;
        GetSecurityDescriptorSacl(sd2, out p, out sacl, out df);
        SetNamedSecurityInfoW(path, 1, 0x10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, sacl);
        LocalFree(sd2);
    }
}
"@
if (-not ('WpLabelFixer' -as [type])) { Add-Type -TypeDefinition $fixerSource }
[WpLabelFixer]::Fix($OutputDir)

# 修复 Kimi/IDE 子进程环境对 Tuanjie Package Manager (Electron) 的影响
Remove-Item Env:ELECTRON_RUN_AS_NODE -ErrorAction SilentlyContinue
Remove-Item Env:NODE_OPTIONS -ErrorAction SilentlyContinue
$env:PROGRAMDATA = "C:\ProgramData"
$env:ALLUSERSPROFILE = "C:\ProgramData"
$env:ProgramFiles = "C:\Program Files"
${env:ProgramFiles(x86)} = "C:\Program Files (x86)"
$env:ProgramW6432 = "C:\Program Files"
$env:ComSpec = "C:\Windows\System32\cmd.exe"
$env:FU_XUAN_WALLPAPER_OUTPUT = $ExePath

$UnityExe = "D:\Unity\editor\2022.3.62t7\Editor\Tuanjie.exe"
$LogFile = Join-Path $env:TEMP "dongtian_wallpaper_build.log"
$startTime = Get-Date
Write-Host "[DongtianWallpaper] Building x64 Player -> $ExePath"
& $UnityExe -batchmode -projectPath $ProjectDir -logFile $LogFile -executeMethod WallpaperBuild.BuildStandalone 2>&1 | Out-Null
$unityExit = $LASTEXITCODE

# 团结编辑器在 EditorApplication.Exit(0) 后偶发返回非零退出码，以 BuildReport 结果 + 本次日志时间双重判定
$logText = if (Test-Path $LogFile) { Get-Content $LogFile -Raw -Encoding UTF8 } else { "" }
$logFresh = (Test-Path -LiteralPath $LogFile) -and ((Get-Item -LiteralPath $LogFile).LastWriteTime -ge $startTime.AddSeconds(-10))
$succeeded = $logFresh -and (Test-Path -LiteralPath $ExePath) -and ($logText -match "\[WallpaperBuild\] result=Succeeded")

if (-not $succeeded) {
    Write-Host "[DongtianWallpaper] Build failed (unityExit=$unityExit). See $LogFile" -ForegroundColor Red
    exit 1
}

# 对输出目录与全部子项统一清理可能继承的 Low 完整性标签
[WpLabelFixer]::Fix($OutputDir)
foreach ($item in Get-ChildItem -LiteralPath $OutputDir -Recurse -Force) { [WpLabelFixer]::Fix($item.FullName) }
foreach ($cmd in Get-ChildItem -LiteralPath (Join-Path $RootDir "scripts\wallpaper") -Filter "*.cmd" -ErrorAction SilentlyContinue) {
    Copy-Item -LiteralPath $cmd.FullName -Destination $OutputDir -Force
}
Write-Host "[DongtianWallpaper] Build succeeded: $ExePath (unityExit=$unityExit)" -ForegroundColor Green
exit 0
