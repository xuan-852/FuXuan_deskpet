using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public class R33ServicesTests
{
    const BindingFlags HiddenStatic = BindingFlags.NonPublic | BindingFlags.Static;
    const BindingFlags HiddenInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    [Test]
    public void ScheduledTaskUsesOneApprovalPayloadForNewAndOldRecords()
    {
        var request = new JObject
        {
            ["action_type"] = "openclaw_task", ["action_task"] = "整理「A」和 \"B\"",
            ["action_mode"] = "browser"
        };
        var build = typeof(SetReminderTool).GetMethod("BuildAction", HiddenStatic);
        var item = (ReminderManager.ReminderAction)build.Invoke(null,
            new object[] { request.ToString(Newtonsoft.Json.Formatting.None) });
        Assert.AreEqual("openclaw_task", item.toolName);
        Assert.IsTrue(item.TryResolve(out var tool, out var args));
        Assert.IsTrue(ToolRegistry.IsDangerous(tool));
        var json = JObject.Parse(args);
        Assert.AreEqual(item.task, (string)json["task"]);
        Assert.AreEqual("browser", (string)json["mode"]);
        Assert.AreEqual(600, (int)json["timeout_seconds"]);
        Assert.AreEqual(20, (int)json["max_steps"]);
        foreach (var oldName in new[] { null, "", "notify" })
        {
            item.toolName = oldName;
            item.args = "{\"task\":\"unrelated\"}";
            Assert.IsTrue(item.TryResolve(out var resolved, out var approved));
            Assert.AreEqual(tool, resolved);
            Assert.AreEqual(args, approved);
        }
    }

    [TestCase(" ", "agent")]
    [TestCase(null, "browser")]
    [TestCase("task", "other")]
    public void InvalidDedicatedTaskCannotBecomeAnExecutableAction(string task, string mode)
    {
        var item = new ReminderManager.ReminderAction { type = "openclaw_task", task = task, mode = mode };
        Assert.IsFalse(item.TryResolve(out var name, out var args));
        Assert.IsNull(name);
        Assert.IsNull(args);
    }

    [Test]
    public void OrdinaryReminderKeepsItsLocalArguments()
    {
        var item = new ReminderManager.ReminderAction
        {
            type = "local_tool", toolName = "open_app", args = "{\"app\":\"notepad\"}"
        };
        Assert.IsTrue(item.TryResolve(out var name, out var args));
        Assert.AreEqual(item.toolName, name);
        Assert.AreEqual(item.args, args);
        Assert.IsTrue(ToolRegistry.IsDangerous(name));
    }

    [Test]
    public void ContactSignalHasABoundAndCannotAccumulateAcrossRoles()
    {
        var state = new EmotionState();
        float baseline = state.baseArousal, valence = state.valence;
        state.NoteConversation();
        Assert.Greater(state.arousal, baseline);
        for (int i = 0; i < 200; ++i) state.NoteConversation();
        Assert.LessOrEqual(state.arousal, baseline + .12001f);
        Assert.AreEqual(valence, state.valence, .0001f);
        state.ClearContactSignal();
        Assert.AreEqual(baseline, state.arousal);
    }

    [Test]
    public void ThreeDimensionalBodyCannotBorrowACertifiedTwoDimensionalReceipt()
    {
        var reject = typeof(RequestBodySkillTool).GetMethod("SkillRejection", HiddenStatic);
        foreach (bool fallbackEnabled in new[] { false, true })
        {
            var message = (string)reject.Invoke(null, new object[] { true, fallbackEnabled });
            StringAssert.Contains("3D", message);
            StringAssert.StartsWith("❌", message);
        }
        Assert.IsNotNull(reject.Invoke(null, new object[] { false, false }));
        Assert.IsNull(reject.Invoke(null, new object[] { false, true }));
    }

    [Test]
    public void DelayedCallbacksRejectNewRoleEpochAndNewControlEvenWithSameCharacter()
    {
        var shared = typeof(CharacterPackLoader).GetField("_shared", HiddenStatic);
        var previous = (CharacterPackLoader)shared.GetValue(null);
        var instance = typeof(BridgeRuntime).GetField("<Instance>k__BackingField", HiddenStatic);
        var previousBridge = instance.GetValue(null);
        var host = new GameObject("R33 offline authority test");
        host.SetActive(false);
        try
        {
            var loader = new CharacterPackLoader(Path.Combine(DataPathConfig.DataRoot, "r33-unused"));
            CharacterPackLoader.ResetSharedForTests(loader);
            var runtime = host.AddComponent<BridgeRuntime>();
            instance.SetValue(null, runtime);
            var ownership = typeof(BridgeRuntime).Assembly.GetType("CompanionOwnership", true);
            var capture = ownership.GetMethod("Capture", HiddenStatic);
            var current = ownership.GetProperty("Current", HiddenInstance);
            var first = capture.Invoke(null, null);
            Assert.IsTrue((bool)current.GetValue(first));
            loader.SyncFromBridge(loader.ActivePackId, 8);
            Assert.IsFalse((bool)current.GetValue(first));
            var second = capture.Invoke(null, null);
            Assert.IsTrue((bool)current.GetValue(second));
            typeof(BridgeRuntime).GetField("_controlRevision", HiddenInstance).SetValue(runtime, 1L);
            Assert.IsFalse((bool)current.GetValue(second));
        }
        finally
        {
            instance.SetValue(null, previousBridge);
            CharacterPackLoader.ResetSharedForTests(previous);
            UnityEngine.Object.DestroyImmediate(host);
        }
    }
}
