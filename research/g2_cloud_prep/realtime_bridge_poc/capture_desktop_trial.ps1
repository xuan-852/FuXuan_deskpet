param(
    [Parameter(Mandatory)][string] $Player,
    [Parameter(Mandatory)][string] $Python,
    [Parameter(Mandatory)][string] $Publisher,
    [Parameter(Mandatory)][string] $Policy,
    [Parameter(Mandatory)][string] $Evidence
)
$ErrorActionPreference = 'Stop'
[Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
public static class DesktopTrialDpi {
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] public static extern System.IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,System.UIntPtr extra);
    [DllImport("user32.dll")] private static extern System.IntPtr GetDC(System.IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(System.IntPtr window,System.IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(System.IntPtr output,int x,int y,
        int width,int height,System.IntPtr input,int sx,int sy,uint op);
    public static bool Capture(System.IntPtr output,int x,int y,int width,int height) {
        var screen=GetDC(System.IntPtr.Zero);
        if (screen==System.IntPtr.Zero) return false;
        try { return BitBlt(output,0,0,width,height,screen,x,y,0x40cc0020); }
        finally { ReleaseDC(System.IntPtr.Zero,screen); }
    }
}
'@
[void][DesktopTrialDpi]::SetProcessDPIAware()
$paint = [Drawing.Color]::FromArgb(24, 64, 89)
$form = New-Object Windows.Forms.Form
$form.Text = 'FuXuan transparency test backdrop'
$form.StartPosition = 'Manual'
$form.FormBorderStyle = 'None'
$form.ShowInTaskbar = $false
$form.BackColor = $paint
$script:downs=0; $script:ups=0; $script:dragMax=0; $script:downX=0; $script:held=$false
$form.Add_MouseDown({param($sender,$eventArgs) $script:downs++; $script:downX=$eventArgs.X; $script:held=$true})
$form.Add_MouseUp({$script:ups++; $script:held=$false})
$form.Add_MouseMove({param($sender,$eventArgs) if($script:held){
    $script:dragMax=[Math]::Max($script:dragMax,[Math]::Abs($eventArgs.X-$script:downX))}})
$work = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$form.Bounds = [Drawing.Rectangle]::new(($work.Right - 1012), ($work.Bottom - 796), 968, 728)
$form.Show()
[Windows.Forms.Application]::DoEvents()
$argsList = @('-force-d3d11','-screen-fullscreen','0','-logFile',("`"{0}`"" -f (Join-Path $Evidence 'player.log')),
    '--desktop','--desktop-test','--tuned','--taskbar-edge','--backend-python',("`"$Python`""),'--backend-script',("`"$Publisher`""),
    '--backend-policy',("`"$Policy`""),'--out-json',("`"{0}`"" -f (Join-Path $Evidence 'player.json')),
    '--duration-s','44','--evidence',("`"$Evidence`""),'--capture-times','2,12.12,13.45,16.55,20.2,26.12,27.55,29.05')
$proc = Start-Process -FilePath $Player -ArgumentList $argsList -PassThru
$receipts = @()
$deadline = [DateTime]::UtcNow.AddSeconds(65)
function Invoke-Pump([int]$milliseconds) {
    $until=[DateTime]::UtcNow.AddMilliseconds($milliseconds)
    while([DateTime]::UtcNow -lt $until) {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 8
    }
}
function Test-NativeInput($rect,$height,$width,[IntPtr]$receiver,[IntPtr]$overlay) {
    $old=[DesktopTrialDpi+Point]::new()
    [void][DesktopTrialDpi]::GetCursorPos([ref]$old)
    $x=$rect.left+[int]($width*.50); $y=$rect.top+[int]($height*.40)
    $glassX=$rect.left+[int]($width*.15)
    $delta=96
    $candidate=[DesktopTrialDpi+Point]::new()
    $candidate.X=$x; $candidate.Y=$y
    foreach($probeX in @($x,$glassX)) {
        $candidate.X=$probeX
        $h=[DesktopTrialDpi]::WindowFromPoint($candidate)
        if ($h -ne $receiver -and $h -ne $overlay) {throw 'Input fixture is occluded'}
    }
    $buttonDown=$false
    try {
        [void][DesktopTrialDpi]::SetCursorPos($glassX,$y)
        Invoke-Pump 70
        [DesktopTrialDpi]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
        $buttonDown=$true
        Invoke-Pump 40
        [DesktopTrialDpi]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
        $buttonDown=$false
        Invoke-Pump 55
        $glassClick=$script:downs -eq 1 -and $script:ups -eq 1
        [void][DesktopTrialDpi]::SetCursorPos($x,$y)
        Invoke-Pump 40
        [DesktopTrialDpi]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
        $buttonDown=$true
        Invoke-Pump 40
        for ($i=1; $i -le 6; $i++) {
            [void][DesktopTrialDpi]::SetCursorPos(($x+16*$i),$y)
            Invoke-Pump 14
        }
        [DesktopTrialDpi]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
        $buttonDown=$false
        Invoke-Pump 65
    } finally {
        if($buttonDown){[DesktopTrialDpi]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
        [void][DesktopTrialDpi]::SetCursorPos($old.X,$old.Y)
    }
    return [pscustomobject]@{down=$script:downs; up=$script:ups; drag_max_px=$script:dragMax;
        requested_drag_px=$delta; transparent_click=$glassClick}
}
function Read-AnchorPlacement([string]$file,[int]$targetX,[int]$targetY) {
    $until=[DateTime]::UtcNow.AddSeconds(4)
    while([DateTime]::UtcNow -lt $until) {
        Invoke-Pump 60
        if(Test-Path -LiteralPath $file) {
            try {$pose=Get-Content -LiteralPath $file -Raw | ConvertFrom-Json} catch {continue}
            if($pose.window_anchor -and $pose.anchor.left -eq $targetX -and $pose.anchor.top -eq $targetY) {
                return $pose
            }
        }
    }
    throw "Window anchor did not follow ($targetX,$targetY)"
}
function Test-WindowAnchor {
    $folder=Join-Path $Evidence 'window_anchor'
    [void](New-Item -ItemType Directory -Path $folder)
    $screens=[Windows.Forms.Screen]::AllScreens
    $work=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $form.Bounds=[Drawing.Rectangle]::new(($work.Right-1010),($work.Bottom-232),840,112)
    Invoke-Pump 150
    $anchorArgs=@('-force-d3d11','-screen-fullscreen','0','-logFile',("`"{0}`"" -f (Join-Path $folder 'player.log')),
        '--desktop','--tuned','--anchor-hwnd',$form.Handle.ToInt64().ToString(),
        '--backend-python',("`"$Python`""),'--backend-script',("`"$Publisher`""),
        '--backend-policy',("`"$Policy`""),'--out-json',("`"{0}`"" -f (Join-Path $folder 'player.json')),
        '--duration-s','11','--evidence',("`"$folder`""),'--capture-times','60')
    $test=Start-Process -FilePath $Player -ArgumentList $anchorArgs -PassThru
    try {
        $file=Join-Path $folder 'placement.json'
        $a=Read-AnchorPlacement $file $form.Left $form.Top
        $form.Left-=132
        $b=Read-AnchorPlacement $file $form.Left $form.Top
        $c=$null
        if($screens.Length -gt 1) {
            $other=@($screens | Where-Object {!$_.Primary})[0].WorkingArea
            $form.Bounds=[Drawing.Rectangle]::new(($other.Right-900),($other.Bottom-232),800,112)
            $c=Read-AnchorPlacement $file $form.Left $form.Top
        }
        $multi=$null
        if($null -ne $c) {
            $multi=$c.monitor.left -ne $a.monitor.left -or $c.monitor.top -ne $a.monitor.top
            $multi=$multi -and $c.window.left -ge $c.work.left -and $c.window.right -le $c.work.right
        }
        $moved=$b.window.left-$a.window.left
        $result=[pscustomobject]@{display_count=$screens.Length; window_edge_ok=(
            $a.window.bottom -eq $a.anchor.top -and $b.window.bottom -eq $b.anchor.top -and $moved -eq -132)
            movement_px=$moved; first=$a; moved=$b; second_monitor=$c; physical_monitor_switch=$multi}
        $result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $Evidence 'native-placement.json') -Encoding UTF8
        if(!$test.WaitForExit(20000) -or $test.ExitCode -ne 0){throw 'Window placement Player did not exit cleanly'}
    } finally {
        if(!$test.HasExited){$test.Kill()}
        $test.Dispose()
    }
}
try {
    $key = [Drawing.Color]::FromArgb(1, 2, 3)
    for ($i = 0; $i -lt 8; $i++) {
        $marker = Join-Path $Evidence "render_$i.png"
        while (!(Test-Path -LiteralPath $marker) -and !$proc.HasExited -and [DateTime]::UtcNow -lt $deadline) {
            [Windows.Forms.Application]::DoEvents()
            Start-Sleep -Milliseconds 40
        }
        if (!(Test-Path -LiteralPath $marker) -or $proc.HasExited) { break }
        $rect = Get-Content -LiteralPath (Join-Path $Evidence 'window.json') -Raw | ConvertFrom-Json
        $width = $rect.right - $rect.left
        $height = $rect.bottom - $rect.top
        if($i -eq 0){
            $form.Bounds=[Drawing.Rectangle]::new(($rect.left-4),($rect.top-4),($width+8),($height+8))
            Invoke-Pump 120
        }
        $bitmap = [Drawing.Bitmap]::new($width, $height)
        try {
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            try {
                $hdc=$graphics.GetHdc()
                try {
                    if (![DesktopTrialDpi]::Capture($hdc,$rect.left,$rect.top,$width,$height)) {
                        throw 'BitBlt failed'
                    }
                } finally { $graphics.ReleaseHdc($hdc) }
            } finally { $graphics.Dispose() }
            $sample = @($bitmap.GetPixel(12,12), $bitmap.GetPixel(($width-13),12),
                        $bitmap.GetPixel(12,($height-13)), $bitmap.GetPixel(($width-13),($height-13)))
            $corners = @($sample | Where-Object { $_.ToArgb() -eq $paint.ToArgb() }).Count
            $modelPixels = 0
            for ($y=[int]($height*.18); $y -lt [int]($height*.84); $y+=10) {
                for ($x=[int]($width*.36); $x -lt [int]($width*.64); $x+=10) {
                    $color = $bitmap.GetPixel($x,$y)
                    if ($color.ToArgb() -ne $paint.ToArgb() -and $color.ToArgb() -ne $key.ToArgb()) {
                        $modelPixels++
                    }
                }
            }
            $saved = $corners -eq 4 -and $modelPixels -gt 20
            $modelHit=$bitmap.GetPixel([int]($width*.50),[int]($height*.40)).ToArgb() -ne $paint.ToArgb()
            $visualGap=$height
            for($row=$height-1; $row -ge [int]($height*.72); $row--){
                $occupied=0
                for($column=[int]($width*.41); $column -lt [int]($width*.59); $column+=3){
                    $pixel=$bitmap.GetPixel($column,$row).ToArgb()
                    if($pixel -ne $paint.ToArgb() -and $pixel -ne $key.ToArgb()){$occupied++}
                }
                if($occupied -ge 3){$visualGap=$height-1-$row;break}
            }
            if ($saved) { $bitmap.Save((Join-Path $Evidence "desktop_$i.png"),[Drawing.Imaging.ImageFormat]::Png) }
            $receipts += [pscustomobject]@{ fixture_corners=$corners; model_samples=$modelPixels;
                captured=$saved; frame=$i; visual_bottom_gap_px=$visualGap }
        } finally { $bitmap.Dispose() }
        if($i -eq 0){
            if(!$saved -or !$modelHit) {throw 'Known native backdrop or opaque model sample was not visible'}
            $proc.Refresh()
            $inputReceipt=Test-NativeInput $rect $height $width $form.Handle $proc.MainWindowHandle
            $inputReceipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Evidence 'native-input.json') -Encoding UTF8
        }
    }
    while (!$proc.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 50
    }
    $receipts | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $Evidence 'compositor.json') -Encoding UTF8
    if (!$proc.HasExited -or $proc.ExitCode -ne 0) { throw 'Desktop Player did not complete the trial' }
    Test-WindowAnchor
} finally {
    if (!$proc.HasExited) { $proc.Kill() }
    $proc.Dispose()
    $form.Dispose()
}
