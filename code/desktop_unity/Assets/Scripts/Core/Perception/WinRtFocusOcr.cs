using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace FuXuanPet.Core.Perception
{
    internal static class WinRtFocusOcr
    {
        // Unity's Mono runtime does not project WinRT types. In-box Windows PowerShell hosts the
        // projection on this worker. The fixed program only exchanges a bounded bitmap and text over pipes.
        private const string Script = @"
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Runtime.WindowsRuntime
[Windows.Graphics.Imaging.SoftwareBitmap,Windows.Graphics.Imaging,ContentType=WindowsRuntime] > $null
[Windows.Graphics.Imaging.BitmapPixelFormat,Windows.Graphics.Imaging,ContentType=WindowsRuntime] > $null
[Windows.Graphics.Imaging.BitmapAlphaMode,Windows.Graphics.Imaging,ContentType=WindowsRuntime] > $null
[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime] > $null
[Windows.Media.Ocr.OcrResult,Windows.Foundation,ContentType=WindowsRuntime] > $null
$reader = [IO.BinaryReader]::new([Console]::OpenStandardInput())
$w = $reader.ReadInt32(); $h = $reader.ReadInt32()
if ($w -lt 1 -or $h -lt 1 -or $w -gt 512 -or $h -gt 512) { exit 2 }
$bytes = $reader.ReadBytes($w*$h*4)
$bitmap = $null
try {
    if ($bytes.Length -ne $w*$h*4) { exit 2 }
    $bitmap = [Windows.Graphics.Imaging.SoftwareBitmap]::new(
        [Windows.Graphics.Imaging.BitmapPixelFormat]::Bgra8,$w,$h,[Windows.Graphics.Imaging.BitmapAlphaMode]::Ignore)
    $bitmap.CopyFromBuffer([System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions]::AsBuffer($bytes))
    $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
    if ($null -eq $engine) { exit 3 }
    $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() |
        Where-Object { $_.Name -eq 'AsTask' -and $_.IsGenericMethodDefinition -and $_.GetParameters().Count -eq 1 -and
            $_.GetParameters()[0].ParameterType.Name -eq ('IAsyncOperation' + [char]96 + '1') } | Select-Object -First 1
    $task = $asTask.MakeGenericMethod([Windows.Media.Ocr.OcrResult]).Invoke($null,@($engine.RecognizeAsync($bitmap)))
    if (-not $task.Wait(8000)) { exit 4 }
    $text = [string]$task.Result.Text
    if ($text.Length -gt 300) { $text = $text.Substring(0,300) }
    [Console]::Write($text)
} finally {
    if ($null -ne $bitmap) { $bitmap.Dispose() }
    [Array]::Clear($bytes, 0, $bytes.Length)
    $reader.Dispose()
}";

        // Called only off Unity's main thread. Cancellation stops the short-lived, owned helper.
        public static string Recognize(byte[] topDownBgra, int width, int height, Func<bool> isRevoked)
        {
            if (width < 1 || height < 1 || width > FocusRoiAuthorization.MaxDimension ||
                height > FocusRoiAuthorization.MaxDimension || topDownBgra?.Length != width * height * 4 || isRevoked()) return null;
            string executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(executable)) return null;
            var start = new ProcessStartInfo(executable, "-NoProfile -NonInteractive -EncodedCommand " +
                Convert.ToBase64String(Encoding.Unicode.GetBytes(Script)))
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using var process = new Process { StartInfo = start };
            Stopwatch clock = Stopwatch.StartNew();
            Task written = null;
            bool started = false;
            try
            {
                if (isRevoked() || !process.Start()) return null;
                started = true;
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                process.BeginErrorReadLine();
                written = WriteBitmap(process.StandardInput.BaseStream, topDownBgra, width, height);
                while (!process.WaitForExit(40))
                    if (clock.Elapsed.TotalSeconds >= 10 || isRevoked()) return null;
                if (isRevoked() || process.ExitCode != 0 || written.IsFaulted) return null;
                return output.Wait(250) ? FocusRoiAuthorization.CompactText(output.Result) : null;
            }
            catch (IOException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (AggregateException) { return null; }
            finally
            {
                if (started && !process.HasExited)
                {
                    try { process.Kill(); process.WaitForExit(500); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
                if (written != null)
                {
                    try { written.GetAwaiter().GetResult(); }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                }
            }
        }

        private static async Task WriteBitmap(Stream stream, byte[] pixels, int width, int height)
        {
            using (stream)
            {
                await stream.WriteAsync(BitConverter.GetBytes(width), 0, 4).ConfigureAwait(false);
                await stream.WriteAsync(BitConverter.GetBytes(height), 0, 4).ConfigureAwait(false);
                await stream.WriteAsync(pixels, 0, pixels.Length).ConfigureAwait(false);
            }
        }
    }
}
