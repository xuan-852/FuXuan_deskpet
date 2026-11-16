using System;
using System.IO;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

public class StartupShutdownIsolationTests
{
    private string _previousRoot;
    private string _root;
    private GameObject _host;
    private DesktopPet _pet;
    private Thread _previousWindowThread;
    private bool _previousShutdownRequested;
    private static FieldInfo WindowThread => typeof(ExternalChatWindow).GetField("_windowThread", BindingFlags.Static | BindingFlags.NonPublic);
    private static FieldInfo ShutdownRequested => typeof(ExternalChatWindow).GetField("_shutdownRequested", BindingFlags.Static | BindingFlags.NonPublic);

    [SetUp]
    public void SetUp()
    {
        _previousWindowThread = (Thread)WindowThread.GetValue(null);
        if (ExternalChatWindow.IsCreated || (_previousWindowThread != null && _previousWindowThread.IsAlive) || OpenClawBridge.IsBusy)
            Assert.Ignore("Existing window thread or bridge task; do not disturb it");
        _previousShutdownRequested = (bool)ShutdownRequested.GetValue(null);
        _previousRoot = Environment.GetEnvironmentVariable("FU_XUAN_DATA");
        _root = Path.Combine(Path.GetTempPath(), "opencode", "fuxuan_shutdown_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, ".test_mode"), "");
        Environment.SetEnvironmentVariable("FU_XUAN_DATA", _root);
        _host = new GameObject("shutdown-isolation-test");
        _host.SetActive(false);
        _pet = _host.AddComponent<DesktopPet>();
    }

    [TearDown]
    public void TearDown()
    {
        if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
        if (_root == null) return;
        WindowThread.SetValue(null, _previousWindowThread);
        ShutdownRequested.SetValue(null, _previousShutdownRequested);
        Environment.SetEnvironmentVariable("FU_XUAN_DATA", _previousRoot);
        Directory.Delete(_root, true);
        _root = null;
    }

    private void Invoke(string method, params object[] args)
    {
        typeof(DesktopPet).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_pet, args);
    }

    [TestCase("OnApplicationQuit")]
    [TestCase("OnSystemShutdownRequested")]
    public void TestExitDoesNotAlterTheExistingCleanExitPreference(string callback)
    {
        // Read only: never seed or restore the actual production key in this test.
        bool existed = PlayerPrefs.HasKey("_clean_exit");
        int value = PlayerPrefs.GetInt("_clean_exit", -1);
        Invoke(callback);
        Assert.AreEqual(existed, PlayerPrefs.HasKey("_clean_exit"));
        Assert.AreEqual(value, PlayerPrefs.GetInt("_clean_exit", -1));
    }

    [Test]
    public void SessionPreferenceHelpersDoNotCreateTestKeysInTestMode()
    {
        string key = "fuxuan_isolation_test_" + Guid.NewGuid().ToString("N");
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        typeof(DesktopPet).GetMethod("SafePrefsSetInt", flags).Invoke(null, new object[] { key, 42 });
        typeof(DesktopPet).GetMethod("SafePrefsSetString", flags).Invoke(null, new object[] { key, "unused" });
        Assert.IsFalse(PlayerPrefs.HasKey(key));
    }

    [Test]
    public void TestWindowPositionDoesNotReadGlobalPreferences()
    {
        var saved = typeof(ExternalChatWindow).GetMethod("GetSavedPos", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        Assert.IsNull(saved);
    }

    [Test]
    public void TestModeNeverAdvancesDesktopCaptureEvenWithZeroInterval()
    {
        var heartbeat = _host.AddComponent<VisualHeartbeat>();
        heartbeat.captureInterval = 0;
        typeof(VisualHeartbeat).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(heartbeat, null);
        var thumbnail = typeof(VisualHeartbeat).GetField("_prevThumb", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(heartbeat);
        var gdiReady = (bool)typeof(VisualHeartbeat).GetField("_gdiReady", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(heartbeat);
        Assert.IsNull(thumbnail);
        Assert.IsFalse(gdiReady);
    }

    [Test]
    public void ShutdownReachesAnOwnedThreadBeforeNativeWindowIsCreated()
    {
        using (var stop = new ManualResetEventSlim())
        using (var started = new ManualResetEventSlim())
        {
            ShutdownRequested.SetValue(null, false);
            var owned = new Thread(() =>
            {
                started.Set();
                while (!stop.Wait(10) && !(bool)ShutdownRequested.GetValue(null)) { }
            }) { IsBackground = true };
            WindowThread.SetValue(null, owned);
            owned.Start();
            try
            {
                Assert.IsTrue(started.Wait(2000));
                Assert.IsFalse(ExternalChatWindow.IsCreated);
                Invoke("BeginShutdown", "owned-thread-test");
                Assert.IsTrue((bool)ShutdownRequested.GetValue(null));
                Assert.IsFalse(owned.IsAlive);
                Invoke("BeginShutdown", "repeat");
                Assert.IsFalse(ExternalChatWindow.IsCreated);
            }
            finally
            {
                stop.Set();
                owned.Join(2000);
                WindowThread.SetValue(null, _previousWindowThread);
            }
        }
    }
}
