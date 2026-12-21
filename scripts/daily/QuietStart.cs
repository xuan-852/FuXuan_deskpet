// Windows desktop entry. The engine restores its last window before managed
// callbacks and even overrides SW_HIDE. Let it create an embedded Player at
// full resolution under a never-shown parent until WindowOverlay takes over.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class QuietStart : NativeWindow
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, int command);

    [STAThread]
    static int Main()
    {
        SetProcessDPIAware();
        var host = new QuietStart();
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        // Forward the original argument tail verbatim, including quoted paths.
        string line = Environment.CommandLine;
        int end = line.StartsWith("\"") ? line.IndexOf('"', 1) : line.IndexOfAny(new[] {' ', '\t'});
        string tail = end < 0 ? "" : line.Substring(end + 1);
        try
        {
            host.CreateHandle(new CreateParams {
                Style = unchecked((int)0x80000000), ExStyle = 0x08000080,
                Width = GetSystemMetrics(0) - 3, Height = GetSystemMetrics(1)
            });
            string handle = host.Handle.ToInt64().ToString();
            var info = new ProcessStartInfo(Path.Combine(dir, "DesktopPet.exe"),
                "-parentHWND " + handle + " -popupwindow " + tail) {
                WorkingDirectory = dir, UseShellExecute = false
            };
            info.EnvironmentVariables["FX_BOOT_PARENT"] = handle;
            using (Process player = Process.Start(info))
            using (var timer = new Timer { Interval = 50 })
            {
                // Keep pumping while the engine owns a child window. Destroying
                // its parent too soon would destroy the render surface as well.
                bool attached = false;
                timer.Tick += delegate {
                    bool child = GetWindow(host.Handle, 5 /* GW_CHILD */) != IntPtr.Zero;
                    if (player.HasExited || (attached && !child)) Application.ExitThread();
                    attached |= child;
                };
                timer.Start();
                Application.Run();
                return player.HasExited ? player.ExitCode : 0;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "符玄启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally { host.DestroyHandle(); }
    }
}
