#if UNITY_EDITOR
using System.IO;
using NUnit.Framework;

public class WebChatLaunchTests
{
    const string Isolated = @"E:\FuXuanLab\scratch\test\profile";
    const string Daily = @"C:\local\FuXuan\DailyData";
    const string TestUrl = "http://127.0.0.1:32768";

    [Test]
    public void OnlyDailyF2CanUseProduction()
    {
        Assert.AreEqual(19876, WebChatLaunch.ResolvePort(true, false, false, Daily, null));
        Assert.Zero(WebChatLaunch.ResolvePort(false, false, false, Daily, null));
        Assert.Zero(WebChatLaunch.ResolvePort(true, false, true, Daily, null));
        Assert.Zero(WebChatLaunch.ResolvePort(true, false, false, Isolated, null));
        Assert.Zero(WebChatLaunch.ResolvePort(true, false, false, Daily, TestUrl));
    }

    [Test]
    public void IsolatedPlayerRequiresAnExplicitInboxRequestAndLoopbackPort()
    {
        Assert.AreEqual(32768, WebChatLaunch.ResolvePort(true, true, true, Isolated, TestUrl));
        Assert.AreEqual(32768, WebChatLaunch.ResolvePort(true, true, true, Isolated, TestUrl + "/"));
        Assert.Zero(WebChatLaunch.ResolvePort(true, true, false, Isolated, TestUrl));
        Assert.Zero(WebChatLaunch.ResolvePort(true, true, true, Daily, TestUrl));
        Assert.Zero(WebChatLaunch.ResolvePort(false, true, true, Isolated, TestUrl));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("http://127.0.0.1:19876")]
    [TestCase("http://127.0.0.1:019876")]
    [TestCase("http://127.0.0.1:0")]
    [TestCase("http://127.0.0.1:65536")]
    [TestCase("http://127.0.0.1:32768/app/")]
    [TestCase("http://127.0.0.1:32768@localhost:19876")]
    [TestCase("http://localhost:32768")]
    [TestCase("https://127.0.0.1:32768")]
    public void RejectsAmbiguousAndProductionTestTargets(string target)
    {
        Assert.Zero(WebChatLaunch.ResolvePort(true, true, true, Isolated, target));
    }

    [TestCase(null, false)]
    [TestCase("0", false)]
    [TestCase("true", false)]
    [TestCase("1 ", false)]
    [TestCase("1", true)]
    public void ProjectPanelRequiresExplicitOptIn(string value, bool enabled)
    {
        const string key = "FX_R45_PROJECTS";
        string previous = System.Environment.GetEnvironmentVariable(key);
        try
        {
            System.Environment.SetEnvironmentVariable(key, value);
            var info = WebChatLaunch.Settings(@"C:\test root", 32768, Isolated, "synthetic");
            Assert.AreEqual(enabled, info.EnvironmentVariables.ContainsKey(key));
            if (enabled) Assert.AreEqual("1", info.EnvironmentVariables[key]);
            Assert.AreEqual("32768 940 660 auto chat", info.Arguments);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(key, previous);
        }
    }

    [Test]
    public void HostUsesPrivateChildEnvironmentAndFixedArguments()
    {
        var info = WebChatLaunch.Settings(@"C:\test root", 32768, Isolated, "synthetic");
        Assert.False(info.UseShellExecute);
        Assert.AreEqual(Path.Combine(@"C:\test root", "Chat", "FuXuan.WebView.exe"), info.FileName);
        Assert.AreEqual(Path.GetDirectoryName(info.FileName), info.WorkingDirectory);
        Assert.AreEqual("32768 940 660 auto chat", info.Arguments);
        Assert.AreEqual(Isolated, info.EnvironmentVariables["FU_XUAN_DATA"]);
        Assert.AreEqual("synthetic", info.EnvironmentVariables["BRIDGE_TOKEN"]);
        Assert.True(int.TryParse(info.EnvironmentVariables["FU_XUAN_PLAYER_PID"], out int id) && id > 0);
        foreach (string key in info.EnvironmentVariables.Keys)
        {
            Assert.False(key.StartsWith("WEBVIEW2_", System.StringComparison.OrdinalIgnoreCase));
            if (key != "BRIDGE_TOKEN") Assert.False(key.EndsWith("_TOKEN", System.StringComparison.OrdinalIgnoreCase));
        }
    }
}
#endif
