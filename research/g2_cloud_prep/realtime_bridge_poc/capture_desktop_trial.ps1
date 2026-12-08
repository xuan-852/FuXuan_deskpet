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
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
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
$work = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$form.Bounds = [Drawing.Rectangle]::new(($work.Right - 1012), ($work.Bottom - 796), 968, 728)
$form.Show()
[Windows.Forms.Application]::DoEvents()
$argsList = @('-force-d3d11','-screen-fullscreen','0','-logFile',("`"{0}`"" -f (Join-Path $Evidence 'player.log')),
    '--desktop','--desktop-test','--tuned','--backend-python',("`"$Python`""),'--backend-script',("`"$Publisher`""),
    '--backend-policy',("`"$Policy`""),'--out-json',("`"{0}`"" -f (Join-Path $Evidence 'player.json')),
    '--duration-s','44','--evidence',("`"$Evidence`""),'--capture-times','2,12.12,13.45,16.55,20.2,26.12,27.55,29.05')
$proc = Start-Process -FilePath $Player -ArgumentList $argsList -PassThru
$receipts = @()
$deadline = [DateTime]::UtcNow.AddSeconds(65)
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
            if ($saved) { $bitmap.Save((Join-Path $Evidence "desktop_$i.png"),[Drawing.Imaging.ImageFormat]::Png) }
            $receipts += [pscustomobject]@{ fixture_corners = $corners; model_samples = $modelPixels; captured = $saved; frame = $i }
        } finally { $bitmap.Dispose() }
    }
    while (!$proc.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 50
    }
    $receipts | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $Evidence 'compositor.json') -Encoding UTF8
    if (!$proc.HasExited -or $proc.ExitCode -ne 0) { throw 'Desktop Player did not complete the trial' }
} finally {
    if (!$proc.HasExited) { $proc.Kill() }
    $proc.Dispose()
    $form.Dispose()
}
