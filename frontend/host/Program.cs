using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace FuXuan.WebView;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length != 5 || !int.TryParse(args[0], out int port) || port < 1 || port > 65535 ||
            !int.TryParse(args[1], out int width) || !int.TryParse(args[2], out int height))
            return;

        string? token = Environment.GetEnvironmentVariable("BRIDGE_TOKEN") ??
            Environment.GetEnvironmentVariable("BRIDGE_TOKEN", EnvironmentVariableTarget.User);
        if (string.IsNullOrWhiteSpace(token))
        {
            MessageBox.Show("请先配置本地 Bridge 的 BRIDGE_TOKEN，再打开对话窗。", "符玄");
            return;
        }

        // Keep the bridge credential in this host only, outside the WebView subprocess environment.
        Environment.SetEnvironmentVariable("BRIDGE_TOKEN", null);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var window = new DesktopWindow(port, width, height, args[3], args[4], token);
        string? playerId = Environment.GetEnvironmentVariable("FU_XUAN_PLAYER_PID");
        if (string.IsNullOrWhiteSpace(playerId))
        {
            Application.Run(window); // Also supports the stand-alone launcher.
            return;
        }
        if (!int.TryParse(playerId, out int pid) || pid <= 0) return;
        System.Diagnostics.Process owner;
        try { owner = System.Diagnostics.Process.GetProcessById(pid); }
        catch (ArgumentException) { return; }
        using (owner)
        using (var watch = new Timer { Interval = 2000 })
        {
            if (owner.HasExited) return;
            watch.Tick += (_, _) => { if (owner.HasExited) window.Close(); };
            watch.Start();
            Application.Run(window);
        }
    }
}

internal sealed partial class DesktopWindow : Form
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;
    private const int HTLEFT = 10;
    private const int HTRIGHT = 11;
    private const int HTTOP = 12;
    private const int HTTOPLEFT = 13;
    private const int HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15;
    private const int HTBOTTOMLEFT = 16;
    private const int HTBOTTOMRIGHT = 17;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

    private readonly WebView2 _view = new()
    {
        Dock = DockStyle.Fill,
        DefaultBackgroundColor = Color.FromArgb(14, 17, 32),
    };
    private readonly Uri _origin;
    private readonly Uri _page;
    private readonly string _token;

    internal DesktopWindow(int port, int width, int height, string theme, string view, string token)
    {
        _origin = new Uri($"http://127.0.0.1:{port}");
        _page = new Uri(_origin, "/app/?theme=" + Uri.EscapeDataString(theme) + "&view=" + Uri.EscapeDataString(view));
        _token = token;
        Text = "符玄 · 太卜司";
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Color.FromArgb(14, 17, 32);
        MinimumSize = new Size(420, 350);
        ClientSize = new Size(Math.Min(Math.Max(width, 420), 2200), Math.Min(Math.Max(height, 350), 1700));
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_view);
        Shown += async (_, _) => await InitializeBrowser();
        Resize += (_, _) =>
        {
            _view.Visible = Controls.Count == 1 && WindowState != FormWindowState.Minimized;
            NotifyWindowState();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyWindowChrome();
    }

    private void ApplyWindowChrome()
    {
        try
        {
            int preference = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        }
        catch
        {
            // Ignore on Windows builds that do not support Win11 rounded corner attribute.
        }

        try
        {
            var margins = new MARGINS { Left = 1, Right = 1, Top = 1, Bottom = 1 };
            DwmExtendFrameIntoClientArea(Handle, ref margins);
        }
        catch
        {
            // Ignore if DWM composition is unavailable.
        }
    }

    private void BeginNativeHitTest(int hitTest)
    {
        if (hitTest != HTCAPTION && WindowState != FormWindowState.Normal)
            return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)hitTest, IntPtr.Zero);
    }

    private void ToggleMaximize()
    {
        if (WindowState == FormWindowState.Maximized)
        {
            WindowState = FormWindowState.Normal;
        }
        else
        {
            var screen = Screen.FromHandle(Handle);
            var work = screen.WorkingArea;
            var bounds = screen.Bounds;
            MaximizedBounds = new Rectangle(work.X - bounds.X, work.Y - bounds.Y, work.Width, work.Height);
            WindowState = FormWindowState.Maximized;
        }
        NotifyWindowState();
    }

    private void NotifyWindowState()
    {
        try
        {
            _view.CoreWebView2?.PostWebMessageAsString(
                WindowState == FormWindowState.Maximized ? "state:maximized" : "state:normal");
        }
        catch
        {
            // Ignore during shutdown or pre-init.
        }
    }

    private bool IsLocal(Uri uri) => uri.Scheme == _origin.Scheme && uri.Host == _origin.Host && uri.Port == _origin.Port;

    private void ShowFallback(string reason, bool canReload)
    {
        if (IsDisposed || Disposing) return;
        // Never expose a browser error page or pass credentials to an external browser.
        Text = "符玄 · 对话窗暂不可用";
        Console.Error.WriteLine("[WebView2] fallback " + reason);
        _view.Visible = false;
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        panel.Controls.Add(new Label {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White,
            Text = (canReload ? "暂时连不上本地 Bridge，请在服务恢复后重试。"
                : "无法启动 WebView2，请检查运行时和数据目录的写入权限。")
                + Environment.NewLine + "仍可使用桌宠原有对话入口。"
        });
        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Top };
        if (canReload)
        {
            var retry = new Button { Text = "重新连接", AutoSize = true, UseVisualStyleBackColor = true };
            retry.Click += (_, _) =>
            {
                panel.Dispose();
                _view.Visible = true;
                Text = "符玄 · 太卜司";
                try { _view.CoreWebView2.Navigate(_page.ToString()); }
                catch (Exception ex) { ShowFallback(ex.GetType().Name, false); }
            };
            actions.Controls.Add(retry);
            AcceptButton = retry;
        }
        var close = new Button { Text = "关闭窗口", AutoSize = true, UseVisualStyleBackColor = true };
        close.Click += (_, _) => Close();
        actions.Controls.Add(close);
        CancelButton = close;
        panel.Controls.Add(actions);
        Controls.Add(panel);
        panel.BringToFront();
    }

    private async Task InitializeBrowser()
    {
        try
        {
            string dataRoot = Environment.GetEnvironmentVariable("FU_XUAN_DATA") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FuXuan", "DesktopPetData");
            string profile = Path.Combine(dataRoot, "CompanionWebView2");
            if (_origin.Port != 19876) profile += "-" + _origin.Port;
            Directory.CreateDirectory(profile);
            var creating = CoreWebView2Environment.CreateAsync(userDataFolder: profile,
                options: new CoreWebView2EnvironmentOptions("--no-proxy-server"));
            if (await Task.WhenAny(creating, Task.Delay(12000)) != creating)
                throw new TimeoutException("WebView2 environment did not initialize");
            var environment = await creating;
            if (IsDisposed || Disposing) return;
            var controller = _view.EnsureCoreWebView2Async(environment);
            if (await Task.WhenAny(controller, Task.Delay(12000)) != controller)
                throw new TimeoutException("WebView2 controller did not initialize");
            await controller;
            if (IsDisposed || Disposing) return;
            var browser = _view.CoreWebView2;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.NavigationStarting += (_, args) => args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) ||
                !IsLocal(uri) || uri.AbsolutePath != "/app/";
            browser.FrameNavigationStarting += (_, args) => args.Cancel = true;
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            browser.DownloadStarting += (_, args) => args.Cancel = true;
            browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            browser.WebResourceRequested += (_, args) =>
            {
                if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out Uri? uri) || !IsLocal(uri))
                {
                    args.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                    return;
                }
                string method = args.Request.Method;
                if (CanUseApi(uri.AbsolutePath, method))
                    args.Request.Headers.SetHeader("x-bridge-token", _token);
            };
            browser.WebMessageReceived += (_, args) =>
            {
                if (!Uri.TryCreate(args.Source, UriKind.Absolute, out var sender) || !IsLocal(sender) ||
                    sender.AbsolutePath != "/app/") return;
                string action;
                try { action = args.TryGetWebMessageAsString(); }
                catch (ArgumentException) { return; }
                if (ProjectDelegationEnabled && action.StartsWith("delegate:", StringComparison.Ordinal))
                {
                    // Never open a modal dialog synchronously from inside a WebView callback.
                    BeginInvoke((Action)(() => ReviewProjectTask(action)));
                    return;
                }
                switch (action)
                {
                    case "close": Close(); break;
                    case "minimize": WindowState = FormWindowState.Minimized; break;
                    case "toggle-maximize": ToggleMaximize(); break;
                    case "drag": BeginNativeHitTest(HTCAPTION); break;
                    case "resize:n": BeginNativeHitTest(HTTOP); break;
                    case "resize:s": BeginNativeHitTest(HTBOTTOM); break;
                    case "resize:e": BeginNativeHitTest(HTRIGHT); break;
                    case "resize:w": BeginNativeHitTest(HTLEFT); break;
                    case "resize:ne": BeginNativeHitTest(HTTOPRIGHT); break;
                    case "resize:nw": BeginNativeHitTest(HTTOPLEFT); break;
                    case "resize:se": BeginNativeHitTest(HTBOTTOMRIGHT); break;
                    case "resize:sw": BeginNativeHitTest(HTBOTTOMLEFT); break;
                }
            };
            browser.NavigationCompleted += (_, args) =>
            {
                if (args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                if (!args.IsSuccess || args.HttpStatusCode >= 400)
                    ShowFallback(args.WebErrorStatus + "/" + args.HttpStatusCode, true);
                else
                {
                    NotifyWindowState();
                    if (ProjectDelegationEnabled) browser.PostWebMessageAsString("projects:available");
                }
            };
            browser.Navigate(_page.ToString());
        }
        catch (Exception ex)
        {
            ShowFallback(ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"), false);
        }
    }

    private static bool CanUseApi(string route, string method) => (route, method) switch
    {
        ("/v1/session", "GET" or "POST") => true,
        ("/v1/events" or "/v1/tasks" or "/v1/approvals" or "/v1/memory", "GET") => true,
        ("/v1/control", "POST") => true,
        (_, "POST") => Regex.IsMatch(route, @"^/(v1/approvals/[a-f0-9-]{36}|task/[a-f0-9-]{36}/(approve|cancel))$"),
        (_, "PATCH" or "DELETE") => Regex.IsMatch(route, @"^/v1/memory/[A-Za-z0-9_-]{1,80}$"),
        _ => false
    };
}
