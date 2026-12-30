using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using FuXuanPet.StarArray;

public sealed class Phase2MemoryTests
{
    private static JObject Merge(string original, string local, string bridge)
    {
        Type type = typeof(PetMemory).Assembly.GetType("BridgeMemorySync", throwOnError: true);
        MethodInfo method = type.GetMethod("Merge", BindingFlags.Static | BindingFlags.NonPublic);
        return (JObject)method.Invoke(null, new object[]
        {
            JObject.Parse(original), JObject.Parse(local), JObject.Parse(bridge)
        });
    }

    [Test]
    public void BrowserDeletionWinsOverPendingNativeUpdateWithoutLosingNewEntry()
    {
        JObject result = Merge(
            @"{entries:[{id:'deleted',summary:'original'},{id:'kept',summary:'original'}]}",
            @"{entries:[{id:'deleted',summary:'changed locally'},{id:'kept',summary:'original'},{id:'new',summary:'new'}]}",
            @"{entries:[{id:'kept',summary:'edited from the frontend'}]}");
        Assert.That((string)result["entries"][0]["summary"], Is.EqualTo("edited from the frontend"));
        Assert.That((string)result["entries"][1]["id"], Is.EqualTo("new"));
        Assert.That(((JArray)result["entries"]).Count, Is.EqualTo(2));
    }

    [Test]
    public void UncontendedNativeWriteRetainsForeignMetadata()
    {
        JObject result = Merge(
            @"{entries:[],conversationSummary:''}",
            @"{entries:[{id:'new'}],conversationSummary:'local summary'}",
            @"{entries:[],conversationSummary:'',revisionMarker:'server-owned'}");
        Assert.That((string)result["entries"][0]["id"], Is.EqualTo("new"));
        Assert.That((string)result["conversationSummary"], Is.EqualTo("local summary"));
        Assert.That((string)result["revisionMarker"], Is.EqualTo("server-owned"));
    }

    [Test]
    public void SummaryWriteKeepsWireOnlyFieldsAfterUnityProjection()
    {
        var wire = JObject.Parse(@"{entries:[
            {id:'a',summary:'old',extension:{nested:[1,null,'x']}},
            {id:'b',summary:'other',extension:'second'}],coreFacts:[],conversationSummary:''}");
        var data = UnityEngine.JsonUtility.FromJson<PetMemory.MemoryData>(wire.ToString());
        data.conversationSummary = "updated";
        var local = JObject.Parse(UnityEngine.JsonUtility.ToJson(data));
        Assert.That(local["entries"][0]["extension"], Is.Null);
        var result = Merge(wire.ToString(), local.ToString(), wire.ToString());
        Assert.That((string)result["conversationSummary"], Is.EqualTo("updated"));
        Assert.That(JToken.DeepEquals(result["entries"][0]["extension"], wire["entries"][0]["extension"]), Is.True);
        Assert.That((string)result["entries"][1]["extension"], Is.EqualTo("second"));
    }

    [Test]
    public void PreserveOnlySurvivingRowsAcrossReorderRemovalAndRemoteCorrection()
    {
        const string wire = @"{entries:[{id:'a',extension:'A'},{id:'b',extension:'B'},
            {id:'c',extension:'C'},{id:'d',extension:'D'}]}";
        const string local = @"{entries:[{id:'b',accessCount:2},{id:'a',accessCount:3},{id:'c'}]}";
        var ordered = Merge(wire, local, wire);
        Assert.That((string)ordered["entries"][0]["extension"], Is.EqualTo("B"));
        Assert.That((string)ordered["entries"][1]["extension"], Is.EqualTo("A"));
        Assert.That(((JArray)ordered["entries"]).Count, Is.EqualTo(3));
        var merged = Merge(wire, local, @"{entries:[{id:'a',extension:'A'},
            {id:'b',summary:'corrected',extension:'new'},{id:'d',extension:'D'}]}");
        Assert.That(((JArray)merged["entries"]).Count, Is.EqualTo(2));
        Assert.That((string)merged["entries"][0]["extension"], Is.EqualTo("A"));
        Assert.That((int)merged["entries"][0]["accessCount"], Is.EqualTo(3));
        Assert.That((string)merged["entries"][1]["summary"], Is.EqualTo("corrected"));
        Assert.That((string)merged["entries"][1]["extension"], Is.EqualTo("new"));
    }

    [Test]
    public void WirePayloadIsNotReplacedOrRestoredFromLocalStar()
    {
        const string wire = @"{entries:[{id:'a',star:{receipt:'authority'}}]}";
        const string local = @"{entries:[{id:'a',star:{receipt:'stale'}}]}";
        var result = Merge(wire, local, wire);
        Assert.That((string)result["entries"][0]["star"]["receipt"], Is.EqualTo("authority"));
        Assert.That(((JArray)Merge(wire, local, @"{entries:[]}")["entries"]).Count, Is.Zero);
    }


    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Type Sync = typeof(PetMemory).Assembly.GetType("BridgeMemorySync", true);
    static JObject Capture(PetMemory memory) =>
        (JObject)typeof(PetMemory).GetMethod("CaptureBridgeMemory", Private).Invoke(memory, null);
    static void Apply(PetMemory memory, JObject data) =>
        typeof(PetMemory).GetMethod("AcceptBridgeMemory", Private).Invoke(memory, new object[] { data });

    static JArray Ink()
    {
        var ink = new JArray();
        for (int i = 0; i < 36; i++) ink.Add(new JArray(i * 120, -80 * i));
        return ink;
    }

    [Test]
    public void FirstStarJsonUtilityLossAndCapacityRoundTrip()
    {
        const string id = "1234567890abcdef1234567890abcdef";
        const string proof = "9f38f7f6da916b11f60f668b938862344fb5bf22b1f85dd7cd1f1294a14c2613";
        var data = JObject.Parse(@"{entries:[],coreFacts:[]}");
        var entries = (JArray)data["entries"];
        var star = new JObject { ["kind"] = "first-star-v1", ["role"] = "fuxuan",
            ["receipt"] = proof, ["ink"] = Ink() };
        entries.Add(new JObject { ["id"] = id, ["tier"] = "durable", ["summary"] = "星迹", ["star"] = star });
        for (int i = 0; i < 35; i++)
            entries.Add(new JObject { ["id"] = "old" + i, ["tier"] = i < 15 ? "durable" : "episodic",
                ["importance"] = 6, ["summary"] = "ordinary " + i, ["category"] = "conversation" });
        var legacy = UnityEngine.JsonUtility.FromJson<PetMemory.MemoryData>(data.ToString());
        Assert.That(JObject.Parse(UnityEngine.JsonUtility.ToJson(legacy))["entries"][0]["star"], Is.Null);
        var go = new UnityEngine.GameObject("StarRoundTrip");
        go.SetActive(false);
        try
        {
            var memory = go.AddComponent<PetMemory>();
            Apply(memory, data);
            typeof(PetMemory).GetMethod("TrimCapacity", Private).Invoke(memory, null);
            var after = Capture(memory);
            Assert.That(((JArray)after["entries"]).Count, Is.LessThanOrEqualTo(31));
            Assert.That(JToken.DeepEquals(after["entries"][0]["star"], star), Is.True);
            Assert.That(memory.TryRecallStar("fuxuan", 0, id, proof, out var points), Is.True);
            Assert.That(points.Length, Is.EqualTo(36));
            Assert.That(points[35].x, Is.EqualTo(0.42f).Within(.0001f));
            Assert.That(memory.TryRecallStar("firefly", 0, id, proof, out _), Is.False);
            Assert.That(memory.TryRecallStar("fuxuan", 1, id, proof, out _), Is.False);
            Assert.That(memory.TryRecallStar("fuxuan", 0, id, new string('0', 64), out _), Is.False);
            after["entries"][0]["star"]["ink"][0][0] = 19;
            Assert.That(memory.TryRecallStar("fuxuan", 0, id, proof, out _), Is.True);
            Apply(memory, after);
            Assert.That(memory.TryRecallStar("fuxuan", 0, id, proof, out _), Is.False);
            Apply(memory, JObject.Parse(@"{entries:[{id:'ordinary',summary:'hello'}],coreFacts:[]}"));
            Assert.That(Capture(memory)["entries"][0]["star"], Is.Null);
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [Test]
    public void FirstStarWeavesOnlyVerifiedPointsAndStopsOnControlLoss()
    {
        var go = new UnityEngine.GameObject("PalmEvent");
        go.SetActive(false);
        try
        {
            var memory = go.AddComponent<PetMemory>();
            var cmd = new StarArrayCommand { action = "recall", seq = 1, epoch = 42, characterId = "fuxuan",
                characterEpoch = 0, eventId = "1234567890abcdef1234567890abcdef", receipt = "wrong" };
            const string expected = "9f38f7f6da916b11f60f668b938862344fb5bf22b1f85dd7cd1f1294a14c2613";
            var data = JObject.Parse(@"{entries:[],coreFacts:[]}");
            ((JArray)data["entries"]).Add(new JObject { ["id"] = cmd.eventId, ["tier"] = "durable",
                ["star"] = new JObject { ["kind"] = "first-star-v1", ["role"] = "fuxuan",
                    ["ink"] = Ink(), ["receipt"] = expected } });
            Apply(memory, data);
            var engine = new StarArraySwarmEngine(42);
            Assert.That(engine.TryWeaveMemory(cmd, memory, 42, 0, out _), Is.False);
            Assert.That(engine.Revision, Is.Zero);
            cmd.receipt = expected;
            Assert.That(engine.TryWeaveMemory(cmd, memory, 43, 0, out _), Is.False);
            Assert.That(engine.TryWeaveMemory(cmd, memory, 42, 0, out _), Is.True);
            Assert.That(engine.ShowingMemory, Is.True);
            Assert.That(engine.Plan.Count, Is.EqualTo(36));
            Assert.That(engine.Plan.BarEdges.Length, Is.EqualTo(70));
            var hand = new StarHandState { Chest = UnityEngine.Vector3.up,
                Palm = new UnityEngine.Vector3(.2f, .91f, -.32f),
                Head = new UnityEngine.Vector3(0, 1.2f, 0), Visible = true };
            for (int i = 0; i < 90; i++) engine.Step(.03f, hand, i * .03, 42);
            Assert.That(engine.Phase, Is.EqualTo(StarArrayPhase.Kindling));
            Assert.That(engine.State.ActiveCount, Is.EqualTo(36), "No off-palm surplus particles");
            hand.Engaged = true;
            for (int i = 90; i < 300; i++) engine.Step(.03f, hand, i * .03, 42);
            Assert.That(engine.Phase, Is.EqualTo(StarArrayPhase.Sustaining));
            for (int i = 0; i < 36; i++)
            {
                var point = (engine.Positions[i] - engine.FormationCenter) / engine.WorldRadius;
                Assert.That(point.x, Is.EqualTo(i * .012f).Within(.002f));
                Assert.That(point.y, Is.EqualTo(i * -.008f).Within(.002f));
            }
            engine.Step(.03f, hand, 9.01, 43);
            Assert.That(engine.ShowingMemory, Is.False);
            Assert.That(engine.ActiveTargetCount, Is.Zero);
            Assert.That(engine.State.ActiveCount, Is.Zero);
            Assert.That(engine.TryWeaveMemory(cmd, memory, 43, 10, out _), Is.False);
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    // Drive the production coroutine one GET/PUT cycle, without waiting for its next poll.
    static void Pump(System.Collections.IEnumerator request)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (request.MoveNext())
        {
            Assert.That(timer.Elapsed.TotalSeconds, Is.LessThan(8));
            if (request.Current is UnityEngine.WaitForSecondsRealtime) return;
            if (request.Current is System.Collections.IEnumerator nested) Pump(nested);
            else System.Threading.Thread.Sleep(2);
        }
    }

    sealed class LocalBridge : IDisposable
    {
        readonly System.Diagnostics.Process process;
        readonly object connection;
        const string Pathname = "/v1/runtime/memory";

        public LocalBridge(string root, string folder)
        {
            string secret = Guid.NewGuid().ToString("N");
            string script = System.IO.Path.Combine(root, "src", "scripts", "test", "first_star_http.mjs");
            if (!System.IO.File.Exists(script))
                script = System.IO.Path.GetFullPath(System.IO.Path.Combine(UnityEngine.Application.dataPath,
                    "..", "..", "..", "scripts", "test", "first_star_http.mjs"));
            var psi = new System.Diagnostics.ProcessStartInfo("node", "\"" + script + "\"") {
                RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false,
                CreateNoWindow = true, WorkingDirectory = folder
            };
            psi.EnvironmentVariables.Clear();
            psi.EnvironmentVariables["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot");
            psi.EnvironmentVariables["FU_XUAN_DATA"] = folder;
            psi.EnvironmentVariables["FX_STAR_EPHEMERAL"] = secret;
            process = System.Diagnostics.Process.Start(psi);
            try
            {
                var line = process.StandardOutput.ReadLineAsync();
                Assert.That(line.Wait(5000), Is.True);
                int port = int.Parse(line.Result);
                Assert.That(port, Is.InRange(1, 65535));
                Type type = typeof(OpenClawBridge).GetNestedType("Phase2Connection", BindingFlags.NonPublic);
                connection = Activator.CreateInstance(type, Private, null,
                    new object[] { "http://127.0.0.1:" + port, secret }, null);
            }
            catch { Dispose(); throw; }
        }

        public JObject Call(string method, JObject body = null, string path = Pathname, int expected = 200)
        {
            int status = -1;
            JObject payload = null;
            Action<int, JObject> receive = (code, value) => { status = code; payload = value; };
            Pump((System.Collections.IEnumerator)connection.GetType().GetMethod("Request", Private)
                .Invoke(connection, new object[] { method, path, body?.ToString(), receive }));
            Assert.That(status, Is.EqualTo(expected), method + " " + path);
            return payload;
        }

        public object Connect(PetMemory memory, int epoch)
        {
            Func<JObject> capture = () => Capture(memory);
            Action<JObject> apply = value => Apply(memory, value);
            var sync = Activator.CreateInstance(Sync, Private, null,
                new object[] { connection, capture(), capture, apply, "fuxuan", epoch }, null);
            typeof(PetMemory).GetField("_bridgeMemory", Private).SetValue(memory, sync);
            typeof(PetMemory).GetField("_activeCharacterEpoch", Private).SetValue(memory, epoch);
            return sync;
        }

        public void Dispose()
        {
            process.StandardInput.Close();
            bool exited = process.WaitForExit(5000);
            if (!exited) process.Kill();
            Assert.That(exited && process.ExitCode == 0, Is.True);
            process.Dispose();
        }
    }

    static void Cycle(object sync, bool changed = false)
    {
        if (changed) Sync.GetMethod("MarkChanged", Private).Invoke(sync, null);
        Pump((System.Collections.IEnumerator)Sync.GetMethod("Run", Private).Invoke(sync, null));
    }

    static JObject Owner(JObject state) => new JObject {
        ["characterId"] = state["characterId"], ["characterEpoch"] = state["characterEpoch"],
        ["revision"] = state["revision"]
    };

    [Test]
    public void FirstStarIsolatedHttpRoundTrip()
    {
        string root = Environment.GetEnvironmentVariable("FX_STAR_TEST_ROOT");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("Opt in with an isolated FX_STAR_TEST_ROOT");
        Assert.That(System.IO.File.Exists(DataPathConfig.TestModeFile), Is.True);
        root = System.IO.Path.GetFullPath(root);
        Assert.That(root, Does.StartWith(@"E:\FuXuanLab\scratch\"));
        string folder = System.IO.Path.Combine(root, "http-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        System.IO.File.Copy(System.IO.Path.Combine(root, "MANIFEST.json"), System.IO.Path.Combine(folder, "MANIFEST.json"));
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, ".test_mode"), "");
        var go = new UnityEngine.GameObject("BridgeRoundTrip");
        go.SetActive(false);
        try
        {
            var memory = go.AddComponent<PetMemory>();
            string id = null, proof = null;
            int epoch;
            using (var server = new LocalBridge(root, folder))
            {
                var start = server.Call("GET");
                epoch = (int)start["characterEpoch"];
                var create = Owner(start);
                create["starInk"] = Ink();
                var sync = server.Connect(memory, epoch);
                var points = new UnityEngine.Vector2[36];
                for (int i = 0; i < points.Length; i++)
                    points[i] = new UnityEngine.Vector2(i * .012f, i * -.008f);
                int status = -1;
                Pump(memory.CreateConfirmedStar("fuxuan", epoch, points, (code, eventId, receipt) =>
                {
                    status = code;
                    id = eventId;
                    proof = receipt;
                }));
                Assert.That(status, Is.EqualTo(200));
                Cycle(sync);
                Assert.That(memory.TryRecallStar("fuxuan", epoch, id, proof, out _), Is.True);
                memory.AddCoreFact("这是一条隔离测试的普通记忆");
                Cycle(sync, true); // test mode deliberately blocks normal Save()
                var saved = server.Call("GET");
                Assert.That((string)saved["data"]["coreFacts"][0], Does.Contain("普通记忆"));
                Assert.That(JToken.DeepEquals(saved["data"]["entries"][0]["star"]["ink"], Ink()), Is.True);
                server.Call("PUT", create, expected: 409);
            }
            Apply(memory, JObject.Parse(@"{entries:[],coreFacts:[]}"));
            using (var server = new LocalBridge(root, folder))
            {
                var sync = server.Connect(memory, epoch);
                Cycle(sync);
                Assert.That(memory.TryRecallStar("fuxuan", epoch, id, proof, out _), Is.True);
                Assert.That(StarFormationLibrary.TryRecallPlan(memory, "fuxuan", epoch, id, proof, out var plan), Is.True);
                Assert.That(plan.Count, Is.EqualTo(36));
                Assert.That(plan.BarEdges.Length, Is.EqualTo(70));
                for (int i = 0; i < 36; i++)
                {
                    Assert.That(plan.Positions[i].x, Is.EqualTo(i * .012f).Within(.0001f));
                    Assert.That(plan.Positions[i].y, Is.EqualTo(i * -.008f).Within(.0001f));
                }
                var stale = server.Call("GET");
                var remove = Owner(stale);
                remove["receipt"] = proof;
                memory.AddCoreFact("撤销以后保留另一个普通事实");
                Sync.GetMethod("MarkChanged", Private).Invoke(sync, null);
                var racing = (System.Collections.IEnumerator)Sync.GetMethod("Run", Private).Invoke(sync, null);
                Assert.That(racing.MoveNext(), Is.True);
                Pump((System.Collections.IEnumerator)racing.Current); // GET completes before the competing DELETE
                server.Call("DELETE", remove, "/v1/memory/" + id);
                Pump(racing); // stale PUT must conflict, preserving the pending ordinary edit
                var interim = server.Call("GET");
                Assert.That(((JArray)interim["data"]["entries"]).Count, Is.Zero);
                Assert.That(((JArray)interim["data"]["coreFacts"]).Count, Is.EqualTo(1));
                Cycle(sync);
                Assert.That(memory.TryRecallStar("fuxuan", epoch, id, proof, out _), Is.False);
                Assert.That(StarFormationLibrary.TryRecallPlan(memory, "fuxuan", epoch, id, proof, out _), Is.False);
                var updated = server.Call("GET");
                Assert.That(((JArray)updated["data"]["entries"]).Count, Is.Zero);
                Assert.That(((JArray)updated["data"]["coreFacts"]).Count, Is.EqualTo(2));
            }
            using (var server = new LocalBridge(root, folder))
            {
                var state = server.Call("GET");
                Assert.That(((JArray)state["data"]["entries"]).Count, Is.Zero);
                var create = Owner(state);
                create["starInk"] = Ink();
                server.Call("PUT", create);
                var sync = server.Connect(memory, epoch);
                Cycle(sync);
                var character = server.Call("POST", new JObject { ["packId"] = "firefly" }, "/v1/characters/select");
                memory.ReloadForCharacter("firefly", (int)character["characterEpoch"]);
                Cycle(sync);
                Assert.That(memory.MemoryCount, Is.Zero);
                var back = server.Call("POST", new JObject { ["packId"] = "fuxuan" }, "/v1/characters/select");
                memory.ReloadForCharacter("fuxuan", (int)back["characterEpoch"]);
                Cycle(sync);
                Assert.That(memory.MemoryCount, Is.EqualTo(1));
                memory.ClearMemories();
                Cycle(sync);
                Assert.That(((JArray)server.Call("GET")["data"]["entries"]).Count, Is.Zero);
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }
}
