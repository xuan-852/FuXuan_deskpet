<#
.SYNOPSIS
    符玄桌宠 — 标准构建脚本
.DESCRIPTION
    在本地直接调用 Tuanjie 引擎执行构建。
    不需要 subst 虚拟盘，自动处理 Tuanjie 路径拼接 Bug。

    用法:
        .\build.ps1                     # 完整构建（默认）
        .\build.ps1 -Quick              # 仅验证编译
        .\build.ps1 -RunTests           # 运行 Editor 测试套件
        .\build.ps1 -ProbeWindow -OutputDir "D:\tmp\probe" # 构建独立 Live2D 探测窗口
        .\build.ps1 -OutputDir "D:\tmp" # 指定输出目录
.EXAMPLE
    .\build.ps1
    .\build.ps1 -Quick
    .\build.ps1 -RunTests
#>

# P0 构建负载保护：CleanBeeCache（显式清 Library\Bee）、MaxCores（限制核数）、NoThrottle（关闭节流）
param(
    [string]$UnityExe = "D:\Unity\editor\2022.3.62t7\Editor\Tuanjie.exe",
    [string]$LogFile = "",
    [string]$DataRoot = "",
    [string]$OutputDir = "",
    [switch]$Quick,
    [switch]$RunTests,
    [switch]$ProbeWindow,
    [switch]$ResetLicensingClient,
    [switch]$NoKill,
    [switch]$CleanBeeCache,
    [int]$MaxCores = 0,
    [switch]$NoThrottle
)

# ── 统一编码协议：UTF-8 环境初始化（PS 5.1 防乱码）──
. "$PSScriptRoot\scripts\encoding\init-utf8.ps1"

$ErrorActionPreference = "Stop"
$Host.UI.RawUI.ForegroundColor = "Cyan"
Write-Host "============================================"
Write-Host "      Fu Xuan Desktop Pet - Build Script"
Write-Host "============================================"
Write-Host ""

# ---- Resolve paths ----
$RootDir = $PSScriptRoot
$ProjectDir = Join-Path $RootDir "code\desktop_unity"
$DefaultOutputDir = Join-Path $RootDir "Build"
if ([string]::IsNullOrWhiteSpace($LogFile)) {
    $LogFile = Join-Path $RootDir "logs\build\build_log.txt"
}

# ---- Isolate Unity build-time data ----
# Tuanjie loads runtime assemblies while opening the project.  Without an
# isolated FU_XUAN_DATA/.test_mode pair, editor/test startup can touch the
# production data directory and hang before -logFile is created.  Reuse an
# explicitly supplied isolated root; otherwise create a disposable one.
$OriginalDataRoot = [Environment]::GetEnvironmentVariable("FU_XUAN_DATA", "Process")
$BuildDataRoot = $DataRoot
if ([string]::IsNullOrWhiteSpace($BuildDataRoot)) { $BuildDataRoot = $OriginalDataRoot }
$CreatedBuildDataRoot = $false
$BuildDataRootIsTestMode = $false
if (-not [string]::IsNullOrWhiteSpace($BuildDataRoot)) {
    $BuildDataRootIsTestMode = Test-Path -LiteralPath (Join-Path $BuildDataRoot ".test_mode")
}
if ([string]::IsNullOrWhiteSpace($BuildDataRoot) -or -not $BuildDataRootIsTestMode) {
    $BuildDataRoot = Join-Path $env:TEMP ("fuxuan_build_{0}" -f ([guid]::NewGuid().ToString("N")))
    New-Item -ItemType Directory -Force -Path $BuildDataRoot | Out-Null
    New-Item -ItemType File -Force -Path (Join-Path $BuildDataRoot ".test_mode") | Out-Null
    $CreatedBuildDataRoot = $true
}
$env:FU_XUAN_DATA = $BuildDataRoot
Write-Host "[Build] Isolated data: $BuildDataRoot"

# 完整构建可写入专属临时目录，避免为替换默认 Build/DesktopPet.exe 而中断用户正在使用的实例。
$BuildOutputDir = ""
if (-not [string]::IsNullOrWhiteSpace($OutputDir)) {
    $BuildOutputDir = [System.IO.Path]::GetFullPath($OutputDir)
    if ($BuildOutputDir -eq [System.IO.Path]::GetFullPath($RootDir)) {
        throw "OutputDir 不能是仓库根目录"
    }
    New-Item -ItemType Directory -Force -Path $BuildOutputDir | Out-Null
    $env:FU_XUAN_BUILD_OUTPUT = $BuildOutputDir
    Write-Host "[Build] 自定义输出目录: $BuildOutputDir"
} else {
    Remove-Item Env:FU_XUAN_BUILD_OUTPUT -ErrorAction SilentlyContinue
}

# ---- P0 构建负载保护：Bee 缓存清理开关（BuildScript.cs 读取） ----
if ($CleanBeeCache) {
    $env:BEE_CLEAN_CACHE = "1"
    Write-Host "[Build] 显式清理 Library\Bee 缓存（强制全量重建）"
} else {
    Remove-Item Env:BEE_CLEAN_CACHE -ErrorAction SilentlyContinue
    Write-Host "[Build] 保留 Library\Bee 缓存，走增量构建（需全量请加 -CleanBeeCache）"
}

# ---- Ensure log dir exists ----
New-Item -ItemType Directory -Force -Path (Split-Path $LogFile -Parent) | Out-Null

# ---- Pre-checks ----
if (-not (Test-Path $UnityExe)) {
    $Host.UI.RawUI.ForegroundColor = "Red"
    Write-Host "[ERROR] Unity not found: $UnityExe"
    exit 1
}
Write-Host "[OK] Unity: $UnityExe"

if (-not (Test-Path (Join-Path $ProjectDir "Assets"))) {
    $Host.UI.RawUI.ForegroundColor = "Red"
    Write-Host "[ERROR] Invalid project path (no Assets): $ProjectDir"
    exit 1
}
Write-Host "[OK] Project: $ProjectDir"

# ---- Remove stale Tuanjie project locks ----
# A killed batchmode editor can leave these locks behind.  The next editor
# then waits before creating -logFile, which looks like a compiler hang.
$ActiveUnityProc = Get-Process -Name "Tuanjie" -ErrorAction SilentlyContinue
if ($ActiveUnityProc) {
    $ActivePids = ($ActiveUnityProc | ForEach-Object { $_.Id }) -join ", "
    $Host.UI.RawUI.ForegroundColor = "Red"
    Write-Host "[ERROR] Tuanjie 正在运行 (PID: $ActivePids)，请先关闭后再构建"
    exit 1
}

# Do not terminate the licensing client during an ordinary build.  It owns the
# Hub-authenticated access token; killing it immediately before launching the
# editor can make a valid GUI license look unavailable in batchmode.  Only the
# crash handler is routine stale-build cleanup.  A licensing reset remains an
# explicit recovery action for a genuinely stuck client.
# Running players ship a helper with the very same name. Only the editor's
# own helper can be stale here. Never kill (or block on) another installation.
$EditorRoot = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($UnityExe)).TrimEnd('\') + '\'
$BuildHelperProcs = @(
    (Get-Process -Name "TuanjieCrashHandler32" -ErrorAction SilentlyContinue)
) | Where-Object {
    $null -ne $_ -and $_.Path -and $_.Path.StartsWith($EditorRoot, [StringComparison]::OrdinalIgnoreCase)
}
$LicensingClients = @(Get-Process -Name "Tuanjie.Licensing.Client" -ErrorAction SilentlyContinue)
if ($ResetLicensingClient -and $LicensingClients) {
    $BuildHelperProcs += $LicensingClients
    Write-Host "[WARN] 已显式请求重置 Tuanjie Licensing Client；本次构建会重新建立授权会话"
} elseif ($LicensingClients) {
    $LicensingPids = ($LicensingClients | ForEach-Object { $_.Id }) -join ", "
    Write-Host "[INFO] 保留 Tuanjie Licensing Client (PID: $LicensingPids)，以复用 Hub 已刷新的授权令牌"
}
if ($BuildHelperProcs) {
    $BuildHelperPids = ($BuildHelperProcs | ForEach-Object { $_.Id }) -join ", "
    if ($NoKill) {
        $Host.UI.RawUI.ForegroundColor = "Red"
        Write-Host "[ERROR] 检测到 Tuanjie 构建辅助进程 (PID: $BuildHelperPids)，已加 -NoKill，请先关闭后再构建"
        exit 1
    }

    $Host.UI.RawUI.ForegroundColor = "Yellow"
    Write-Host "[WARN] 检测到上次构建遗留的 Tuanjie 辅助进程 (PID: $BuildHelperPids)"
    Write-Host "[BUILD] 终止遗留 CrashHandler/显式重置的 Licensing Client..."
    $BuildHelperProcs | Stop-Process -Force
    Write-Host "[OK] Tuanjie 构建辅助进程已清理"
}

$UnityLockPaths = @(
    (Join-Path $ProjectDir "Library\ArtifactDB-lock"),
    (Join-Path $ProjectDir "Library\SourceAssetDB-lock")
)
foreach ($lockPath in $UnityLockPaths) {
    if (Test-Path -LiteralPath $lockPath) {
        Remove-Item -LiteralPath $lockPath -Force -ErrorAction Stop
        Write-Host "[BUILD] Removed stale Unity lock: $lockPath"
    }
}

# IL post-processing also leaves a PID marker after a forcibly terminated
# editor.  A PID can be reused by an unrelated process (and on Windows the
# marker may point at a short-lived conhost wrapper), so a live PID alone is
# not enough to prove that ILPP is still running.  Keep a marker only when the
# recorded process identifies itself as an ILPP/Bee post-processor.
$IlppPidPath = Join-Path $ProjectDir "Library\ilpp.pid"
if (Test-Path -LiteralPath $IlppPidPath) {
    $IlppPidText = (Get-Content -LiteralPath $IlppPidPath -Raw -ErrorAction Stop).Trim()
    $IlppPid = 0
    if ([int]::TryParse($IlppPidText, [ref]$IlppPid)) {
        $IlppProc = Get-Process -Id $IlppPid -ErrorAction SilentlyContinue
        $IlppInfo = $null
        try {
            $IlppInfo = Get-CimInstance Win32_Process -Filter "ProcessId=$IlppPid" -ErrorAction Stop
        } catch {
            # Process metadata is best-effort; the process-name check below
            # still handles the normal case on older PowerShell installations.
        }
        $IlppIdentity = @(
            if ($IlppProc) { [string]$IlppProc.ProcessName }
            if ($IlppInfo) { [string]$IlppInfo.Name; [string]$IlppInfo.CommandLine }
        ) -join " "
        $IsKnownIlpp = $IlppIdentity -match '(?i)(ilpp|bee\.backend|unitylinker|il2cpp)'
        $IsPidReused = $false
        try {
            $MarkerTime = (Get-Item -LiteralPath $IlppPidPath -ErrorAction Stop).LastWriteTime
            $ProcessStartTime = $IlppProc.StartTime
            # A process started well after the marker cannot be the process
            # that created it.  The margin avoids clock-resolution races.
            $IsPidReused = $ProcessStartTime -gt $MarkerTime.AddSeconds(5)
        } catch {
            # If timestamps are unavailable, retain the conservative block.
        }

        if (-not $IlppProc) {
            Remove-Item -LiteralPath $IlppPidPath -Force -ErrorAction Stop
            Write-Host "[BUILD] Removed stale ILPP PID marker: $IlppPidPath (PID $IlppPid not running)"
        } elseif ($IsPidReused) {
            Remove-Item -LiteralPath $IlppPidPath -Force -ErrorAction Stop
            Write-Host "[WARN] Removed stale ILPP PID marker: PID $IlppPid was reused by '$IlppIdentity' after the marker was written" -ForegroundColor Yellow
        } elseif ($IsKnownIlpp) {
            Write-Host "[ERROR] Active ILPP process found (PID $IlppPid); refusing to remove marker" -ForegroundColor Red
            exit 1
        } else {
            Write-Host "[ERROR] Live ILPP marker points to an unidentified process (PID ${IlppPid}: '$IlppIdentity'); refusing to remove marker" -ForegroundColor Red
            exit 1
        }
    } else {
        Write-Host "[WARN] Ignoring malformed ILPP PID marker: $IlppPidPath" -ForegroundColor Yellow
    }
}

# ---- Determine build/test mode ----
$TestResultsFile = Join-Path $RootDir "logs\build\test_results.xml"
if ($RunTests -and $ProbeWindow) {
    throw "-RunTests 与 -ProbeWindow 不能同时使用"
}

if ($ProbeWindow) {
    $Label = "Live2D Probe Window build"
    $unityArgs = @(
        "-batchmode"
        "-nographics"
        "-quit"
        "-projectPath", "."
        "-logFile", $LogFile
        "-executeMethod", "BuildScript.BuildLive2DProbeWindow"
    )
} elseif ($RunTests) {
    $Label = "Run Tests (EditMode)"
    # 先删旧结果，确保能校验本次新鲜结果；去掉 -quit（否则测试运行器会提前退出不写结果）
    Remove-Item $TestResultsFile -Force -ErrorAction SilentlyContinue
    $unityArgs = @(
        "-batchmode"
        "-nographics"
        "-projectPath", "."
        "-logFile", $LogFile
        "-runTests"
        "-testPlatform", "EditMode"
        "-testResults", $TestResultsFile
    )
} elseif ($Quick) {
    $Label = "Quick (compile + EditMode harness)"
    $unityArgs = @(
        "-batchmode"
        "-nographics"
        "-quit"
        "-projectPath", "."
        "-logFile", $LogFile
        "-runTests"
        "-testPlatform", "EditMode"
        "-testResults", $TestResultsFile
    )
} else {
    $Label = "Full build"

    $unityArgs = @(
        "-batchmode"
        "-nographics"
        "-quit"
        "-projectPath", "."
        "-logFile", $LogFile
        "-executeMethod", "BuildScript.BuildDesktopPet"
    )
}

# ---- Detect running DesktopPet without disrupting a user's active session ----
# Quick/EditMode does not replace Build/DesktopPet.exe and can run alongside the
# player. A full build may be blocked by a locked output, so fail explicitly
# instead of terminating every process named DesktopPet (including production).
$PetProc = Get-Process -Name "DesktopPet" -ErrorAction SilentlyContinue
if ($PetProc) {
    $Pids = ($PetProc | ForEach-Object { $_.Id }) -join ", "
    if ($Quick -or $RunTests -or -not [string]::IsNullOrWhiteSpace($BuildOutputDir)) {
        Write-Host "[INFO] DesktopPet 正在运行 (PID: $Pids)；$Label 不会终止现有实例"
    } else {
        $Host.UI.RawUI.ForegroundColor = "Red"
        Write-Host "[ERROR] DesktopPet 正在运行 (PID: $Pids)，完整构建可能锁定输出。请自行正常退出后重试。"
        exit 1
    }
}

# ---- Save current dir and CD to project ----
$OldCwd = Get-Location

# ---- P0 构建负载保护：CPU 亲和掩码 + 降优先级 + 子进程监视 ----
# 限制构建进程及其后代（Bee.Backend/Roslyn/IL2CPP 等）可用核数并降低优先级，
# 避免 Unity 构建打满全部核、长时间触发热保护/偶发重启。
function Get-BuildThreadThrottleMask {
    param([int]$TotalCores, [int]$MaxCores)
    if ($MaxCores -le 0) { $MaxCores = [Math]::Max(2, [Math]::Ceiling($TotalCores / 2)) }
    if ($MaxCores -gt $TotalCores) { $MaxCores = $TotalCores }
    $mask = 0
    for ($i = 0; $i -lt $MaxCores; $i++) { $mask = $mask -bor (1 -shl $i) }
    return @{ Mask = $mask; Cores = $MaxCores }
}

function Set-ProcessThrottle {
    param([int]$ProcId, [int]$Mask)
    try {
        $p = Get-Process -Id $ProcId -ErrorAction Stop
        $p.ProcessorAffinity = [IntPtr]$Mask
        $p.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal
        return $true
    } catch { return $false }
}

function Get-BuildDescendantPids {
    param([int]$RootPid)
    $result = @($RootPid)
    $changed = $true
    while ($changed) {
        $changed = $false
        foreach ($pr in @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)) {
            if ($result -contains $pr.ParentProcessId -and -not ($result -contains $pr.ProcessId)) {
                $result += $pr.ProcessId; $changed = $true
            }
        }
    }
    return $result
}

function ConvertTo-WindowsProcessArgument {
    param([string]$Value)
    if ([string]::IsNullOrEmpty($Value)) { return '""' }

    $builder = New-Object System.Text.StringBuilder
    [void]$builder.Append('"')
    $slashes = 0
    foreach ($character in $Value.ToCharArray()) {
        if ($character -eq '\') {
            $slashes++
        } elseif ($character -eq '"') {
            [void]$builder.Append(('\' * ($slashes * 2 + 1)))
            [void]$builder.Append('"')
            $slashes = 0
        } else {
            if ($slashes -gt 0) { [void]$builder.Append(('\' * $slashes)) }
            [void]$builder.Append($character)
            $slashes = 0
        }
    }
    if ($slashes -gt 0) { [void]$builder.Append(('\' * ($slashes * 2))) }
    [void]$builder.Append('"')
    return $builder.ToString()
}

try {
    Set-Location $ProjectDir

    Write-Host "[Build] $Label ..."
    Write-Host "[Build] CWD: $(Get-Location)"
    Write-Host "[Build] Args: $($unityArgs -join ' ')"
    Write-Host ""

    # Full-player output must be demonstrably produced by this invocation.
    # A pre-existing Build directory can otherwise make an exit-code fallback
    # look successful while the installer still packages yesterday's player.
    $buildStartedAt = Get-Date
    $logBaselineLastWriteUtc = [DateTime]::MinValue
    if (Test-Path -LiteralPath $LogFile) {
        $logBaselineLastWriteUtc = (Get-Item -LiteralPath $LogFile).LastWriteTimeUtc
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $UnityExe
    $startInfo.Arguments = (($unityArgs | ForEach-Object { ConvertTo-WindowsProcessArgument ([string]$_) }) -join ' ')
    $startInfo.WorkingDirectory = $ProjectDir
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $false
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo
    if (-not $process.Start()) {
        throw "Unable to start Unity process: $UnityExe"
    }

    # ---- P0 构建负载保护：限制 CPU 亲和 + 降优先级 + 监视子进程 ----
    $throttle = -not $NoThrottle
    $mask = 0
    $effCores = 0
    if ($throttle) {
        $totalCores = [Environment]::ProcessorCount
        $t = Get-BuildThreadThrottleMask -TotalCores $totalCores -MaxCores $MaxCores
        $mask = $t.Mask; $effCores = $t.Cores
        $null = Set-ProcessThrottle -ProcId $process.Id -Mask $mask
        Write-Host ("[Throttle] 构建负载保护: 逻辑核={0}, 限制={1} 核, 亲和掩码=0x{2:X}, 优先级=BelowNormal" -f $totalCores, $effCores, $mask) -ForegroundColor Yellow
    }

    $cpuSamples = @()
    while (-not $process.HasExited) {
        if ($throttle) {
            foreach ($childId in (Get-BuildDescendantPids -RootPid $process.Id)) {
                if ($childId -ne $process.Id) { $null = Set-ProcessThrottle -ProcId $childId -Mask $mask }
            }
        }
        try {
            $v = (Get-Counter "\Processor(_Total)\% Processor Time" -SampleInterval 1 -MaxSamples 1).CounterSamples[0].CookedValue
            if ($null -ne $v) { $cpuSamples += $v }
        } catch { /* 计数器不可用时忽略 */ }
        Start-Sleep -Milliseconds 2000
    }
    $sw.Stop()

    $process.WaitForExit()
    $process.Refresh()
    $exitCode = $process.ExitCode
    $elapsed = $sw.Elapsed.ToString("mm\:ss")

    # A missing child exit code is ambiguous. Never infer success from an old or
    # incomplete log; callers and CI must see an explicit failure instead.
    if ($null -eq $exitCode) {
        Write-Host "[FAIL] Unity 未提供进程退出码，不能确认构建成功" -ForegroundColor Red
        exit 1
    }

    $logItem = Get-Item -LiteralPath $LogFile -ErrorAction SilentlyContinue
    $freshAfter = $buildStartedAt.ToUniversalTime().AddSeconds(-2)
    if ($null -eq $logItem -or
        $logItem.LastWriteTimeUtc -le $logBaselineLastWriteUtc -or
        $logItem.LastWriteTimeUtc -lt $freshAfter) {
        Write-Host "[FAIL] 缺少本次运行新生成的 Unity 构建日志：$LogFile" -ForegroundColor Red
        exit 1
    }

    $logText = Get-Content -LiteralPath $LogFile -Raw -ErrorAction SilentlyContinue
    if ([string]::IsNullOrWhiteSpace($logText)) {
        Write-Host "[FAIL] 本次 Unity 构建日志为空：$LogFile" -ForegroundColor Red
        exit 1
    }

    if ($logText -match '(?i)No valid Unity Editor license found|License validation failed|Failed to validate.*license|Failed to activate.*license|No valid entitlement found') {
        Write-Host "[FAIL] Unity 日志报告许可证验证失败" -ForegroundColor Red
        exit 1
    }

    # Tundra 在资产刚导入/切宏后的首轮可能拿旧文件清单报 error CS，随后自动重编成功。
    # 以最后一次编译错误之后是否存在成功恢复标记为准，避免误杀实际已成功的构建。
    $compilerErrorMatches = [regex]::Matches($logText, '(?i)\berror\s+CS\d{4}\b|Scripts have compiler errors|Compilation failed')
    $otherBuildFailure = $logText -match '(?i)\bBuild failed\b|\bBuildFailed\b'
    if ($compilerErrorMatches.Count -gt 0) {
        $lastErrorAt = $compilerErrorMatches[$compilerErrorMatches.Count - 1].Index
        $recoveryMatches = [regex]::Matches($logText, '(?i)Tundra build success|\[BuildScript\] 构建完成: Succeeded|Exiting batchmode successfully now!')
        $lastRecoveryAt = if ($recoveryMatches.Count -gt 0) { $recoveryMatches[$recoveryMatches.Count - 1].Index } else { -1 }
        if ($lastRecoveryAt -lt $lastErrorAt -or $otherBuildFailure) {
            Write-Host "[FAIL] Unity 日志报告编译失败（最后一次编译错误后无重编成功记录）" -ForegroundColor Red
            exit 1
        }
        Write-Host "[WARN] 首轮 Tundra 旧清单报错已由后续重编成功覆盖，继续校验本次构建产物" -ForegroundColor Yellow
    } elseif ($otherBuildFailure) {
        Write-Host "[FAIL] Unity 日志报告构建失败" -ForegroundColor Red
        exit 1
    }

    if ($cpuSamples.Count -gt 0) {
        $avg = [Math]::Round(($cpuSamples | Measure-Object -Average).Average, 0)
        $max = [Math]::Round(($cpuSamples | Measure-Object -Maximum).Maximum, 0)
        Write-Host ("[Throttle] 构建期 CPU 占用: 均值 {0}%, 峰值 {1}%，保护=({2} 核/{3} 逻辑核)" -f $avg, $max, $effCores, [Environment]::ProcessorCount) -ForegroundColor Yellow
    }

    # ---- RunTests 门禁：必须校验根节点的 test-run result 与 failed 计数 ----
    if ($RunTests) {
        $testRan = $false
        $testPassed = $false
        $testFailed = 0
        if (Test-Path $TestResultsFile) {
            $tr = Get-Content $TestResultsFile -Raw -ErrorAction SilentlyContinue
            # 取根 <test-run ... result="X" ... failed="N">（不是内层子套件的 result="Passed"）。
            # 只要失败数为 0 即视为通过；含 Ignore 时 NUnit 根结果可能是 "Skipped:Ignored"，不算失败。
            if ($tr -match '<test-run[^>]*\bresult="([^"]+)"[^>]*\bfailed="(\d+)"') {
                $testRan = $true
                $testFailed = [int]$Matches[2]
                $testPassed = ($testFailed -eq 0)
            }
        }
        if (-not $testRan -or -not $testPassed) {
            $Host.UI.RawUI.ForegroundColor = "Red"
            Write-Host "[FAIL] EditMode 测试未通过: $TestResultsFile（ran=$testRan, failed=$testFailed）"
            if (Test-Path $TestResultsFile) { Get-Content $TestResultsFile -TotalCount 2 }
            exit 1
        }
        Write-Host "[OK] EditMode 测试通过: $TestResultsFile (failed=0)" -ForegroundColor Green
    }

    $standardSuccessLog = $logText -match 'Exiting batchmode successfully now!' -and
        $logText -match 'Application will terminate with return code 0'
    $editModeSuccessLog = $RunTests -and $testRan -and $testPassed
    $playerBuildSuccessLog = -not $Quick -and -not $RunTests -and -not $ProbeWindow -and
        $logText -match '\[BuildScript\] 构建完成: Succeeded'
    if (-not $standardSuccessLog -and -not $editModeSuccessLog -and -not $playerBuildSuccessLog) {
        Write-Host "[FAIL] Unity 日志缺少成功退出记录：$LogFile" -ForegroundColor Red
        exit 1
    }

    if ($exitCode -eq 0) {
        if (-not $Quick -and -not $RunTests) {
            $exeOutputDir = if ([string]::IsNullOrWhiteSpace($BuildOutputDir)) { $DefaultOutputDir } else { $BuildOutputDir }
            $exeName = if ($ProbeWindow) { "Live2DProbe.exe" } else { "DesktopPet.exe" }
            $exe = Join-Path $exeOutputDir $exeName
            $exeItem = Get-Item -LiteralPath $exe -ErrorAction SilentlyContinue
            $exeFresh = ($null -ne $exeItem -and $exeItem.LastWriteTimeUtc -ge $buildStartedAt.ToUniversalTime())
            # 增量无变化时 BuildPipeline 直接返回 Succeeded，不会重写内容相同的 exe 时间戳。
            $managedAssembly = Join-Path $exeOutputDir "DesktopPet_Data\Managed\Assembly-CSharp.dll"
            $unchangedIncremental = ($playerBuildSuccessLog -and (Test-Path -LiteralPath $managedAssembly -PathType Leaf))
            if ($null -eq $exeItem -or $exeItem.PSIsContainer -or $exeItem.Length -eq 0 -or (-not $exeFresh -and -not $unchangedIncremental)) {
                Write-Host "[FAIL] 缺少本次构建的新鲜 Player 主产物：$exe" -ForegroundColor Red
                exit 1
            }
            if (-not $ProbeWindow -and -not $playerBuildSuccessLog) {
                Write-Host "[FAIL] 缺少本次 BuildScript 成功记录：$LogFile" -ForegroundColor Red
                exit 1
            }
            $size = [math]::Round($exeItem.Length / 1MB, 1)
            Write-Host "[OK] Output: $exe ($size MB)" -ForegroundColor Green
            if (-not $ProbeWindow) {
                # F2 WebView2 chat frontend belongs to EVERY full Player build, not only FX_DAILY:
                # omitting Chat/ in default builds makes the F2 frontend appear to vanish.
                # Stage into a fresh output only. Never replace a running WebView installation.
                $chatDir = Join-Path $exeOutputDir 'Chat'
                $chatStage = Join-Path $exeOutputDir ('Chat.stage.' + [Guid]::NewGuid().ToString('N'))
                try {
                    $runningHost = Get-Process -Name 'FuXuan.WebView' -ErrorAction SilentlyContinue |
                        Where-Object { $_.Path -and $_.Path.StartsWith($chatDir + '\', [StringComparison]::OrdinalIgnoreCase) }
                    if ($runningHost) { throw "WebView2 host still running from $chatDir; close it before rebuilding into this directory." }
                    $hostBuilder = Get-Command pwsh.exe -CommandType Application -ErrorAction SilentlyContinue |
                        Select-Object -ExpandProperty Source -First 1
                    if (-not $hostBuilder) { $hostBuilder = Join-Path $PSHOME 'powershell.exe' }
                    & $hostBuilder -NoProfile -File (Join-Path $RootDir 'frontend\launch_app.ps1') -StageOnly -StageDirectory $chatStage
                    if ($LASTEXITCODE -ne 0) { throw 'WebView2 package verification failed.' }
                    if (-not (Test-Path -LiteralPath (Join-Path $chatStage 'FuXuan.WebView.exe') -PathType Leaf)) {
                        throw 'Bundled WebView2 host not found in staged directory.'
                    }
                    if (Test-Path -LiteralPath $chatDir) { Remove-Item -LiteralPath $chatDir -Recurse -Force -ErrorAction Stop }
                    Move-Item -LiteralPath $chatStage -Destination $chatDir -ErrorAction Stop
                } catch {
                    if (Test-Path -LiteralPath $chatStage) { Remove-Item -LiteralPath $chatStage -Recurse -Force -ErrorAction SilentlyContinue }
                    Write-Host "[FAIL] Bundled WebView2: $($_.Exception.Message)" -ForegroundColor Red
                    exit 1
                }
                Write-Host "[OK] Bundled WebView2 -> $chatDir" -ForegroundColor Green
                # Quiet entry (FuXuan.exe) ships in EVERY full build so shortcuts, installer
                # icons and autostart never fall back to flashing raw DesktopPet.exe.
                $entry = Join-Path $exeOutputDir 'FuXuan.exe'
                $entryTmp = Join-Path $exeOutputDir ('FuXuan.entry.' + [Guid]::NewGuid().ToString('N') + '.exe')
                try {
                    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
                    & $compiler /nologo /target:winexe /platform:x86 /optimize+ "/out:$entryTmp" (Join-Path $RootDir 'scripts\daily\QuietStart.cs')
                    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $entryTmp -PathType Leaf)) {
                        throw 'Failed to compile FuXuan.exe quiet entry.'
                    }
                    [System.IO.File]::Copy($entryTmp, $entry, $true)
                    Remove-Item -LiteralPath $entryTmp -Force -ErrorAction SilentlyContinue
                } catch {
                    if (Test-Path -LiteralPath $entryTmp) { Remove-Item -LiteralPath $entryTmp -Force -ErrorAction SilentlyContinue }
                    Write-Host "[FAIL] Quiet entry: $($_.Exception.Message)" -ForegroundColor Red
                    exit 1
                }
                Write-Host "[OK] Quiet entry -> $entry" -ForegroundColor Green
                $bundledSrc = Join-Path $RootDir "motion_gen\exports\v6_heading"
                $onnxSrc = Join-Path $bundledSrc "fuxuan_cfm_v1.onnx"
                $manifestSrc = Join-Path $bundledSrc "model_manifest.json"
                if ((Test-Path -LiteralPath $onnxSrc) -and (Test-Path -LiteralPath $manifestSrc)) {
                    $motionDst = Join-Path $exeOutputDir "DesktopPet_Data\MotionModel"
                    New-Item -ItemType Directory -Path $motionDst -Force | Out-Null
                    Copy-Item -LiteralPath $onnxSrc, $manifestSrc -Destination $motionDst -Force
                    Write-Host "[OK] Bundled MotionModel -> $motionDst" -ForegroundColor Green
                }
            }
        }
        Write-Host "[OK] Build succeeded! ($elapsed)" -ForegroundColor Green
        exit 0
    } else {
        $Host.UI.RawUI.ForegroundColor = "Red"
        Write-Host "[FAIL] Build failed with exit code $exitCode ($elapsed)"
        if (Test-Path $LogFile) {
            Write-Host ""
            Write-Host "--- Last 20 lines of log ---"
            Get-Content $LogFile -Tail 20
            Write-Host "-----------------------------"
        }
        exit $exitCode
    }
} finally {
    if ($CreatedBuildDataRoot -and (Test-Path -LiteralPath $BuildDataRoot)) {
        Remove-Item -LiteralPath $BuildDataRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($null -eq $OriginalDataRoot) {
        Remove-Item Env:FU_XUAN_DATA -ErrorAction SilentlyContinue
    } else {
        $env:FU_XUAN_DATA = $OriginalDataRoot
    }
    Remove-Item Env:BEE_CLEAN_CACHE -ErrorAction SilentlyContinue
    Set-Location $OldCwd
}
