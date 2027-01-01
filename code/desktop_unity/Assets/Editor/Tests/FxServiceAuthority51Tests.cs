using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Section = FxServicePolicies.Section;

public sealed class FxServiceAuthority51Tests
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const string Local = "http://127.0.0.1:11434/v1";
    static string Previous => FxProfile.Read(Path.Combine(Application.streamingAssetsPath, "Profiles"), "r50");
    static string Upgrade => Previous + "\n  - services.authority51\n";

    [Test]
    public void StartupBindsOneAuthorityAndPreservesThePreviousProfile()
    {
        using var previous = FxRuntime.Compile(Previous, true);
        Assert.IsFalse(previous.HasPort(FxServiceAuthority51.Port));
        using var graph = FxRuntime.Compile(Upgrade, true);
        graph.RequireDomain(FxServiceAuthority51.Port, FxDomain.Startup);
        graph.RequirePath(FxServicePolicies.Chat, FxServiceAuthority51.Port);
        graph.RequirePath(FxServicePolicies.Tools, FxServiceAuthority51.Port);
        var host = new GameObject("R51 service bindings");
        host.SetActive(false);
        try
        {
            graph.Run(FxDomain.Startup, host);
            graph.Run(FxDomain.Window, host);
            graph.Run(FxDomain.Services, host);
            var authority = graph.Read(FxServiceAuthority51.Port);
            void Check<T>() where T : MonoBehaviour
            {
                graph.RequirePath(FxServiceAuthority51.Port, FxUnity.Port<T>());
                var target = graph.Read(FxUnity.Port<T>());
                Assert.AreSame(authority, typeof(T).GetField("ServiceAuthority", Private).GetValue(target));
            }
            Check<ChatManager>();
            Check<IdleChatGenerator>();
            Check<ServerPollService>();
            Check<ReminderManager>();
            Check<Model3DRenderer>();
            Assert.IsTrue(authority.SelectsReminder("notify"));
            Assert.IsTrue(authority.SelectsReminder("openclaw_task"));
            Assert.IsTrue(ToolRegistry.IsDangerous("openclaw_task"));
            Assert.IsFalse(authority.SelectsReminder("generate_motion"));
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    [Test]
    public void ReplacedToolAndContextFiltersAlsoConstrainBackgroundServices()
    {
        using var graph = FxRuntime.Compile(Upgrade.Replace("tools.selection", "tools.readonly")
            .Replace("chat.context", "chat.minimal"), true);
        var host = new GameObject("R51 service filters");
        host.SetActive(false);
        try
        {
            graph.Run(FxDomain.Startup, host);
            var authority = graph.Read(FxServiceAuthority51.Port);
            Assert.IsTrue(authority.SelectsReminder("get_system_info"));
            Assert.IsFalse(authority.SelectsReminder("notify"));
            Assert.IsFalse(authority.SelectsReminder("openclaw_task"));
            Assert.IsFalse(authority.AllowsContext(Section.LocalMemory, Local));
            Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(Upgrade.Replace("  - tools.selection", ""), true));
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    [Test]
    public void OnlyLocalCompanionSectionsMayRetrievePrivateContext()
    {
        int reads = 0;
        var authority = new FxServiceAuthority51(_ => { ++reads; return true; }, (_, __) => true);
        foreach (Section section in Enum.GetValues(typeof(Section)))
            Assert.IsFalse(authority.AllowsContext(section, "https://example.invalid/v1"));
        Assert.IsFalse(authority.AllowsContext(Section.Memory, Local));
        Assert.IsFalse(authority.AllowsContext(Section.Summary, Local));
        Assert.IsFalse(authority.AllowsCloudReflection);
        Assert.AreEqual(0, reads);
        Assert.IsTrue(authority.AllowsContext(Section.LocalMemory, Local));
        Assert.IsTrue(authority.AllowsContext(Section.LocalAddress, Local));
        Assert.AreEqual(2, reads);
        var broken = new FxServiceAuthority51(_ => throw new InvalidOperationException(),
            (_, __) => throw new InvalidOperationException());
        Assert.IsFalse(broken.AllowsContext(Section.LocalMemory, Local));
        Assert.IsFalse(broken.SelectsReminder("get_system_info"));
    }

    [Test]
    public void PollMessagesNeverEnterTheDialogueAndLocalTurnsAreExcludedFromCloudReplay()
    {
        var host = new GameObject("R51 inactive services");
        host.SetActive(false);
        try
        {
            var chat = host.AddComponent<ChatManager>();
            var poll = host.AddComponent<ServerPollService>();
            var policy = new FxServiceAuthority51(_ => true, (_, __) => true);
            typeof(ChatManager).GetField("ServiceAuthority", Private).SetValue(chat, policy);
            typeof(ServerPollService).GetField("ServiceAuthority", Private).SetValue(poll, policy);
            typeof(ServerPollService).GetField("_chat", Private).SetValue(poll, chat);
            var type = typeof(ServerPollService).GetNestedType("PollMessage", BindingFlags.NonPublic);
            var message = Activator.CreateInstance(type, true);
            type.GetField("type").SetValue(message, "chat_message");
            type.GetField("body").SetValue(message, "remote notice");
            type.GetField("payload").SetValue(message, "{\"autoTriggerTools\":true}");
            typeof(ServerPollService).GetMethod("HandleMessage", Private).Invoke(poll, new[] { message });
            Assert.AreEqual(0, chat.HistoryCount);
            Assert.IsFalse(chat.IsWaiting);

            int Start() => (int)typeof(ChatManager).GetMethod("CloudHistoryStart", Private).Invoke(chat, null);
            var local = new ChatManager.Entry { role = "user", content = "local" };
            typeof(ChatManager.Entry).GetField("localOnly", Private).SetValue(local, true);
            chat.History.Add(local);
            chat.History.Add(new ChatManager.Entry { role = "assistant", content = "private" });
            Assert.AreEqual(2, Start());
            chat.History.Add(new ChatManager.Entry { role = "user", content = "new cloud question" });
            chat.History.Add(new ChatManager.Entry { role = "assistant", toolCallsJson = "[]" });
            chat.History.Add(new ChatManager.Entry { role = "tool", content = "current result" });
            Assert.AreEqual(2, Start());
            Assert.AreEqual(5, chat.HistoryCount);
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    [TestCase("desktop pet click", false, false)]
    [TestCase("desktop pet click", true, false)]
    [TestCase("test click", true, false)]
    [TestCase("local shortcut", false, false)]
    [TestCase("local shortcut", true, true)]
    public void OnlyAnAcceptedDeliberateRecallCanInterruptTheSession(string source, bool accepted, bool expected)
    {
        var authority = new FxServiceAuthority51(_ => true, (_, __) => true);
        Assert.AreEqual(expected, authority.InterruptsSession(source, accepted));
    }
}
