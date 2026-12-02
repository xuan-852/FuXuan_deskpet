<#
.SYNOPSIS
    Launch Fu Xuan's System 2 WebView2/Edge Light-Glass Frontend as a clean standalone desktop app window.
#>
param(
    [string]$Theme = "",
    [string]$View = "chat",
    [int]$Width = 940,
    [int]$Height = 660
)

$ErrorActionPreference = "Stop"
$indexPath = (Resolve-Path (Join-Path $PSScriptRoot "index.html")).Path
$uri = ([System.Uri]$indexPath).AbsoluteUri
$query = @()
if (-not [string]::IsNullOrWhiteSpace($Theme)) { $query += "theme=$Theme" }
if (-not [string]::IsNullOrWhiteSpace($View)) { $query += "view=$View" }
if ($query.Count -gt 0) { $uri += "?" + ($query -join "&") }

$edgeCandidates = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "${env:ProgramFiles}\Microsoft\Edge\Application\msedge.exe"
)
$edge = $edgeCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) {
    throw "Microsoft Edge / WebView2 runtime not found."
}

$profileDir = Join-Path $env:LOCALAPPDATA "FuXuan\WebView2Profile"
New-Item -ItemType Directory -Path $profileDir -Force | Out-Null

Start-Process -FilePath $edge -ArgumentList @(
    "--app=$uri",
    "--window-size=$Width,$Height",
    "--user-data-dir=$profileDir",
    "--disable-features=msEdgeSidebarV2"
)
Write-Host "[OK] Launched Fu Xuan Light-Glass Frontend -> $uri"
