using System;
using System.Drawing;
using System.IO;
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

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new DesktopWindow(port, width, height, args[3], args[4], token));
    }
}

internal sealed class DesktopWindow : Form
{
    private readonly WebView2 _view = new() { Dock = DockStyle.Fill };
    private readonly Uri _origin;
    private readonly Uri _page;
    private readonly string _token;

    internal DesktopWindow(int port, int width, int height, string theme, string view, string token)
    {
        _origin = new Uri($"http://127.0.0.1:{port}");
        _page = new Uri(_origin, "/app/?theme=" + Uri.EscapeDataString(theme) + "&view=" + Uri.EscapeDataString(view));
        _token = token;
        Text = "符玄 · 太卜司";
        ClientSize = new Size(Math.Min(Math.Max(width, 420), 2200), Math.Min(Math.Max(height, 350), 1700));
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_view);
        Shown += async (_, _) => await InitializeBrowser();
        Resize += (_, _) => _view.Visible = WindowState != FormWindowState.Minimized;
    }

    private bool IsLocal(Uri uri) => uri.Scheme == _origin.Scheme && uri.Host == _origin.Host && uri.Port == _origin.Port;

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
            await _view.EnsureCoreWebView2Async(environment);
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
                switch (action)
                {
                    case "close": Close(); break;
                    case "minimize": WindowState = FormWindowState.Minimized; break;
                }
            };
            browser.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    Text = "符玄 · 本地 Bridge 未连接";
            };
            browser.Navigate(_page.ToString());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[WebView2] " + ex);
            MessageBox.Show("无法打开 WebView2。请检查 WebView2 Runtime 和本地 Bridge。\n" + ex.GetType().Name, "符玄");
            Close();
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
