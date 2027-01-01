param()
# Pure R36 decision replay in a fresh PowerShell process. No game, UI or native hooks.
$ErrorActionPreference = 'Stop'
$assembly = 'E:\FuXuanReleases\R36-9218b469\DesktopPet_Data\Managed\Assembly-CSharp.dll'
if (-not (Test-Path -LiteralPath $assembly -PathType Leaf)) {
    $assembly = Join-Path $env:LOCALAPPDATA 'Programs\FuXuanDaily\R36-9218b469\DesktopPet_Data\Managed\Assembly-CSharp.dll'
}
$lib = [Reflection.Assembly]::LoadFrom($assembly)
$mvid = $lib.ManifestModule.ModuleVersionId.ToString('N')
if ($mvid -ne '213986821f984e10a781b91e043149df') { throw 'Requires original R36 daily assembly.' }
$workspace = $lib.GetType('FuXuanPet.Core.M4.R32Workspace')
$sampleType = $workspace.GetNestedType('Sample')
$layout = [Activator]::CreateInstance($workspace.GetNestedType('Layout'))
$layout.Width = 2560
$layout.Height = 1600
$layout.Top = 1234
$layout.Bottom = 1528
$layout.Center = 1400
$layout.HalfWidth = 68
$layout.MinCenter = 120
$layout.MaxCenter = 2440
$layout.PixelsPerMetre = 200
function Measure-WorkspaceOffer([string]$Label, [bool]$Caret, [int]$Pointer, [int]$Age,
        [bool]$Ready, [int]$Keys, [bool]$Fresh, [bool]$Flow, [int]$Unlock = 0) {
    $policy = $lib.GetType('FuXuanPet.Core.M4.WorkspaceProviders')::Verified()
    $x = if ($Caret) {1400/2560} else {-1}
    $y = if ($Caret) {1470/1600} else {-1}
    $count = $typing = 0
    $first = $null
    $px = 0
    for ($i=0; $i -lt 16; $i++) {
        $b = $Ready -or ($Unlock -gt 0 -and $i -ge $Unlock)
        $s = $sampleType::new($Pointer/2560,1470/1600,$Age+250*$i,$Keys,0,$Flow,$x,$y,$Fresh)
        if ($s.Typing) { $typing++ }
        $d = $policy.Evaluate(1+$i*.25,1,$s,$layout,$true,$b,0,0,$true)
        if ($d.RequestPixels -ne 0) {
            $first = $i*.25
            $px = $d.RequestPixels
            break # Measure the first offer only. No invented motor response.
        }
        $count++
    }
    [pscustomobject]@{scenario=$Label; caret=$Caret; pointer=$Pointer; still_ms=$Age; keys=$Keys;
        flow=$Flow; fresh=$Fresh; ready=$Ready; unlock_tick=$Unlock; ticks_without_offer=$count;
        typing_samples=$typing; first_offer_s=$first; pixels=$px}
}
$cases = @(
    Measure-WorkspaceOffer 'caret_pointer_elsewhere' $true 500 16000 $true 4 $true $true
    Measure-WorkspaceOffer 'no_caret_pointer_elsewhere' $false 500 1000 $true 4 $true $true
    Measure-WorkspaceOffer 'no_caret_pointer_on_actor' $false 1400 1000 $true 4 $true $true
    Measure-WorkspaceOffer 'no_caret_pointer_12s' $false 1400 12000 $true 4 $true $true
    Measure-WorkspaceOffer 'no_caret_pointer_stale' $false 1400 16000 $true 4 $true $true
    Measure-WorkspaceOffer 'no_caret_no_flow' $false 1400 1000 $true 4 $true $false
    Measure-WorkspaceOffer 'blocked_body' $true 500 16000 $false 4 $true $true
    Measure-WorkspaceOffer 'body_free_after_two_seconds' $true 500 16000 $false 4 $true $true 8
    Measure-WorkspaceOffer 'single_input' $true 500 16000 $true 1 $true $false
    Measure-WorkspaceOffer 'no_fresh_sample' $true 500 16000 $true 4 $false $true
)
[pscustomobject]@{mvid=$mvid; rate_hz=4; simulated_layout=$layout; cases=$cases} | ConvertTo-Json -Depth 5
