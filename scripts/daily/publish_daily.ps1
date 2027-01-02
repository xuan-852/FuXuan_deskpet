#requires -Version 5.1
# Publish a tested local Player to the existing per-user E: installation.
# Default mode compares the Player with an installed release, without writing.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Player,
    [Parameter(Mandatory=$true)][ValidateRange(50,9999999)][int]$Version,
    [Parameter(Mandatory=$true)][ValidatePattern('\A[0-9a-fA-F]{7,40}\z')][string]$Hash,
    [ValidatePattern('\AR[0-9]+-[0-9a-f]{7,40}\z')][string]$QuietStartRelease,
    [switch]$NextFlow,
    [string]$AssemblyReport,
    [switch]$Preflight,
    [switch]$Publish
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($Preflight -and ($Publish -or !$NextFlow)) { throw 'Preflight requires NextFlow and never publishes.' }
if ($Publish -and $Version -ge 52 -and !$NextFlow) { throw 'R52+ publishing requires the NextFlow gate.' }
$source = [IO.Path]::GetFullPath($Player).TrimEnd('\')
if ($NextFlow) {
    if ($Version -lt 52 -or $source -notmatch '^E:\\FuXuanLab\\scratch\\[a-z0-9_ -]+\\engine-[a-f0-9]{32}\\Player$') {
        throw 'NextFlow requires R52 or later and a completed isolated engine build.'
    }
} elseif ($source -notmatch '^E:\\FuXuanLab\\scratch\\[a-z0-9_ -]+\\player$') {
    throw 'Expected a tested Player in a local scratch task.'
}
$root = 'E:\FuXuanDaily'
$label = "R$Version-" + $Hash.ToLowerInvariant()
$stage = Join-Path $root ('.stage-' + $label)
$release = Join-Path $root $label
$latest = Join-Path $root 'FuXuanLatest.exe'
$profiles = 'DesktopPet_Data\StreamingAssets\Profiles'
$daily = "$profiles\daily.yaml"
$profile = if ($NextFlow) { "$profiles\nextflow.yaml" } else { "$profiles\r$Version.yaml" }
$kernel = 'DesktopPet_Data\Managed\FuXuan.Next.dll'
$fixture = 'DesktopPet_Data\StreamingAssets\Ink47.bytes'

function Assert-LocalDirectory([string]$Path) {
    $dir = [IO.DirectoryInfo]::new($Path)
    while ($null -ne $dir) {
        if (-not $dir.Exists -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Directory missing or redirected: $($dir.FullName)"
        }
        $dir = $dir.Parent
    }
}
function Assert-RegularFile([string]$Path) {
    $entry = [IO.FileInfo]::new($Path)
    if (-not $entry.Exists -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "File missing or redirected: $Path"
    }
}
function Get-Digest([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose() }
}
function Get-ModuleId([string]$Path) {
    Assert-RegularFile $Path
    if ($PSVersionTable.PSEdition -eq 'Desktop') {
        return [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($Path)).ManifestModule.ModuleVersionId.ToString('N')
    }
    $stream = [IO.File]::OpenRead($Path)
    try {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $md = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            return $md.GetGuid($md.GetModuleDefinition().Mvid).ToString('N')
        } finally { $pe.Dispose() }
    } finally { $stream.Dispose() }
}
function Assert-NewRelease {
    foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($root)) {
        if ($entry -eq $release -or $entry -eq $stage) { throw "Already exists: $entry" }
    }
}

Assert-LocalDirectory $source
Assert-LocalDirectory $root
Assert-RegularFile $latest
$buildRoot = Split-Path $source
$taskRoot = if ($NextFlow) { Split-Path $buildRoot } else { $buildRoot }
Assert-RegularFile (Join-Path $taskRoot 'MANIFEST.json')
if ($NextFlow) {
    $proof = Join-Path $buildRoot 'COMPLETE'
    Assert-RegularFile $proof
    if ([IO.File]::ReadAllText($proof).Trim() -notmatch '\APlayer ([a-f0-9]{64})\z') {
        throw 'Missing or malformed engine completion stamp.'
    }
    $kernelPin = $Matches[1]
    $canonical = Join-Path $PSScriptRoot '..\..\code\desktop_unity\Assets\StreamingAssets\Profiles\nextflow.yaml'
    Assert-RegularFile $canonical
}
if ($Publish) { Assert-NewRelease } elseif (!$Preflight) { Assert-LocalDirectory $release }
if ($NextFlow -and ($Publish -or $Preflight)) {
    if (!$AssemblyReport) { throw 'Supply -AssemblyReport from the isolated clean NextFlow startup.' }
    $gate = Join-Path $PSScriptRoot '..\governance\next.py'
    Assert-RegularFile $gate
    $assembly = 'DesktopPet_Data\Managed\Assembly-CSharp.dll'
    $testedAssembly = (Get-FileHash -LiteralPath (Join-Path $source $assembly)).Hash
    $buildId = Get-ModuleId (Join-Path $source $assembly)
    $kernelId = Get-ModuleId (Join-Path $source $kernel)
    & python -B $gate candidate $buildRoot $AssemblyReport $Hash $buildId $kernelId | Out-Host
    if ($LASTEXITCODE) { throw 'NextFlow release evidence rejected.' }
}
$files = @{}
$dirs = [Collections.Generic.List[string]]::new()
$pending = [Collections.Generic.Queue[IO.DirectoryInfo]]::new()
$pending.Enqueue([IO.DirectoryInfo]::new($source))
# Walk one directory at a time. Never descend through a junction, even in Motion/deps.
while ($pending.Count) {
    $dir = $pending.Dequeue()
    foreach ($entry in $dir.EnumerateFileSystemInfos()) {
        $rel = $entry.FullName.Substring($source.Length + 1)
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Redirected source: $rel" }
        if ($entry.Name -eq '.test_mode') { throw "Test marker: $rel" }
        if ($entry -is [IO.DirectoryInfo]) {
            if ($dir.FullName -eq $source -and $entry.Name -like '*_BurstDebugInformation_DoNotShip') { continue }
            if ($dir.FullName -eq $source -and $entry.Name -notin @('Chat','Motion','MonoBleedingEdge','DesktopPet_Data')) {
                throw "Unknown build directory: $rel"
            }
            if ($rel -in @('Motion\bundle\linux','Motion\bundle\lib') -or $rel.StartsWith('Motion\bundle\src\', [StringComparison]::OrdinalIgnoreCase)) {
                throw "Unsupported Motion directory: $rel"
            }
            $dirs.Add($rel)
            $pending.Enqueue($entry)
            continue
        }
        if ($dir.FullName -eq $source -and $entry.Name -notin @('DesktopPet.exe','FuXuan.exe','TuanjiePlayer.dll','TuanjieCrashHandler32.exe')) {
            throw "Unknown build file: $rel"
        }
        # Isolated scenario input. Built-in shapes live in Resources.
        if ($NextFlow -and $rel -eq $fixture) { continue }
        if ($rel -eq $daily) { continue } # Map once below. Never overwrite a copied file.
        if ($rel -eq 'FuXuan.exe') { $rel = 'FuXuan.QuietStart.exe' }
        $files.Add($rel, $entry.FullName)
    }
}
# The Framework compiler emits distinct PE identities on each rebuild.
# An explicitly selected, previously installed launcher must still pass the
# exact same binary pin below. No fallback, PATH lookup or recompile here.
if ($QuietStartRelease) {
    $fromRelease = Join-Path $root $QuietStartRelease
    Assert-LocalDirectory $fromRelease
    $quiet = Join-Path $fromRelease 'FuXuan.QuietStart.exe'
    Assert-RegularFile $quiet
    $files['FuXuan.QuietStart.exe'] = $quiet
}
$files.Add('FuXuan.exe', $latest)
$required = @(
    'DesktopPet.exe','FuXuan.exe','FuXuan.QuietStart.exe','TuanjiePlayer.dll','TuanjieCrashHandler32.exe',
    'Chat\FuXuan.WebView.exe','Chat\Microsoft.Web.WebView2.Core.dll','Chat\Microsoft.Web.WebView2.WinForms.dll','Chat\WebView2Loader.dll',
    'MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll','DesktopPet_Data\Managed\Assembly-CSharp.dll',
    'DesktopPet_Data\globalgamemanagers','DesktopPet_Data\resources.assets','DesktopPet_Data\level0',$profile,
    'Motion\bundle\MANIFEST.json','Motion\worker\worker.py','Motion\worker\runtime.py','Motion\worker\pins.json',
    'Motion\worker\m21_windows.py','Motion\worker\m21_windows_requirements.txt','Motion\worker\reference_free.py',
    'Motion\sample\.m17_sample_free','Motion\sample\LICENSE.txt','Motion\sample\stance.json',
    'Motion\python\python.exe','Motion\python\python313.dll','Motion\python\python313._pth',
    'Motion\deps\mujoco\mujoco.dll','Motion\deps\onnxruntime\capi\onnxruntime.dll',
    'Motion\deps\onnxruntime\capi\onnxruntime_pybind11_state.pyd','Motion\deps\numpy\_core\_multiarray_umath.cp313-win_amd64.pyd'
)
if ($NextFlow) { $required += $kernel }
foreach ($key in $required) {
    if (-not $files.ContainsKey($key) -or [IO.FileInfo]::new($files[$key]).Length -le 0) {
        throw "Missing or empty build input: $key"
    }
}
$files.Add($daily, $files[$profile])
$yaml = [IO.File]::ReadAllText($files[$profile])
foreach ($pattern in @('(?m)^schema:\s*3\s*$','(?m)^components:\s*$','(?m)^\s*-\s*pose\.contemplate48\s*$','(?m)^\s*-\s*plan\.activity47\s*$',
    '(?m)^\s*-\s*sensor\.stage49\s*$')) {
    if ($yaml -notmatch $pattern) { throw "Unexpected daily profile: $pattern" }
}
$providers = if ($NextFlow) {
    @('attention.context51','motion.flow51','body.coordinator52','body.commit51','services.authority51',
      'workspace.next','planner.next','executor.phased','live.facts','live.project','live.evidence',
      'live.policy51','live.submit','surface.retained52','ink.inertia52')
} elseif ($Version -eq 51) {
    @('attention.context51','motion.flow51','planner.continuous51','body.coordinator51','body.commit51','services.authority51')
} else {
    @('attention.context45','motion.m17','planner.spaced47','body.commit')
}
if (-not $NextFlow) { $providers += 'ink.stars48' }
foreach ($component in $providers + @('stage.exhibit49','continuity.space49','ability.room48','ability.ponder48','ability.stars48','motion.recovery48','motion.startup50','health.startup50')) {
    if ($yaml -notmatch ('(?m)^\s*-\s*'+[regex]::Escape($component)+'\s*$')) { throw "Missing daily provider: $component" }
}
$motionPins = @{}
$pinSource = [IO.File]::ReadAllText($files['Motion\worker\pins.json']) | ConvertFrom-Json
foreach ($pin in $pinSource.PSObject.Properties) {
    $key = 'Motion\bundle\' + $pin.Name.Replace('/', '\')
    if ($pin.Name -notmatch '\A[\w.-]+(?:/[\w.-]+)*\z' -or $pin.Name.Split('/') -contains '..' -or
        $pin.Value -notmatch '\A[a-f0-9]{64}\z' -or -not $files.ContainsKey($key)) { throw "Invalid or absent Motion pin: $key" }
    $motionPins.Add($key, $pin.Value)
}
if ($motionPins.Count -ne 12 -or -not $motionPins.ContainsKey('Motion\bundle\motionbricks\motionbricks\assets\onnx\soma\mmm_v6_soma_fp32.onnx')) {
    throw 'Incomplete SOMA pin set.'
}
$lock = [IO.File]::ReadAllText($files['Motion\worker\m21_windows_requirements.txt'])
$expected = @([regex]::Matches($lock, '(?m)^([\w.-]+)==([\w.]+) ') | ForEach-Object {
    ($_.Groups[1].Value -replace '[-_.]+','_') + '-' + $_.Groups[2].Value + '.dist-info'
})
$actual = @($dirs | Where-Object { $_ -match '^Motion\\deps\\[^\\]+\.dist-info$' } | ForEach-Object { [IO.Path]::GetFileName($_) })
if (-not $expected.Count -or $actual.Count -ne $expected.Count -or (Compare-Object $expected $actual)) {
    throw 'Motion dependency set differs from the Windows lock file.'
}
$drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($root))
$before = $drive.AvailableFreeSpace
[long]$bytes = 0
foreach ($key in $files.Keys) {
    if ($key -like 'Motion\bundle\src\*' -and -not $motionPins.ContainsKey($key)) { throw "Unpinned source: $key" }
    $bytes += [IO.FileInfo]::new($files[$key]).Length
}
# Include a cluster allowance for each entry, plus headroom for Windows and the running desktop.
$need = $bytes + ($files.Count + $dirs.Count + 1) * 4096L + 2GB
if ($Publish -and $before -lt $need) { throw "Insufficient E: space. Need $need, have $before bytes." }

$sha = [Security.Cryptography.SHA256]::Create()
try {
    $digests = @{}
    foreach ($key in $files.Keys) {
        $digest = Get-Digest $files[$key]
        if ($motionPins.ContainsKey($key) -and $motionPins[$key] -ne $digest) { throw "Motion pin mismatch: $key" }
        $digests.Add($key, $digest)
    }
    if ($digests['FuXuan.exe'] -ne '52076B713A6677A0244D1A632E2D5C9940DA9EA66D5F39BA71DA075516BEED7C' -or
        $digests['FuXuan.exe'] -eq $digests['FuXuan.QuietStart.exe']) { throw 'Unexpected launcher or missing native QuietStart.' }
    if ($digests['Motion\sample\LICENSE.txt'] -ne '8576BAC1DC9F045837D8F2D43286F255A85E85200CBC0841AFA642EA31B9998A') {
        throw 'Motion sample licence mismatch.'
    }
    if ($digests['FuXuan.QuietStart.exe'] -ne '08F3805CC627B55DA592208A80F9122CD05BC757869529D95E30D19E1483CFDA') {
        throw 'Native launcher differs from the verified daily launcher.'
    }
    if ($digests[$daily] -ne $digests[$profile]) { throw 'Daily profile changed before staging.' }
    Assert-LocalDirectory $root
    if ($NextFlow -and ($digests[$kernel] -ne $kernelPin -or $digests[$daily] -ne (Get-Digest $canonical))) {
        throw 'NextFlow kernel or profile differs from the completed build and release source.'
    }
    if ($NextFlow -and ($Publish -or $Preflight) -and $digests[$assembly] -ne $testedAssembly) {
        throw 'Assembly changed after verification.'
    }
    if ($Preflight) {
        return [pscustomobject]@{Preflight=$source; Files=$files.Count; MotionPins=$motionPins.Count; Published=$false}
    }
    if (-not $Publish) {
        if ($NextFlow -and (Test-Path -LiteralPath (Join-Path $release $fixture))) {
            throw 'Isolated shape fixture found in daily release.'
        }
        foreach ($dir in $dirs) { Assert-LocalDirectory (Join-Path $release $dir) }
        foreach ($key in $files.Keys) {
            $target = Join-Path $release $key
            Assert-RegularFile $target
            if ((Get-Digest $target) -ne $digests[$key]) { throw "Installed file mismatch: $key" }
        }
        return [pscustomobject]@{Verified=$release; Files=$files.Count; MotionPins=$motionPins.Count}
    }
    Assert-NewRelease
    if ($drive.AvailableFreeSpace -lt $need) { throw 'E: free space changed before staging.' }
    # No -Force. A failed attempt stays ineligible and untouched for manual inspection.
    $null = New-Item -Path $stage -ItemType Directory -ErrorAction Stop
    Assert-LocalDirectory $stage
    foreach ($dir in $dirs) {
        $target = [IO.Path]::Combine($stage, $dir)
        Assert-LocalDirectory ([IO.Path]::GetDirectoryName($target))
        $null = New-Item -Path $target -ItemType Directory -ErrorAction Stop
    }
    foreach ($key in $files.Keys) {
        $target = [IO.Path]::Combine($stage, $key)
        $from = $files[$key]
        Assert-LocalDirectory ([IO.Path]::GetDirectoryName($target))
        Assert-LocalDirectory ([IO.Path]::GetDirectoryName($from))
        Assert-RegularFile $from
        [IO.File]::Copy($from, $target, $false)
        Assert-RegularFile $target
        if ((Get-Digest $target) -ne $digests[$key]) { throw "Staged file mismatch: $key" }
    }
    if ($drive.AvailableFreeSpace -lt 2GB) { throw 'E: free space below the reserve. Do not activate.' }
    # Keep the old package selected until every file has passed verification.
    # A disabled start-at-login setting remains disabled. Older tray builds
    # may have set Run to their own copy of the selector, so normalize it.
    $runPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $run = Get-ItemPropertyValue -LiteralPath $runPath -Name DesktopPet -ErrorAction SilentlyContinue
    $stable = '"' + $latest + '"'
    if ($run -and $run -ne $stable) {
        $versionEntry = '^"' + [regex]::Escape($root) + '\\R[0-9]+-[a-f0-9]{7,40}\\FuXuan\.exe"( --ollama)?$'
        if ($run -notmatch $versionEntry) { throw 'Unexpected startup entry. Kept the release in staging.' }
        Set-ItemProperty -LiteralPath $runPath -Name DesktopPet -Value $stable
    }
    [IO.Directory]::Move($stage, $release)
    try {
        $chosen = & $latest --check | Select-Object -First 1
        if ($chosen -ne (Join-Path $release 'FuXuan.QuietStart.exe')) {
            throw 'The new release did not win the selection check.'
        }
    } catch {
        [IO.Directory]::Move($release, $stage)
        throw
    }
    [pscustomobject]@{
        Release=$release; Selected=$chosen; Files=$files.Count; PayloadBytes=$bytes
        MotionPins=$motionPins.Count; Dependencies=$actual.Count; FreeAfter=$drive.AvailableFreeSpace
    }
} finally { $sha.Dispose() }
