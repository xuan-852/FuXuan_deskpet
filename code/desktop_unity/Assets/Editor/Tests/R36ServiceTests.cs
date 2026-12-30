using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using static FxServicePolicies;

public sealed class R36ServiceTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    GameObject host;
    ChatManager chat;
    PetMemory memory;
    TaskTrajectoryManager tasks;
    ToolCallInvoker tools;

    [SetUp]
    public void CreateInactiveServices()
    {
        host = new GameObject("R36 isolated policies");
        host.SetActive(false);
        chat = host.AddComponent<ChatManager>();
        memory = host.AddComponent<PetMemory>();
        tasks = host.AddComponent<TaskTrajectoryManager>();
        tools = host.AddComponent<ToolCallInvoker>();
        chat.toolInvoker = tools;
    }

    [TearDown]
    public void RemoveInactiveServices()
    {
        UnityEngine.Object.DestroyImmediate(host);
    }

    static string Daily => FxProfile.Read(Path.Combine(Application.streamingAssetsPath, "Profiles"), "daily");
    static string Alternate => Daily.Replace("chat.context", "chat.minimal")
        .Replace("memory.rank", "memory.confirmed")
        .Replace("tools.selection", "tools.readonly")
        .Replace("tasks.rank", "tasks.success");

    // Run just the selected startup providers on inactive services. No Awake,
    // persistent storage, tool invocation, transport, or model is required.
    void Apply(string text)
    {
        using var full = FxRuntime.Compile(text, true);
        var inputs = new FxPort[] { Chat, Memory, Tools, Tasks };
        var units = full.Units.Where(u => inputs.Any(p => u.Output.Name == p.Name)).ToList();
        units.Add(FxUnit.Provide("test.services", FxDomain.Services, new FxPort<bool>("test/ready"), ctx =>
        {
            BindContext(ctx, chat);
            Bind(ctx, memory);
            Bind(ctx, tools);
            Bind(ctx, tasks);
            return true;
        }, inputs));
        using var serviceGraph = new FxGraph(units, 3);
        serviceGraph.Run(FxDomain.Startup, null);
        serviceGraph.Run(FxDomain.Services, null);
    }

    [Test]
    public void FullAssemblyUsesTheChosenServicesOnTheInactiveHost()
    {
        using var graph = FxRuntime.Compile(Alternate, true);
        graph.Run(FxDomain.Startup, host);
        graph.Run(FxDomain.Window, host);
        graph.Run(FxDomain.Services, host);
        Assert.AreSame(chat, graph.Read(FxUnity.Port<ChatManager>()));
        Assert.AreSame(tools, chat.toolInvoker);
        Assert.AreSame(memory, graph.Read(FxUnity.Port<PetMemory>()));
        Assert.AreSame(memory, typeof(ChatManager).GetProperty("ConversationMemory", Private).GetValue(chat));
        Assert.AreSame(graph.Read(FxUnity.Port<HybridRenderer>()),
            typeof(ChatManager).GetProperty("ConversationRenderer", Private).GetValue(chat));
        foreach (var input in new FxPort[] { Chat, Memory, Tools, Tasks, Bridge, Readiness })
            Assert.That(graph.Reads(input), Is.GreaterThan(0), input.Name);
        Assert.IsFalse(tools.IsCoroutineTool("open_url"));
        Assert.IsTrue(tools.IsCoroutineTool("get_system_info"));
        typeof(ChatManager).GetField("_historySummary", Private).SetValue(chat, "ineligible-context");
        StringAssert.DoesNotContain("ineligible-context", Request().ToString());
    }

    [TestCase("daily")]
    [TestCase("soul")]
    [TestCase("matching")]
    [TestCase("independent")]
    [TestCase("hybrid")]
    [TestCase("standard")]
    public void InstalledServiceDependenciesComeFromTheProfile(string profile)
    {
        string text = FxProfile.Read(Path.Combine(Application.streamingAssetsPath, "Profiles"), profile);
        using var graph = FxRuntime.Compile(text, profile != "standard");
        graph.RequirePath(Bridge, FxUnity.Port<ChatManager>());
        graph.RequirePath(Readiness, FxUnity.Port<RightPanel>());
        graph.RequirePath(Chat, new FxPort<ChatManager>("unity/ChatManager"));
        graph.RequirePath(Memory, new FxPort<PetMemory>("unity/PetMemory"));
        graph.RequirePath(Tools, new FxPort<ToolCallInvoker>("unity/ToolCallInvoker"));
        graph.RequirePath(Tasks, new FxPort<TaskTrajectoryManager>("unity/TaskTrajectoryManager"));
    }

    JObject Request()
    {
        var method = typeof(ChatManager).GetMethod("BuildRequestBodyCore", Private);
        return JObject.Parse((string)method.Invoke(chat, null));
    }

    [Test]
    public void ContextAndToolChangesReachRealRequestWithoutGrantingPermission()
    {
        typeof(ChatManager).GetField("_historySummary", Private).SetValue(chat, "r36-old-summary");
        var explicitTurn = typeof(ChatManager).GetField("_explicitToolTurn", Private);
        Apply(Daily);
        var first = Request();
        StringAssert.Contains("r36-old-summary", first.ToString());
        Assert.IsNull(first["tools"]);
        Apply(Alternate);
        var second = Request();
        StringAssert.DoesNotContain("r36-old-summary", second.ToString());
        Assert.IsNull(second["tools"]);
        explicitTurn.SetValue(chat, true);
        var admitted = ChatManager.ExtractAdmittedToolNames((JArray)Request()["tools"]);
        Assert.IsTrue(admitted.All(n => ToolRegistry.GetRiskTier(n) == ToolRegistry.RiskTier.ReadOnly));
        typeof(ChatManager).GetField("_toolTurnRevoked", Private).SetValue(chat, true);
        Assert.IsNull(Request()["tools"]);
    }

    [Test]
    public void ToolPolicyOnlyIntersectsCandidatesAndOldManifestsRestoreDefault()
    {
        var subset = new[] { "get_system_info", "open_url", "unknown", "control_body" };
        Apply(Alternate);
        var names = ChatManager.ExtractAdmittedToolNames(JArray.Parse(tools.GetToolsJson(subset)));
        CollectionAssert.AreEquivalent(new[] { "get_system_info" }, names);
        Assert.IsFalse(tools.IsCoroutineTool("open_url"));
        Assert.IsEmpty(JArray.Parse(tools.GetToolsJson(Array.Empty<string>())));
        Apply(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Profiles", "daily.json")));
        Assert.AreEqual(ToolRegistry.GetToolsJson(subset), tools.GetToolsJson(subset));
        Assert.IsTrue(tools.IsCoroutineTool("open_url"));
    }

    [Test]
    public void MemoryAndTaskOrderingChangeButIneligibleEntriesStayExcluded()
    {
        var ordinary = new PetMemory.MemoryEntry { summary = "考试安排", importance = 7 };
        var confirmed = new PetMemory.MemoryEntry { summary = "考试安排", importance = 6, evidenceCount = 2 };
        var unrelated = new PetMemory.MemoryEntry { summary = "音乐", evidenceCount = 99 };
        var expired = new PetMemory.MemoryEntry { summary = "考试安排", expiresAt = "2000-01-01 00:00", evidenceCount = 99 };
        var data = new PetMemory.MemoryData();
        data.entries.AddRange(new[] { ordinary, confirmed, unrelated, expired });
        typeof(PetMemory).GetField("_data", Private).SetValue(memory, data);
        string key = TaskTrajectoryManager.BuildKey("查询天气");
        var failure = new TaskTrajectoryEntry { taskKey = key };
        var success = new TaskTrajectoryEntry { taskKey = key, success = true };
        var history = new TaskTrajectoryData();
        history.entries.AddRange(new[] { failure, success, new TaskTrajectoryEntry
            { taskKey = TaskTrajectoryManager.BuildKey("制作文档"), success = true } });
        typeof(TaskTrajectoryManager).GetField("_data", Private).SetValue(tasks, history);

        Apply(Daily);
        CollectionAssert.AreEqual(new[] { ordinary, confirmed }, memory.GetRelevantMemories("考试"));
        CollectionAssert.AreEqual(new[] { failure, success }, tasks.GetSimilarTrajectories("查询天气"));
        Apply(Alternate);
        CollectionAssert.AreEqual(new[] { confirmed, ordinary }, memory.GetRelevantMemories("考试"));
        CollectionAssert.AreEqual(new[] { success, failure }, tasks.GetSimilarTrajectories("查询天气"));
        Assert.Zero(unrelated.accessCount);
        Assert.Zero(expired.accessCount);
    }

    [Test]
    public void DefectivePolicyCannotPublishToolOrLeakOptionalSummary()
    {
        Action<FxCatalog> add = c =>
        {
            c.Register(Provide<ContextFilter>("test.chat", Chat, _ => throw new InvalidOperationException()));
            c.Register(Provide<ToolFilter>("test.tools", Tools, (name, risk) => throw new InvalidOperationException()));
        };
        FxRuntime.RegisterComponents += add;
        try { Apply(Daily.Replace("chat.context", "test.chat").Replace("tools.selection", "test.tools")); }
        finally { FxRuntime.RegisterComponents -= add; }
        typeof(ChatManager).GetField("_historySummary", Private).SetValue(chat, "never-include");
        StringAssert.DoesNotContain("never-include", Request().ToString());
        Assert.IsEmpty(JArray.Parse(tools.GetToolsJson()));
        Assert.IsFalse(tools.IsCoroutineTool("get_system_info"));
        StringAssert.Contains("未启用", tools.Execute("unknown", "{}", out _));
        Assert.IsFalse(tools.ExecuteCoroutine("unknown", "{}").MoveNext());
        StringAssert.Contains("未启用", tools.GetCoroutineResult());
    }
}
