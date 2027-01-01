[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$OutputRoot,
    [string]$Compiler,
    [string[]]$ActivityTrace = @(),
    [switch]$AuditR51,
    [switch]$WithBodyTrace,
    [switch]$Verify
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
if ($WithBodyTrace -and !$ActivityTrace.Count) { throw "-WithBodyTrace requires -ActivityTrace" }
# Use only an initialized task directory. Never write binaries under Unity or the checkout.
$task = (Resolve-Path -LiteralPath $OutputRoot).ProviderPath
$task = $task.TrimEnd('\', '/')
if ((Split-Path $task -Parent) -ne 'E:\FuXuanLab\scratch' -or (Split-Path $task -Leaf) -notmatch '^\d{8}-.+') {
    throw "OutputRoot must be a dated task directly under E:\FuXuanLab\scratch"
}
foreach ($path in @((Split-Path $task -Parent), $task, "$task/MANIFEST.json")) {
    if ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing link: $path" }
}
if (-not (Test-Path -LiteralPath "$task/MANIFEST.json" -PathType Leaf)) { throw "Missing task MANIFEST.json in $task" }
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath "$task/MANIFEST.json" | ConvertFrom-Json
if (-not ($manifest.owner -and $manifest.task -and $manifest.created -and $manifest.expires)) { throw "Invalid task manifest" }
if ([datetime]$manifest.expires -le (Get-Date)) { throw "Expired task directory: $task" }

# A build without COMPLETE is never a runnable release. Do not mix old and new assemblies.
$bin = Join-Path $task ("next-" + [guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $bin) { throw "Build output already exists" }
$utf = [Text.UTF8Encoding]::new($false)
function Write-NextFile([string]$Path, [string]$Text) {
    [IO.File]::WriteAllText($Path, $Text, $utf)
}
function Build-NextAssembly([string]$Name, [string[]]$Sources, [string[]]$Dependencies, [switch]$Executable) {
    if (-not $Sources) { throw "Missing sources for $Name" }
    $target = if ($Executable) { "exe" } else { "library" }
    $flags = @("/nostdlib+", "/nologo", "/deterministic+", "/optimize+", "/langversion:12",
               "/nullable:enable", "/warnaserror+", "/target:$target", ('/out:"{0}/{1}.dll"' -f $bin,$Name))
    $flags += $frameworkFiles | ForEach-Object { '/reference:"{0}"' -f $_ }
    $flags += $Dependencies | ForEach-Object { if ($_) { '/reference:"{0}/{1}.dll"' -f $bin,$_ } }
    $flags += $Sources | ForEach-Object { '"{0}"' -f $_ }
    $rsp = Join-Path $bin "$Name.rsp"
    Write-NextFile $rsp ($flags -join [Environment]::NewLine)
    & $driver @prefix /noconfig "@$rsp" | Out-Host
    if ($LASTEXITCODE) { throw "Compilation failed for $Name ($LASTEXITCODE)" }
    if ($Executable) {
        Write-NextFile "$bin/$Name.runtimeconfig.json" '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
    }
}
function Confirm-NextBoundary([string]$Name, [string]$Type, [string]$Expected) {
    $probe = "$bin/probe-$Name.cs"
    $response = "$bin/probe-$Name.rsp"
    $flags = Get-Content -LiteralPath "$bin/$Name.rsp" -Encoding UTF8 | Where-Object { $_ -like '/reference:*' }
    Write-NextFile $probe ("public sealed class Probe { public global::$Type Value => throw new System.Exception(); }")
    $all = @('/nostdlib+', '/nologo', '/target:library', ('/out:"{0}/probe.dll"' -f $bin)) + $flags + @('"' + $probe + '"')
    Write-NextFile $response ($all -join [Environment]::NewLine)
    $report = & $driver @prefix /noconfig "@$response" 2>&1
    if (-not $LASTEXITCODE -or ($report -join ' ') -notmatch $Expected) {
        throw "Boundary probe $Name -> $Type returned unexpected result: $report"
    }
    Write-Host "Blocked $Name -> $Type"
}
function Get-NextSources([string]$Directory) {
    (Get-ChildItem -LiteralPath "$PSScriptRoot/$Directory" -Filter *.cs -File | Sort-Object Name).FullName
}
$oldEnv = @{}
foreach ($key in "TEMP","TMP","DOTNET_CLI_HOME","DOTNET_CLI_TELEMETRY_OPTOUT") {
    $oldEnv[$key] = [Environment]::GetEnvironmentVariable($key)
}
try {
    $env:TEMP = $env:TMP = $env:DOTNET_CLI_HOME = $task
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
    [IO.Directory]::CreateDirectory($bin) | Out-Null
    $runtime = dotnet --list-runtimes | ForEach-Object {
        if ($_ -match '^Microsoft.NETCore.App (8\.0\.\d+) \[(.+)\]$') {
            [pscustomobject]@{Version=[version]$Matches[1]; Path=(Join-Path $Matches[2] $Matches[1])}
        }
    } | Sort-Object Version -Descending | Select-Object -First 1
    if (-not $runtime) { throw ".NET 8 runtime required" }
    $prefix = @()
    if (-not $Compiler) {
        $sdk = dotnet --list-sdks | ForEach-Object {
            if ($_ -match '^((?:8|9|1\d)\.\d+\.\d+) \[(.+)\]$') { Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll" }
        } | Select-Object -Last 1
        if ($sdk) { $Compiler = $sdk }
        else {
            $Compiler = Get-ChildItem "$env:ProgramFiles/Microsoft Visual Studio/2022/*/MSBuild/Current/Bin/Roslyn/csc.exe" -File |
                Select-Object -First 1 -ExpandProperty FullName
        }
    }
    if (-not $Compiler) { throw "Set -Compiler to Roslyn csc.exe or csc.dll supporting C# 12" }
    $driver = (Resolve-Path -LiteralPath $Compiler).ProviderPath
    if ($driver.EndsWith(".dll")) { $prefix = @($driver); $driver = "dotnet" }
    Write-Host "C# compiler $Compiler | .NET $($runtime.Version)"
    $frameworkFiles = foreach ($dll in Get-ChildItem -LiteralPath $runtime.Path -Filter *.dll -File) {
        try { [Reflection.AssemblyName]::GetAssemblyName($dll.FullName) | Out-Null; $dll.FullName }
        catch [BadImageFormatException] { continue }
    }
    Build-NextAssembly Next.Runtime (Get-NextSources Runtime) @()
    Build-NextAssembly Next.Contracts (Get-NextSources Contracts) @()
    $base = @("Next.Runtime", "Next.Contracts")
    Build-NextAssembly Next.Host (Get-NextSources "Host/Core") $base
    # Every provider family is compiled separately. Never reference another family.
    $plugins = foreach ($folder in Get-ChildItem -LiteralPath "$PSScriptRoot/Components" -Directory | Sort-Object Name) {
        if ($folder.Name -cnotmatch '^[A-Za-z][A-Za-z0-9_]*$') { throw "Invalid component folder $folder" }
        $lib = "Next.Plugin.$($folder.Name)"
        Build-NextAssembly $lib (Get-NextSources "Components/$($folder.Name)") $base
        '"{0}"' -f $lib
    }
    # Only names selected by this build are loaded. Old DLLs on disk do not participate.
    $catalog = Join-Path $bin "Catalog.g.cs"
    Write-NextFile $catalog ('internal static class Catalog { internal static readonly string[] Names = [' + ($plugins -join ',') + ']; }')
    Build-NextAssembly Next.Cli (@(Get-NextSources Cli) + $catalog) @("Next.Runtime") -Executable
    if ($Verify) {
        # Real negative compilations use the very same reference lists as the production targets.
        Confirm-NextBoundary "Next.Runtime" "Next.Contracts.Goal" "CS0246|CS0234|CS0400"
        Confirm-NextBoundary "Next.Contracts" "Next.Runtime.Component" "CS0246|CS0234|CS0400"
        Confirm-NextBoundary "Next.Plugin.Policy" "Examples.Sensors.Track" "CS0246|CS0234|CS0400"
        Confirm-NextBoundary "Next.Plugin.Sensors" "UnityEngine.Transform" "CS0246|CS0234|CS0400"
        Build-NextAssembly Next.Tests (@(Get-NextSources Tests) + $catalog) ($base + "Next.Host") -Executable
        & dotnet "$bin/Next.Tests.dll" "$PSScriptRoot/Profiles" | Tee-Object -FilePath "$bin/results.txt" | Out-Host
        if ($LASTEXITCODE) { throw "Test suite failed" }
        $profiles = & python -B "$PSScriptRoot/tools/verify_profiles.py" "$bin/Next.Cli.dll"
        if ($LASTEXITCODE) { throw "Process replay failed" }
        Write-NextFile "$bin/replay.json" ($profiles -join [Environment]::NewLine)
        Write-Host "CLI verification passed. See $bin/replay.json"
    }
    if ($AuditR51 -or $ActivityTrace.Count) {
        & python -B "$PSScriptRoot/tools/inventory.py" --check
        if ($LASTEXITCODE) { throw "R51 inventory check failed" }
        & python -B "$PSScriptRoot/tools/probe_r51.py" $bin $Compiler | Out-Host
        if ($LASTEXITCODE) { throw "R51 source probe differed from baseline" }
        & python -B "$PSScriptRoot/tools/extract_oracle.py" $bin
        if ($LASTEXITCODE) { throw "Cannot reconstruct R51 source baseline" }
        & python -B "$PSScriptRoot/tools/extract_work.py" "$PSScriptRoot/../code/desktop_unity/Assets/Scripts" "$bin/WorkOracle.g.cs"
        if ($LASTEXITCODE) { throw "Cannot reconstruct R51 workspace baseline" }
        Build-NextAssembly Next.Compare (@(Get-NextSources Compare) + $catalog + "$bin/R51Oracle.g.cs" + "$bin/WorkOracle.g.cs") $base -Executable
        $cases = @("") + $ActivityTrace
        for ($index = 0; $index -lt $cases.Count; $index++) {
            $arguments = @("$bin/Next.Compare.dll", "$PSScriptRoot/Profiles/activity.yaml")
            if ($index -gt 0) {
                if ([string]::IsNullOrWhiteSpace($cases[$index])) { throw "Empty -ActivityTrace" }
                $arguments += $cases[$index]
                if ($WithBodyTrace) { $arguments += "--with-body" }
            }
            $comparison = & dotnet @arguments
            $code = $LASTEXITCODE
            if ($comparison) { Write-NextFile "$bin/compare-$index.json" ($comparison -join [Environment]::NewLine) }
            if ($code -eq 2) { throw "Historical output diverged at capture $index, see $bin/compare-$index.json" }
            if ($code) { throw "Decision comparison $index failed in $bin" }
            $summary = $comparison | ConvertFrom-Json
            Write-Host "R51 $index steps=$($summary.Frames) selector_differences=$($summary.R51SourceDiff.Frames)"
            if ($index -eq 0) {
                Write-Host "Stage cells=$($summary.Stage.Frames) differences=$($summary.Stage.UnexpectedDifferences)"
                Write-Host "Workspace=$($summary.Workspace.Frames) explicit tightenings=$($summary.Workspace.MixedSourceSuppressed) unexpected=$($summary.Workspace.UnexpectedDifferences)"
            } elseif ($WithBodyTrace) {
                Write-Host "Body subset=$($summary.Body.Frames) differences=$($summary.Body.Mismatches)"
            }
            if ($index -gt 0) { Write-Host "Archive differences=$($summary.ArchiveDiff.Frames) (separate from source comparison)" }
        }
        $negative = & python -B "$PSScriptRoot/tools/verify_selector.py" "$bin/Next.Compare.dll"
        if ($LASTEXITCODE) { throw "Selector negative control failed" }
        Write-NextFile "$bin/negative-control.json" ($negative -join [Environment]::NewLine)
    }
    Write-NextFile "$bin/COMPLETE" ("tests=" + [bool]$Verify)
    Write-Host "Built $bin/Next.Cli.dll"
    Write-Output $bin
}
finally {
    foreach ($key in $oldEnv.Keys) { [Environment]::SetEnvironmentVariable($key, $oldEnv[$key]) }
}
