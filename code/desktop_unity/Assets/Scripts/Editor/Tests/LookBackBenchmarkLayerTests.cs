using NUnit.Framework;
using UnityEngine;

public class LookBackBenchmarkLayerTests
{
    [Test]
    public void DefaultSpecLoadsAndSeparatesEyesBeforeHeadTurn()
    {
        LookBackBenchmarkLayer.BenchmarkSpec spec = LookBackBenchmarkLayer.LoadDefaultSpec();
        Assert.NotNull(spec, "Expected Resources/M2/LookBackRefSpec.json to load");
        Assert.AreEqual("fuxuan-lookback-ref-v1", spec.schema);
        Assert.GreaterOrEqual(spec.durationSec, 2.5f);
        Assert.NotNull(spec.captureBeats);
        Assert.AreEqual(3, spec.captureBeats.Length);

        var observe = LookBackBenchmarkLayer.Evaluate(spec, 0.00f);
        var heard = LookBackBenchmarkLayer.Evaluate(spec, spec.captureBeats[1].timeSec);
        var held = LookBackBenchmarkLayer.Evaluate(spec, 0.36f);
        var settled = LookBackBenchmarkLayer.Evaluate(spec, spec.captureBeats[2].timeSec);
        var done = LookBackBenchmarkLayer.Evaluate(spec, spec.durationSec);

        Assert.AreEqual(0f, observe.Weight, "Starting the reference preserves the incoming pose");
        Assert.Less(observe.EyeDeg.x, 0f);
        Assert.Less(observe.HeadDeg.y, -5f);

        Assert.Greater(heard.EyeDeg.x, 10f);
        Assert.Less(heard.HeadDeg.y, -5f);
        Assert.AreEqual(observe.ChestDeg, heard.ChestDeg);
        Assert.AreEqual(heard.HeadDeg, held.HeadDeg);
        Assert.AreEqual(heard.ChestDeg, held.ChestDeg);

        Assert.Greater(settled.HeadDeg.y, 0f);
        Assert.Greater(settled.ChestDeg.y, 0f);
        Assert.Less(settled.RightHandDeg.z, 0f);
        Assert.Greater(Mathf.Abs(settled.LeftFingerCurlDeg - settled.RightFingerCurlDeg), 5f);

        // Beat 4 (end): cleanly settles back to neutral weight 0
        Assert.LessOrEqual(done.Weight, 0.001f);
    }

    [Test]
    public void LayerInterruptsSmoothlyOnDialogueTurnAndYieldsImmediatelyOnGrab()
    {
        var go = new GameObject("LookBackTestHost");
        try
        {
            var layer = go.AddComponent<LookBackBenchmarkLayer>();
            layer.Bind(null);
            Assert.IsTrue(layer.StartReference(dialogueTurn: 1));
            Assert.IsTrue(layer.IsActive);

            // Advance past Beat 0 and Beat 1 (0.25s: head starting, shoulder not settled)
            for (int i = 0; i < 15; i++)
                layer.Step(1f / 60f);

            int capturedCount = 0;
            while (layer.TryConsumeKeyframeCapture(out _)) capturedCount++;
            Assert.GreaterOrEqual(capturedCount, 2, "Expected observe + heard keyframe captures by 0.25s");

            // Same-Epoch second F8 interrupt increments dialogueTurn and smoothly blends out
            Assert.IsTrue(layer.InterruptByDialogueTurn(newTurn: 2, fadeOutSec: 0.20f));
            Assert.AreEqual(2, layer.ActiveDialogueTurn);
            Assert.IsTrue(layer.IsActive);
            layer.Step(0.05f);
            float fadingWeight = layer.LastSample.Weight;
            Assert.IsFalse(layer.InterruptByDialogueTurn(3, fadeOutSec: 0.20f), "A newer turn keeps the current fade");
            Assert.AreEqual(3, layer.ActiveDialogueTurn);
            layer.Step(0.05f);
            Assert.Less(layer.LastSample.Weight, fadingWeight);

            for (int i = 0; i < 15; i++)
                layer.Step(1f / 60f);
            Assert.IsFalse(layer.IsActive, "Expected smooth fade-out to complete cleanly");

            // Immediate grab preemption
            Assert.IsTrue(layer.StartReference(dialogueTurn: 4));
            layer.Step(0.15f);
            layer.CancelImmediate("grab");
            Assert.IsFalse(layer.IsActive, "Expected immediate yield on grab");
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void BenchmarkEyeOverrideSurvivesMicroLifeAndZeroDamping()
    {
        var root = new GameObject("LookAtHost");
        var head = new GameObject("頭");
        var leftEye = new GameObject("目.L");
        var rightEye = new GameObject("目.R");
        head.transform.SetParent(root.transform, false);
        leftEye.transform.SetParent(head.transform, false);
        rightEye.transform.SetParent(head.transform, false);
        try
        {
            var lookAt = root.AddComponent<FuXuanLookAtController>();
            lookAt.Initialize(root, null);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(FuXuanLookAtController).GetMethod("BindMicroLifeEyes", flags)
                .Invoke(lookAt, new object[] { leftEye.transform, rightEye.transform });

            // Simulate renderer setting damping=0 and MicroLife writing conflicting eye offset in Order 8
            lookAt.SetDampingWeight(0f);
            typeof(FuXuanLookAtController).GetMethod("SetMicroLifeEyeOffset", flags)
                .Invoke(lookAt, new object[] { true, new Vector2(-9f, -4f) });
            lookAt.SetBenchmarkEyeOverride(true, new Vector2(16f, -2f), suppressBody: true);

            var lateUpdate = typeof(FuXuanLookAtController).GetMethod("LateUpdate", flags);
            Assert.NotNull(lateUpdate);
            lateUpdate.Invoke(lookAt, null);

            Assert.IsTrue(lookAt.BenchmarkEyeOwned);
            Assert.AreEqual(16f, lookAt.CurrentEyeAnglesDeg.x, 1e-3f);
            Assert.AreEqual(-2f, lookAt.CurrentEyeAnglesDeg.y, 1e-3f);
            Assert.AreEqual(0f, lookAt.CurrentHeadAnglesDeg.x, 1e-3f);
            Assert.AreEqual(0f, lookAt.CurrentChestAnglesDeg.x, 1e-3f);

            lookAt.SetBenchmarkEyeOverride(true, new Vector2(16f, -2f), weight: 0.5f);
            lateUpdate.Invoke(lookAt, null);
            Assert.AreEqual(8f, lookAt.CurrentEyeAnglesDeg.x, 1e-3f);
            Assert.AreEqual(-1f, lookAt.CurrentEyeAnglesDeg.y, 1e-3f);

            // Releasing benchmark override cleanly restores MicroLife/LookAt ownership
            lookAt.SetBenchmarkEyeOverride(false, Vector2.zero, suppressBody: false);
            Assert.IsFalse(lookAt.BenchmarkEyeOwned);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
