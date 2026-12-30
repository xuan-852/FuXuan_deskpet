using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public sealed class MemoryCareTests
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Type Fixture = typeof(Phase2MemoryTests);
    static IDisposable Start(string root, string folder) =>
        (IDisposable)Activator.CreateInstance(Fixture.GetNestedType("LocalBridge", BindingFlags.NonPublic),
            new object[] { root, folder });
    static JObject Call(IDisposable server, string method = "GET", JObject body = null,
        string path = "/v1/runtime/memory") =>
        (JObject)server.GetType().GetMethod("Call").Invoke(server, new object[] { method, body, path, 200 });
    static JObject Owner(JObject state) => (JObject)Fixture.GetMethod("Owner", Static)
        .Invoke(null, new object[] { state });
    static void Cycle(object sync) => Fixture.GetMethod("Cycle", Static).Invoke(null, new object[] { sync, false });
    static FieldInfo Field(string name) => typeof(RightPanel).GetField(name, Private);
    static void Panel(RightPanel panel, string method, params object[] args) =>
        typeof(RightPanel).GetMethod(method, Private).Invoke(panel, args);

    [Test]
    public void MemoryCareReviewCorrectionAndClearAcrossRestart()
    {
        string root = Environment.GetEnvironmentVariable("FX_STAR_TEST_ROOT");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("Requires isolated FX_STAR_TEST_ROOT");
        root = Path.GetFullPath(root);
        Assert.That(root, Does.StartWith(@"E:\FuXuanLab\scratch\"));
        Assert.True(File.Exists(DataPathConfig.TestModeFile));
        string folder = Path.Combine(root, "http-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(root, "MANIFEST.json"), Path.Combine(folder, "MANIFEST.json"));
        File.WriteAllText(Path.Combine(folder, ".test_mode"), "");
        var singleton = typeof(PetMemory).GetProperty("Instance", Static);
        var original = PetMemory.Instance;
        var shared = (CharacterPackLoader)typeof(CharacterPackLoader).GetField("_shared", Static).GetValue(null);
        var visible = typeof(ExternalChatWindow).GetProperty("IsVisible", Static);
        var active = typeof(ExternalChatWindow).GetField("_panelActive", Static);
        var wasVisible = visible.GetValue(null);
        var wasActive = active.GetValue(null);
        var go = new GameObject("MemoryCareIsolated");
        go.SetActive(false);
        try
        {
            var memory = go.AddComponent<PetMemory>();
            var panel = go.AddComponent<RightPanel>();
            var loader = new CharacterPackLoader(folder);
            CharacterPackLoader.ResetSharedForTests(loader);
            singleton.SetValue(null, memory);
            // Synthetic window focus. Use the actual panel, memory and HTTP coroutine.
            Field("_isOpen").SetValue(panel, true);
            Field("_externalMode").SetValue(panel, true);
            Field("_currentView").SetValue(panel, Enum.Parse(Field("_currentView").FieldType, "Memory"));
            visible.SetValue(null, true);
            active.SetValue(null, true);
            object Review()
            {
                Panel(panel, "RequestClearMemories", memory);
                var request = Field("_memoryClear").GetValue(panel);
                Assert.NotNull(request);
                return request;
            }
            void Confirm(object request)
            {
                System.Threading.Thread.Sleep(850);
                Panel(panel, "ConfirmClearMemories", request);
            }
            using (var server = Start(root, folder))
            {
                var initial = Call(server);
                int epoch = (int)initial["characterEpoch"];
                var generation = typeof(CharacterPackLoader).GetProperty("CharacterEpoch");
                generation.SetValue(loader, epoch);
                var put = Owner(initial);
                put["data"] = new JObject {
                    ["entries"] = new JArray(new JObject { ["id"]="ordinary", ["tier"]="durable",
                        ["source"]="local_model", ["summary"]="合成旧值" }),
                    ["coreFacts"] = new JArray("合成事实"), ["conversationSummary"]="合成摘要"
                };
                var create = Owner(Call(server, "PUT", put));
                create["starInk"] = (JArray)Fixture.GetMethod("Ink", Static).Invoke(null, null);
                var state = Call(server, "PUT", create);
                string id = (string)state["created"]["id"], proof = (string)state["created"]["receipt"];
                var sync = server.GetType().GetMethod("Connect").Invoke(server, new object[] { memory, epoch });
                Cycle(sync);
                Assert.True(memory.TryRecallStar("fuxuan", epoch, id, proof, out _));
                Assert.AreEqual(2, memory.MemoryCount);
                var cancel = Review();
                Panel(panel, "ResetMemoryClear");
                Confirm(cancel);
                Assert.AreEqual(2, memory.MemoryCount);
                Cycle(sync);
                Assert.AreEqual((string)state["revision"], (string)Call(server)["revision"], "cancel");

                var old = Review();
                generation.SetValue(loader, epoch + 1);
                Confirm(old);
                Assert.AreEqual(2, memory.MemoryCount);
                generation.SetValue(loader, epoch);
                var stale = Review();
                var change = Owner(state);
                change["summary"] = "合成新值";
                var edited = Call(server, "PATCH", change, "/v1/memory/ordinary");
                Cycle(sync);
                Confirm(stale);
                Assert.AreEqual(2, memory.MemoryCount);
                Assert.True(memory.GetAllMemories().Exists(e => e.source == "user_correction" && e.summary == "合成新值"));
                var undo = Owner(edited);
                undo["summary"] = "合成旧值";
                undo["undoCorrection"] = true;
                Call(server, "PATCH", undo, "/v1/memory/ordinary");
                Cycle(sync);
                Assert.True(memory.GetAllMemories().Exists(e => e.source == "local_model" && e.summary == "合成旧值"));
                Assert.True(memory.TryRecallStar("fuxuan", epoch, id, proof, out _));
                Confirm(Review());
                Assert.Zero(memory.MemoryCount);
                Assert.Zero(memory.GetCoreFacts().Count);
                Assert.IsEmpty(memory.GetConversationSummary());
                Cycle(sync);
                Assert.Zero(((JArray)Call(server)["data"]["entries"]).Count);
            }
            using (var restarted = Start(root, folder))
            {
                var data = Call(restarted)["data"];
                Assert.Zero(((JArray)data["entries"]).Count);
                Assert.Zero(((JArray)data["coreFacts"]).Count);
                Assert.AreEqual("", (string)data["conversationSummary"]);
            }
        }
        finally
        {
            active.SetValue(null, wasActive);
            visible.SetValue(null, wasVisible);
            singleton.SetValue(null, original);
            CharacterPackLoader.ResetSharedForTests(shared);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
