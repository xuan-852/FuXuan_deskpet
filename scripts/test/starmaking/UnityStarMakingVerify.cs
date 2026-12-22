using System;
using System.Collections.Generic;
using UnityEngine;
using FuXuanPet.StarMaking;

namespace FuXuanPet.StarMaking.Tests
{
    public static class UnityStarMakingVerifyRunner
    {
        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("ASSERTION FAILED: " + msg);
        }

        private static void Test01_StrictJsonParserAndUnsafeRejection()
        {
            string goodJson = @"{
              ""title"": ""测试星图"",
              ""narration"": ""三轴纵深验证"",
              ""mutationSummary"": """",
              ""compositionBias"": ""layered-depth"",
              ""whitespaceRatio"": 0.45,
              ""nodes"": [
                { ""id"": ""n1"", ""op"": ""add"", ""label"": ""主星"", ""form"": ""core-star"", ""tier"": ""primary"", ""material"": ""starlight-solid"", ""tone"": ""gold"", ""pos"": [0.0, 0.1, -0.35], ""scale"": [0.28, 0.28, 0.28], ""rotDeg"": [12, 20, 0], ""birthOrder"": 0 },
                { ""id"": ""n2"", ""op"": ""add"", ""label"": ""深环"", ""form"": ""ring"", ""tier"": ""ambient"", ""material"": ""translucent-veil"", ""tone"": ""violet"", ""pos"": [0.2, -0.1, 0.40], ""scale"": [0.45, 0.45, 0.45], ""rotDeg"": [30, -15, 5], ""birthOrder"": 1 }
              ],
              ""edges"": [
                { ""id"": ""e1"", ""from"": ""n1"", ""to"": ""n2"", ""relation"": ""orbit"", ""weight"": 0.8, ""arcLift"": 0.12, ""pulseSpeed"": 1.2 }
              ],
              ""phases"": [
                { ""step"": 1, ""title"": ""起阵"", ""focusNodeIds"": [""n1""], ""highlightEdgeIds"": [""e1""], ""gestureHint"": ""weave"", ""durationSec"": 2.0 }
              ]
            }";

            StarSceneSpec spec;
            string code, msg;
            Assert(StarSceneValidator.TryParseAndValidate(goodJson, null, out spec, out code, out msg), "valid json failed: " + msg);
            Assert(spec.Nodes.Count == 2 && spec.Edges.Count == 1 && spec.Phases.Count == 1, "counts mismatch");

            string unsafeJson = goodJson.Replace("三轴纵深验证", "<script>alert(1)</script>");
            Assert(!StarSceneValidator.TryParseAndValidate(unsafeJson, null, out spec, out code, out msg), "unsafe must fail");
            Assert(code == "UNSAFE_PAYLOAD", "expected UNSAFE_PAYLOAD, got " + code);

            string outOfBoundsJson = goodJson.Replace("-0.35", "-2.5");
            Assert(!StarSceneValidator.TryParseAndValidate(outOfBoundsJson, null, out spec, out code, out msg), "oob must fail");
            Assert(code == "INVALID_MODEL_OUTPUT", "expected INVALID_MODEL_OUTPUT, got " + code);
        }

        private static void Test02_ProceduralMeshesAllForms()
        {
            Array forms = Enum.GetValues(typeof(StarFormKind));
            foreach (object obj in forms)
            {
                StarFormKind form = (StarFormKind)obj;
                Mesh m = StarMakingProceduralMeshes.BuildFormMesh(form);
                Assert(m != null && m.vertexCount > 0, "empty mesh for " + form);
                UnityEngine.Object.Destroy(m);
            }
        }

        private static void Test03_FollowUpMorphFocusHintAndEpochPreemption()
        {
            StarMakingStageController controller = new StarMakingStageController();
            string code, msg;

            string initial = @"{
              ""title"": ""初态"",
              ""narration"": ""初态构筑"",
              ""nodes"": [
                { ""id"": ""n1"", ""op"": ""add"", ""label"": ""核"", ""form"": ""core-star"", ""tier"": ""primary"", ""material"": ""starlight-solid"", ""tone"": ""gold"", ""pos"": [-0.3, 0.0, -0.3], ""scale"": [0.25, 0.25, 0.25], ""rotDeg"": [0,0,0], ""birthOrder"": 0 },
                { ""id"": ""n2"", ""op"": ""add"", ""label"": ""伴星"", ""form"": ""orb"", ""tier"": ""secondary"", ""material"": ""prism-glass"", ""tone"": ""jade"", ""pos"": [0.3, 0.1, 0.2], ""scale"": [0.16, 0.16, 0.16], ""rotDeg"": [0,0,0], ""birthOrder"": 1 }
              ],
              ""edges"": [ { ""id"": ""e1"", ""from"": ""n1"", ""to"": ""n2"", ""relation"": ""flow"", ""weight"": 0.7, ""arcLift"": 0.1, ""pulseSpeed"": 1.0 } ],
              ""phases"": [ { ""step"": 1, ""title"": ""观核"", ""focusNodeIds"": [""n1""], ""highlightEdgeIds"": [""e1""], ""gestureHint"": ""gather"", ""durationSec"": 2.0 } ]
            }";

            Assert(controller.TryApplyJson(initial, 10, 100.0, out code, out msg), "initial apply: " + msg);
            for (int f = 0; f < 10; f++) controller.Step(0.05f, 10, 100.0 + (f + 1) * 0.05);
            Vector3 focus1;
            StarGestureHint hint1;
            float strength1;
            Assert(controller.TryGetCharacterFocusHint(out focus1, out hint1, out strength1), "focus available");
            Assert(strength1 > 0.5f && hint1 == StarGestureHint.Gather, "focus strength & hint valid");

            // Follow-up morphs n1 to right side, removes n2, adds n3
            string follow = @"{
              ""title"": ""演化态"",
              ""narration"": ""右移改造"",
              ""mutationSummary"": ""核心移向右侧并展开外环"",
              ""nodes"": [
                { ""id"": ""n1"", ""op"": ""morph"", ""label"": ""核"", ""form"": ""core-star"", ""tier"": ""primary"", ""material"": ""starlight-solid"", ""tone"": ""amber"", ""pos"": [0.35, 0.2, -0.2], ""scale"": [0.3, 0.3, 0.3], ""rotDeg"": [15,0,0], ""birthOrder"": 0 },
                { ""id"": ""n3"", ""op"": ""add"", ""label"": ""新环"", ""form"": ""ring"", ""tier"": ""secondary"", ""material"": ""wire-filigree"", ""tone"": ""rose"", ""pos"": [0.35, 0.2, 0.15], ""scale"": [0.42, 0.42, 0.42], ""rotDeg"": [30,10,0], ""birthOrder"": 1 }
              ],
              ""edges"": [ { ""id"": ""e2"", ""from"": ""n1"", ""to"": ""n3"", ""relation"": ""orbit"", ""weight"": 0.85, ""arcLift"": 0.1, ""pulseSpeed"": 1.4 } ],
              ""phases"": [ { ""step"": 1, ""title"": ""转衡"", ""focusNodeIds"": [""n3""], ""highlightEdgeIds"": [""e2""], ""gestureHint"": ""balance"", ""durationSec"": 2.0 } ]
            }";

            // Stale epoch rejected explicitly
            Assert(!controller.TryApplyJson(follow, 9, 100.7, out code, out msg) && code == "STALE_EPOCH", "stale epoch rejected");

            Assert(controller.TryApplyJson(follow, 11, 100.8, out code, out msg), "follow apply: " + msg);
            for (int f = 0; f < 12; f++) controller.Step(0.05f, 11, 100.8 + (f + 1) * 0.05);
            Assert(controller.Nodes.Count == 2, "removed node finished dissolving leaving 2 alive nodes");

            // Host ControlEpoch advances to 12 -> smoothly dissolves to Idle
            controller.Step(0.05f, 12, 101.65);
            Assert(controller.Lifecycle == StarStageLifecycle.Dissolving, "epoch change triggers Dissolving");
            for (int i = 0; i < 12; i++) controller.Step(0.05f, 12, 101.70 + i * 0.05);
            Assert(controller.Lifecycle == StarStageLifecycle.Idle && controller.MasterPresence == 0f, "smoothly dissolved to Idle");

            // Renderer exercises instantiate & clean dispose under shim
            using (StarMakingRenderer renderer = new StarMakingRenderer(30))
            {
                renderer.Render(controller, new Vector3(0f, -200f, 0f), Vector3.forward);
            }
        }

        public static int Main()
        {
            List<KeyValuePair<string, Action>> tests = new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>("01_StrictJsonParserAndUnsafeRejection", Test01_StrictJsonParserAndUnsafeRejection),
                new KeyValuePair<string, Action>("02_ProceduralMeshesAllForms", Test02_ProceduralMeshesAllForms),
                new KeyValuePair<string, Action>("03_FollowUpMorphFocusHintAndEpochPreemption", Test03_FollowUpMorphFocusHintAndEpochPreemption)
            };
            int passed = 0, failed = 0;
            foreach (KeyValuePair<string, Action> item in tests)
            {
                try
                {
                    item.Value();
                    Console.WriteLine("PASS: " + item.Key);
                    passed++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("FAIL: " + item.Key + " -> " + ex.Message);
                    failed++;
                }
            }
            Console.WriteLine(string.Format("SUMMARY: passed={0}, failed={1}, total={2}", passed, failed, tests.Count));
            return failed == 0 ? 0 : 1;
        }
    }
}
