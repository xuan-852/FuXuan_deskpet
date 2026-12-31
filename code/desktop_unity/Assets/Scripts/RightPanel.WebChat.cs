using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

/// <summary>Only the bundled host can be opened. No URL, credentials or debugger options in argv.</summary>
public static class WebChatLaunch
{
    public const int DailyPort = 19876;

    // The profile has already been canonicalized and checked for junctions by DailyMotion.
    public static int ResolvePort(bool daily, bool test, bool inbox, string profile, string testUrl)
    {
        if (!daily || test != inbox || string.IsNullOrWhiteSpace(profile)) return 0;
        bool isolated = profile.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase);
        if (test != isolated) return 0;
        if (!test) return string.IsNullOrEmpty(testUrl) ? DailyPort : 0;
        const string local = "http://127.0.0.1:";
        if (testUrl == null || !testUrl.StartsWith(local, StringComparison.Ordinal)) return 0;
        string portText = testUrl.Substring(local.Length);
        if (portText.EndsWith("/", StringComparison.Ordinal)) portText = portText.Substring(0, portText.Length - 1);
        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port < 1024 || port > 65535 || port == DailyPort ||
            port.ToString(CultureInfo.InvariantCulture) != portText) return 0;
        return port;
    }

    public static ProcessStartInfo Settings(string playerDir, int port, string profile, string token,
        bool welcome = false)
    {
        if (port <= 0 || port > 65535 || string.IsNullOrWhiteSpace(token) ||
            string.IsNullOrWhiteSpace(profile)) throw new ArgumentException("Missing WebView2 launch settings");
        string dir = Path.Combine(playerDir, "Chat");
        var info = new ProcessStartInfo(Path.Combine(dir, "FuXuan.WebView.exe"),
            port.ToString(CultureInfo.InvariantCulture) + (welcome ? " 940 660 auto welcome" : " 940 660 auto chat"))
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        var env = info.EnvironmentVariables;
        env.Clear();
        foreach (string key in new[] { "SystemRoot", "windir", "USERPROFILE", "LOCALAPPDATA", "APPDATA",
            "ProgramData", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "TEMP", "TMP" })
        {
            string value = Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrEmpty(value)) env[key] = value;
        }
        env["PATH"] = Environment.SystemDirectory;
        env["FU_XUAN_DATA"] = profile;
        // The bundled host still requires a capable Bridge and native confirmation.
        if (Environment.GetEnvironmentVariable("FX_R45_PROJECTS") == "1")
            env["FX_R45_PROJECTS"] = "1";
        env["BRIDGE_TOKEN"] = token;
        using (var player = Process.GetCurrentProcess())
            env["FU_XUAN_PLAYER_PID"] = player.Id.ToString(CultureInfo.InvariantCulture);
        return info;
    }
}

public partial class RightPanel
{
    private Task<Process> _webChatStart;
    private Process _webChat;
    private IntPtr _webChatWindow;
    private float _webChatNextCheck;
    private float _webChatDeadline;
    // The form can disappear a poll before the host process exits.
    private float _webChatWindowLostAt = -1f;
    private bool _webChatClosing;

    private delegate bool WebWindowVisitor(IntPtr handle, IntPtr context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WebWindowVisitor visitor, IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr handle, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr handle, StringBuilder text, int max);

    private static bool OwnsWebWindow(Process child, IntPtr handle)
    {
        return handle != IntPtr.Zero && GetWindowThreadProcessId(handle, out uint pid) != 0 &&
            pid == (uint)child.Id;
    }

    // Mono's MainWindowHandle may be zero. Never minimize or close an unrelated window by title.
    private static IntPtr FindWebWindow(Process child)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!OwnsWebWindow(child, hwnd) || !IsWindowVisible(hwnd)) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private void HandleChatHotkey(bool f2)
    {
        if (f2 && DailyMotion.Enabled && !ChatManager.IsTestMode)
            ToggleWebChat(false);
        else
            ToggleHotkeyPanel();
    }

    private void ToggleWebChat(bool fromInbox, bool welcome = false)
    {
        if (welcome && (!fromInbox || !DailyMotion.ArrivalReview || !ChatManager.IsTestMode)) return;
        if (_webChatStart != null || _webChatClosing) return;
        string profile = DataPathConfig.DataRoot;
        int port = WebChatLaunch.ResolvePort(DailyMotion.Enabled, ChatManager.IsTestMode, fromInbox,
            profile, Environment.GetEnvironmentVariable("FU_XUAN_PHASE2_TEST_URL"));
        if (port == 0)
        {
            Debug.Log("[WebChat] denied: mismatched account or endpoint");
            if (!fromInbox) ToggleHotkeyPanel();
            return;
        }
        try
        {
            if (_webChat != null && _webChat.HasExited) ReleaseWebChat();
            if (_webChat != null)
            {
                if (!OwnsWebWindow(_webChat, _webChatWindow)) return;
                bool restore = IsIconic(_webChatWindow);
                if (!ShowWindowAsync(_webChatWindow, restore ? 9 : 6)) return;
                if (restore) SetForegroundWindow(_webChatWindow);
                Debug.Log(restore ? "[WebChat] restored" : "[WebChat] minimized");
                return;
            }

            // Test mode may never borrow credentials from the signed-in Windows account.
            string token = fromInbox ? Environment.GetEnvironmentVariable("BRIDGE_TOKEN")
                                     : OpenClawBridge.ConfiguredBridgeToken;
            if (string.IsNullOrWhiteSpace(token) || !OpenClawBridge.TryGetPhase2Connection(out _))
            {
                WebChatFallback();
                return;
            }
            var info = WebChatLaunch.Settings(GetRunDirectory(), port, profile, token, welcome);
#if UNITY_EDITOR || FX_DAILY
            if (FxRuntime.ProjectPanel46) info.EnvironmentVariables["FX_R45_PROJECTS"] = "1";
#endif
            _webChatStart = Task.Run(() =>
            {
                foreach (string file in new[] { "FuXuan.WebView.exe", "Microsoft.Web.WebView2.Core.dll",
                    "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll" })
                    if (!File.Exists(Path.Combine(info.WorkingDirectory, file))) throw new FileNotFoundException();
                return Process.Start(info) ?? throw new InvalidOperationException();
            });
            _webChatNextCheck = 0;
            Debug.Log("[WebChat] opening bundled host");
        }
        catch (Exception) { WebChatFallback(); }
    }

    private void PollWebChat()
    {
        if (_webChatStart == null && _webChat == null) return;
        float now = Time.realtimeSinceStartup;
        if (now < _webChatNextCheck) return;
        try
        {
            if (_webChatStart != null)
            {
                if (!_webChatStart.IsCompleted) return;
                var started = _webChatStart;
                _webChatStart = null;
                _webChat = started.GetAwaiter().GetResult();
                _webChatDeadline = now + 30f;
            }
            _webChatNextCheck = now + (_webChatWindow == IntPtr.Zero ? .15f : 1f);
            if (_webChat.HasExited)
            {
                bool failed = !_webChatClosing && _webChatWindow == IntPtr.Zero
                    && (_webChatWindowLostAt < 0f || _webChat.ExitCode != 0);
                ReleaseWebChat();
                if (failed) WebChatFallback();
                return;
            }
            if (_webChatClosing) return;
            if (!OwnsWebWindow(_webChat, _webChatWindow))
            {
                bool hadWindow = _webChatWindow != IntPtr.Zero;
                _webChatWindow = FindWebWindow(_webChat);
                if (_webChatWindow == IntPtr.Zero)
                {
                    if (hadWindow) _webChatWindowLostAt = now;
                    // After startup, give a closing host one normal poll interval
                    // to report its exit status. Never extend the cold-start limit.
                    if (now > _webChatDeadline && (_webChatWindowLostAt < 0f || now - _webChatWindowLostAt >= 1f))
                        WebChatFallback();
                    return;
                }
                _webChatWindowLostAt = -1f;
                Debug.Log("[WebChat] host window visible");
            }
            // The independent host reports initialization/navigation failure via its native fallback.
            if (now <= _webChatDeadline)
            {
                var title = new StringBuilder(64);
                GetWindowTextW(_webChatWindow, title, title.Capacity);
                if (title.ToString() == "符玄 · 对话窗暂不可用") WebChatFallback();
            }
        }
        catch (Exception) { WebChatFallback(); }
    }

    private void WebChatFallback()
    {
        if (_webChat != null)
        {
            _webChatClosing = true;
            RequestWebChatClose(_webChat);
        }
        Debug.Log("[WebChat] native chat unavailable, using classic window");
        if (!_isOpen && !_externalMode) ToggleHotkeyPanel();
    }

    private static void RequestWebChatClose(Process child)
    {
        try
        {
            if (child.HasExited) return;
            IntPtr hwnd = FindWebWindow(child);
            if (hwnd != IntPtr.Zero) PostMessageW(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception) { /* The host may already be exiting. */ }
    }

    private void ReleaseWebChat()
    {
        _webChat?.Dispose();
        _webChat = null;
        _webChatWindow = IntPtr.Zero;
        _webChatWindowLostAt = -1f;
        _webChatClosing = false;
    }

    private void CloseWebChat()
    {
        if (_webChatStart != null)
        {
            _webChatStart.ContinueWith(task =>
            {
                if (task.Status != TaskStatus.RanToCompletion) { _ = task.Exception; return; }
                using (var child = task.Result) RequestWebChatClose(child);
            }, TaskScheduler.Default);
            _webChatStart = null;
        }
        if (_webChat != null) RequestWebChatClose(_webChat);
        ReleaseWebChat();
    }
}
