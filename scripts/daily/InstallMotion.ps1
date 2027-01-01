#requires -Version 5.1
# Reuse the verified Windows inference distribution only. Never run trial code.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Destination,
    [switch]$VerifiedRuntime
)
$ErrorActionPreference = 'Stop'

function Get-LocalMotionPath([string]$Raw) {
    $p = $Raw.Replace('/','\').TrimEnd('\')
    if ($p -notmatch '\A[A-Za-z]:\\' -or $p.Substring(3) -match '[:*?"<>|]|[. ](\\|\z)' -or
        $p -match '\A(?:E:\\(?:_FuXuan_Archive|codex-formal-l2\\FuXuan-MjWarp-Base)|D:\\DesktopPetData)(\\|\z)' -or
        [IO.Path]::GetFullPath($p) -cne $p) { throw 'Expected a canonical local absolute path.' }
    $drive = [IO.DriveInfo]::new($p.Substring(0,3))
    if ($drive.DriveType.ToString() -notin 'Fixed','Removable' -or
        $drive.DriveFormat -notin 'NTFS','ReFS') { throw 'Local NTFS or ReFS required.' }
    return $p
}

function Assert-MotionNode([string]$Path, [bool]$Directory) {
    $flags = [IO.File]::GetAttributes($Path)
    if (($flags -band [IO.FileAttributes]::ReparsePoint) -or
        [bool]($flags -band [IO.FileAttributes]::Directory) -ne $Directory) {
        throw "Unexpected file type or redirected path $Path"
    }
}

function Assert-MotionTree([string]$Path) {
    for ($d = [IO.DirectoryInfo]::new($Path); $null -ne $d; $d = $d.Parent) {
        Assert-MotionNode $d.FullName $true
    }
}

function Get-MotionHash([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
    finally { $stream.Dispose() }
}

# The relative names and their hashes are pinned as a set, independent of
# the old Player, review scripts, manifest line endings and source directory.
function Assert-MotionIndex([hashtable]$Pins, [string]$Expected) {
    [string[]]$names = @($Pins.Keys)
    [Array]::Sort($names,[StringComparer]::Ordinal)
    $index = [Text.StringBuilder]::new()
    foreach ($name in $names) {
        [void]$index.Append($Pins[$name]).Append('  ').Append($name).Append([char]10)
    }
    $actual = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($index.ToString()))).Replace('-','')
    if ($actual -cne $Expected) { throw 'Missing or untrusted motion distribution.' }
}

$src = Get-LocalMotionPath $Source
$dst = Get-LocalMotionPath $Destination
$worker = Get-LocalMotionPath ([IO.Path]::Combine([IO.Path]::GetDirectoryName($PSScriptRoot),'motion'))
$parent = [IO.Path]::GetDirectoryName($dst)
if ([IO.Path]::GetFileName($dst) -cne 'Motion' -or $dst.StartsWith($src+'\',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'A new Motion folder outside the source package is required.'
}
Assert-MotionTree $src
if ($VerifiedRuntime) { $worker = Get-LocalMotionPath "$src\worker" }
Assert-MotionTree $worker
Assert-MotionTree $parent
if ([IO.Directory]::GetFileSystemEntries($parent,'Motion').Length -ne 0) { throw 'Destination already exists.' }

$sha = [Security.Cryptography.SHA256]::Create()
try {
    $pins = @{}
    $scripts = @{}
    $required = '742A0198B1B8D79001A645203620AE0E6F1DA9FBC632249DE14ABAD1994F5B8B'
    if (!$VerifiedRuntime) {
        $index = [IO.Path]::Combine([IO.Path]::GetDirectoryName($src),'files.sha256')
        Assert-MotionNode $index $false
        foreach ($line in [IO.File]::ReadLines($index,[Text.Encoding]::UTF8)) {
            if ($line -match '\A([0-9a-f]{64})  ((?:bundle|sample|deps|python)\\.+)\z') {
                $pins.Add($Matches[2],$Matches[1].ToUpperInvariant())
            }
        }
        Assert-MotionIndex $pins $required
    }
    $files = @{}
    foreach ($file in [IO.Directory]::GetFileSystemEntries($worker)) {
        Assert-MotionNode $file $false
        $rel = 'worker\' + [IO.Path]::GetFileName($file)
        $scripts.Add($rel,(Get-MotionHash $file))
        $files.Add($rel,$file)
    }
    Assert-MotionIndex $scripts '09ED576E58E0C929790C0083E78FB8D3DC0D8FB3989838233476A2C8F34E6D5B'

    # Verify the complete allowlist before creating any output directory.
    $todo = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    foreach ($name in 'bundle','sample','deps','python') {
        Assert-MotionNode "$src\$name" $true
        $todo.Push([IO.DirectoryInfo]::new("$src\$name"))
    }
    while ($todo.Count) {
        foreach ($entry in $todo.Pop().GetFileSystemInfos()) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Redirected entry $entry" }
            if ($entry -is [IO.DirectoryInfo]) { $todo.Push($entry); continue }
            $rel = $entry.FullName.Substring($src.Length + 1)
            $digest = Get-MotionHash $entry.FullName
            if ($VerifiedRuntime) { $pins.Add($rel,$digest) }
            if (!$pins.ContainsKey($rel) -or $digest -cne $pins[$rel]) {
                throw "Unknown or changed component $rel"
            }
            $files.Add($rel,$entry.FullName)
        }
    }
    # Installed copies omit files.sha256. Bind their complete reconstructed
    # tree to the SAME pinned digest before any output is created. Worker
    # files must match the separate production index, never research probes.
    Assert-MotionIndex $pins $required
    $pins += $scripts
    if ($files.Count -ne $pins.Count) { throw 'Motion installation is incomplete.' }

    [void](New-Item -ItemType Directory -Path $dst -ErrorAction Stop)
    Assert-MotionTree $dst
    $folders = @{}
    foreach ($rel in $files.Keys) {
        $target = "$dst\$rel"
        $directory = [IO.Path]::GetDirectoryName($target)
        if (!$folders.ContainsKey($directory)) {
            [void][IO.Directory]::CreateDirectory($directory)
            Assert-MotionTree $directory
            $folders[$directory] = $true
        }
        [IO.File]::Copy($files[$rel],$target,$false)
        if ((Get-MotionHash $target) -cne $pins[$rel]) { throw "Copy mismatch $rel" }
    }
    Write-Host "Motion installed and verified $dst ($($files.Count) files)"
}
finally { $sha.Dispose() }
