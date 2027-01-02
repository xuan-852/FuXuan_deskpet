#requires -Version 5.1
# Check the exact NEXT_PORTABLE inputs before they share a single Unity DLL.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Compiler,
    [Parameter(Mandatory=$true)][string]$Reference,
    [Parameter(Mandatory=$true)][string]$NextRoot,
    [Parameter(Mandatory=$true)][string]$OutputDir,
    [Parameter(Mandatory=$true)][string[]]$Sources
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $NextRoot).ProviderPath.TrimEnd('\')
$bin = (Resolve-Path -LiteralPath $OutputDir).ProviderPath
$Compiler = (Resolve-Path -LiteralPath $Compiler).ProviderPath
$Reference = (Resolve-Path -LiteralPath $Reference).ProviderPath
if ($bin -notmatch '^E:\\FuXuanLab\\scratch\\\d{8}-[^\\]+\\[^\\]+$' -or
    !(Test-Path -LiteralPath (Join-Path (Split-Path $bin -Parent) 'MANIFEST.json') -PathType Leaf)) {
    throw 'Portable check needs a build directory in a registered scratch task.'
}
foreach ($path in @($root,$bin)) {
    $dir = [IO.DirectoryInfo]::new($path)
    while ($dir) {
        if (!$dir.Exists -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Missing or linked directory: $($dir.FullName)"
        }
        $dir = $dir.Parent
    }
}

# Do not rediscover families or repeat the engine's inclusion/exclusion rules.
$groups = @{}
$portable = $null
$seen = @{}
foreach ($source in $Sources) {
    $file = Get-Item -LiteralPath $source -Force
    if (!$file.FullName.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $file.PSIsContainer -or $file.Extension -ne '.cs' -or $seen.ContainsKey($file.FullName)) {
        throw "Invalid or duplicate portable source: $source"
    }
    for ($item = $file; $item.FullName -ne $root; $item = Get-Item -LiteralPath (Split-Path $item.FullName -Parent) -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked source: $source" }
    }
    $seen.Add($file.FullName, $true)
    $relative = $file.FullName.Substring($root.Length + 1)
    if ($relative -eq 'Host\Portable.cs') { $portable = $file.FullName; continue }
    if ($relative.StartsWith('Runtime\')) { $name = 'Next.Runtime' }
    elseif ($relative.StartsWith('Contracts\')) { $name = 'Next.Contracts' }
    elseif ($relative.StartsWith('Host\Core\')) { $name = 'Next.Host' }
    elseif ($relative -cmatch '^Components\\([A-Za-z][A-Za-z0-9_]*)\\') { $name = 'Next.Plugin.' + $Matches[1] }
    else { throw "Unclassified portable source: $relative" }
    if (!$groups.ContainsKey($name)) { $groups.Add($name, [Collections.Generic.List[string]]::new()) }
    $groups[$name].Add($file.FullName)
}
$core = @('Next.Runtime','Next.Contracts')
foreach ($name in $core + 'Next.Host') {
    if (!$groups.ContainsKey($name)) { throw "Missing portable group: $name" }
}
if (!$portable -or $groups.Count -lt 4) { throw 'Missing portable compatibility source or providers.' }

$check = Join-Path $bin 'portable-check'
$null = New-Item -ItemType Directory -Path $check
$utf = [Text.UTF8Encoding]::new($false)
# Keep the public clock and comparer in Runtime only. Reuse the internal
# framework polyfills in each assembly that has records or JSON attributes.
$compat = [IO.File]::ReadAllText($portable)
$split = [regex]::Match($compat, '(?m)^namespace Next\.Runtime\s*\{')
if (!$split.Success) { throw 'Review assembly ownership for changed Host/Portable.cs.' }
$polyfills = Join-Path $check 'Polyfills.g.cs'
[IO.File]::WriteAllText($polyfills, $compat.Substring(0,$split.Index) + "#endif" + [Environment]::NewLine, $utf)

foreach ($name in ($core + @('Next.Host') + @($groups.Keys | Where-Object { $_ -like 'Next.Plugin.*' } | Sort-Object))) {
    $dll = Join-Path $check "$name.dll"
    $rsp = Join-Path $check "$name.rsp"
    $flags = @('/nologo','/langversion:12','/target:library','/nostdlib+','/deterministic+','/optimize+',
        '/nullable:enable','/warnaserror+','/define:NEXT_PORTABLE',
        ('/out:"{0}"' -f $dll), ('/reference:"{0}"' -f $Reference))
    if ($name -notin $core) {
        foreach ($dependency in $core) { $flags += '/reference:"{0}\{1}.dll"' -f $check,$dependency }
    }
    $shim = if ($name -eq 'Next.Runtime') { $portable } else { $polyfills }
    $flags += '"{0}"' -f $shim
    $flags += $groups[$name] | Sort-Object | ForEach-Object { '"{0}"' -f $_ }
    [IO.File]::WriteAllLines($rsp, [string[]]$flags, $utf)
    & $Compiler /noconfig "@$rsp" | Out-Host
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $dll -PathType Leaf)) {
        throw "NEXT_PORTABLE isolated compile failed for $name ($LASTEXITCODE). See $rsp"
    }
}
$summary = "NEXT_PORTABLE sources=$($seen.Count) families=$($groups.Count - 3)"
[IO.File]::WriteAllText((Join-Path $check 'COMPLETE'), $summary, $utf)
Write-Host $summary
