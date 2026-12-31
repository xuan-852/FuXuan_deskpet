using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace FuXuan.WebView;

internal sealed partial class DesktopWindow
{
    // An opt-in host feature. Web content still cannot POST /task directly.
    private static readonly bool ProjectDelegationEnabled =
        Environment.GetEnvironmentVariable("FX_R45_PROJECTS") == "1";
    private bool _reviewingProject;

    private bool LocalAppIsOpen() => !IsDisposed && !Disposing && _view.CoreWebView2 != null &&
        Uri.TryCreate(_view.CoreWebView2.Source, UriKind.Absolute, out var page) &&
        IsLocal(page) && page.AbsolutePath == "/app/";

    private async void ReviewProjectTask(string message)
    {
        if (!ProjectDelegationEnabled || !LocalAppIsOpen() || message.Length > 1024) return;
        var parts = message.Substring("delegate:".Length).Split(new[] { '|' }, 5);
        if (parts.Length != 5 || !Guid.TryParseExact(parts[0], "D", out var id)) return;
        if (_reviewingProject)
        {
            _view.CoreWebView2.PostWebMessageAsString($"delegate:{id}|rejected");
            return;
        }
        var result = "invalid";
        _reviewingProject = true;
        try
        {
            var projectId = parts[1];
            var task = parts[4].Trim();
            if (!Regex.IsMatch(projectId, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z") ||
                !Guid.TryParseExact(parts[2], "D", out var instanceId) ||
                !long.TryParse(parts[3], out var epoch) || epoch < 0 ||
                task.Length == 0 || task.Length > 600 ||
                Regex.IsMatch(task, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]")) return;

            result = "cancelled";
            string caption = "符玄 · 确认后台委托";
            string prompt = $"项目  {projectId}\n\n{task}\n\n将原文交给已配置的工作助手，可能调用外部模型和工具。" +
                "项目只区分任务记录，文件访问范围由工作助手决定。继续吗？";
            if (MessageBox.Show(this, prompt, caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes || !LocalAppIsOpen()) return;

            var json = new JavaScriptSerializer { MaxJsonLength = 8192, RecursionLimit = 6 };
            var body = json.Serialize(new { task, delegation = new { projectId, origin = "webview", epoch, instanceId, requestId = id } });
            using var client = new HttpClient(new HttpClientHandler {
                AllowAutoRedirect = false, UseProxy = false, UseCookies = false
            }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 8192 };
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_origin, "/task"));
            request.Headers.Add("x-bridge-token", _token);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            result = "unknown";
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                result = (int)response.StatusCode == 409 ? "stale" : "rejected";
                return;
            }
            var receipt = json.Deserialize<Dictionary<string, object>>(await response.Content.ReadAsStringAsync());
            if (receipt != null && receipt.TryGetValue("success", out var success) && success is true &&
                receipt.TryGetValue("projectId", out var owner) && Equals(owner, projectId) &&
                receipt.TryGetValue("task_id", out var accepted) && Guid.TryParse(accepted as string, out _))
                result = "accepted";
        }
        catch (Exception)
        {
            // A lost reply may have left a live task. Never retry a submission.
            result = "unknown";
        }
        finally
        {
            _reviewingProject = false;
            if (LocalAppIsOpen())
                _view.CoreWebView2.PostWebMessageAsString($"delegate:{id}|{result}");
        }
    }
}
