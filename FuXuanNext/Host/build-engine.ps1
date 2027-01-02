[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$OutputRoot,
    [ValidateSet("Portable","Quick","Tests","Player")][string]$Mode = "Portable",
    [string]$MotionSource,
    [string]$TestRun,
    [string]$UnityExe = "D:\Unity\editor\2022.3.62t7\Editor\Tuanjie.exe",
    [string]$Compiler = "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe"
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Mode -eq 'Player' -and (!$MotionSource -or !(Test-Path -LiteralPath $MotionSource -PathType Container))) {
    throw 'Player requires -MotionSource with the pinned local runtime'
}
$task = (Resolve-Path -LiteralPath $OutputRoot).ProviderPath.TrimEnd('\')
if ((Split-Path $task -Parent) -ne 'E:\FuXuanLab\scratch' -or (Split-Path $task -Leaf) -notmatch '^\d{8}-.+') {
    throw 'Choose a registered scratch task'
}
foreach ($p in @((Split-Path $task -Parent),$task,"$task\MANIFEST.json")) {
    if ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked path: $p" }
}
$manifest = Get-Content -LiteralPath "$task\MANIFEST.json" -Raw -Encoding UTF8 | ConvertFrom-Json
if (!$manifest.owner -or !$manifest.task -or !$manifest.created -or [datetime]$manifest.expires -le (Get-Date)) { throw "Invalid task" }

$next = Split-Path $PSScriptRoot -Parent
$root = Split-Path $next -Parent
# A Player can reuse tests from this task only when inputs and portable DLL match.
$proof = Join-Path $root 'scripts\governance\proof.py'
if ($TestRun -and $Mode -ne 'Player') { throw 'Only Player takes -TestRun' }
if ($Mode -eq 'Player' -and !$TestRun) {
    $TestRun = & $PSCommandPath -Mode Tests -OutputRoot $task -Compiler $Compiler -UnityExe $UnityExe | Select-Object -Last 1
    if (!$TestRun) { throw 'No verified test run' }
}
if ($Mode -in @('Tests','Player')) {
    $before = & python -B $proof fingerprint
    if ($LASTEXITCODE -ne 0 -or $before -notmatch '^[a-f0-9]{64}$') { throw 'Missing input fingerprint' }
    if ($Mode -eq 'Tests') {
        $dependency = & "$next\build.ps1" -OutputRoot $task -Verify | Select-Object -Last 1
        if (!$dependency) { throw 'Independent component verification failed' }
    } else {
        $dependency = (Resolve-Path -LiteralPath $TestRun).ProviderPath
        & python -B $proof tests $dependency | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'Independent / Editor evidence missing or stale' }
    }
}
$assets = Join-Path $root 'code\desktop_unity\Assets'
$ref = Join-Path (Split-Path $UnityExe -Parent) 'Data\NetStandard\ref\2.1.0\netstandard.dll'
$bin = Join-Path $task ("engine-" + [guid]::NewGuid().ToString('N'))
New-Item $bin -ItemType Directory | Out-Null
$utf = [Text.UTF8Encoding]::new($false)
$lib = Join-Path $bin 'FuXuan.Next.dll'

# The normal .NET verification compiles each family independently. Bundle the
# synchronous providers into one managed plugin for the engine. The graph never
# loads arbitrary filenames from a profile. SlowJob requires .NET 8.
$files = @(
    Get-ChildItem "$next\Runtime" -Filter *.cs -File | Where-Object { $_.Name -ne 'SlowJob.cs' }
    Get-ChildItem "$next\Contracts","$next\Host\Core" -Filter *.cs -File -Recurse
    Get-Item -LiteralPath "$next\Host\Portable.cs"
    Get-ChildItem "$next\Components" -Directory | Where-Object { $_.Name -notin @('Preview','WorldScenes','Scenes','Replay','Direct','Policy','Display','Sensors','Witness') } |
        ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Filter *.cs -File -Recurse }
)
& "$PSScriptRoot\verify-portable.ps1" -Compiler $Compiler -Reference $ref -NextRoot $next -OutputDir $bin -Sources $files.FullName
$flags = @('/nologo','/langversion:12','/target:library','/nostdlib+','/deterministic+','/optimize+','/nullable:enable','/warnaserror+','/define:NEXT_PORTABLE',
    ('/out:"{0}"' -f $lib), ('/reference:"{0}"' -f $ref))
$flags += $files.FullName | Sort-Object | ForEach-Object { '"{0}"' -f $_ }
[IO.File]::WriteAllLines("$bin\engine.rsp", [string[]]$flags, $utf)
& $Compiler /noconfig "@$bin\engine.rsp" | Out-Host
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $lib)) { throw 'Engine library failed' }
$hash = (Get-FileHash -LiteralPath $lib).Hash
if ($Mode -ne 'Portable') {
    # Stage only for this invocation. Never overwrite an existing plugin or user response file.
    $plugin = Join-Path $assets 'Plugins\FuXuan.Next.dll'
    $response = Join-Path $assets 'csc.rsp'
    $lock = Join-Path $bin 'csc.rsp'
    [IO.File]::WriteAllText($lock, '-define:FX_NEXT', $utf)
    if (Get-Process -Name Tuanjie -ErrorAction SilentlyContinue) { throw 'Editor already open' }
    foreach ($target in @($plugin,$response,"$plugin.meta","$response.meta")) {
        if (Test-Path -LiteralPath $target) { throw "Already exists: $target" }
    }
    foreach ($folder in @($assets,(Split-Path $plugin -Parent))) {
        if ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked folder: $folder" }
    }
    if (!(Test-Path "$assets\Scripts\ChatConfig.cs") -or !(Test-Path "$assets\..\Library")) { throw "Incomplete Editor checkout" }
    $owned = @{}
    $daily = $env:FU_XUAN_BUILD_DAILY
    try {
        [IO.File]::Copy($lib,$plugin,$false)
        $owned[$plugin] = $hash
        [IO.File]::Copy($lock,$response,$false)
        $owned[$response] = (Get-FileHash $lock).Hash
        $env:FU_XUAN_BUILD_DAILY = "1"
        $log = "$bin\engine.log"
        $cmd = @('-NoProfile','-File',"$root\build.ps1",'-UnityExe',$UnityExe,'-NoKill','-LogFile',$log)
        if ($Mode -eq "Quick") { $cmd += '-Quick' }
        elseif ($Mode -eq "Tests") { $cmd += '-RunTests' }
        else { $cmd += @('-OutputDir',"$bin\Player") }
        & (Get-Process -Id $PID).Path @cmd | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Editor $Mode failed, see $log" }
        if ($Mode -eq "Tests") {
            [IO.File]::Copy("$root\logs\build\test_results.xml","$bin\tests.xml",$false)
            if (!(Select-String -LiteralPath "$bin\tests.xml" -Pattern 'NextWorkspaceTests' -Quiet)) { throw 'Missing engine integration tests' }
        } elseif ($Mode -eq "Player") {
            $bundled = "$bin\Player\DesktopPet_Data\Managed\FuXuan.Next.dll"
            if (!(Test-Path $bundled)) { throw "Plugin missing in Player" }
            & "$root\scripts\daily\InstallMotion.ps1" -VerifiedRuntime -Source $MotionSource -Destination "$bin\Player\Motion" | Out-Host
            if (!(Test-Path "$bin\Player\Motion\worker")) { throw "Missing motor worker" }
        }
    }
    finally {
        $env:FU_XUAN_BUILD_DAILY = $daily
        foreach ($path in $owned.Keys) {
            if ((Test-Path -LiteralPath $path) -and (Get-FileHash -LiteralPath $path).Hash -eq $owned[$path]) {
                Remove-Item -LiteralPath $path
                $meta = "$path.meta"
                if ((Test-Path -LiteralPath $meta) -and !((Get-Item -LiteralPath $meta -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                    Remove-Item -LiteralPath $meta
                }
            }
        }
    }
}
if ($Mode -in @('Player','Tests')) {
    & python -B $proof seal $bin $Mode $before $dependency | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Incomplete $Mode evidence" }
}
[IO.File]::WriteAllText("$bin\COMPLETE", "$Mode $hash", $utf)
Write-Output $bin
