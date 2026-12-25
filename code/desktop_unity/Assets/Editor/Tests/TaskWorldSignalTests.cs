#if UNITY_EDITOR
using FuXuanPet.Core.Continuum;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public class TaskWorldSignalTests
{
    [Test]
    public void FromJsonNormalizesUnknownAndClampsScalars()
    {
        var json = new JObject
        {
            ["state"] = "mystery",
            ["level"] = 9.0,
            ["alpha"] = -3.0,
            ["command"] = "should-never-be-stored",
        };
        var signal = TaskWorldSignal.FromJson(json);
        Assert.AreEqual("idle", signal.state);
        Assert.AreEqual(1f, signal.level, 1e-4f);
        Assert.AreEqual(0f, signal.alpha, 1e-4f);
        Assert.IsNull(signal.taskId);

        var approval = TaskWorldSignal.FromJson(new JObject { ["state"] = "awaiting-approval", ["alpha"] = 1.0 });
        Assert.IsTrue(approval.GlowColor().r > 0.9f);
    }

    [Test]
    public void FreshnessFadesAfterTwoSecondsAndDropsToZeroByMaxAge()
    {
        var signal = new TaskWorldSignal { alpha = 1f };
        Assert.AreEqual(1f, signal.FreshnessAlpha(1.5f), 1e-3f);
        Assert.AreEqual(0.5f, signal.FreshnessAlpha(2.25f), 1e-3f);
        Assert.AreEqual(0f, signal.FreshnessAlpha(2.5f), 1e-3f);
        Assert.AreEqual(0f, signal.FreshnessAlpha(-0.1f), 1e-3f);
    }

    [Test]
    public void FailedStateNeverPaintsGoldEvenWithGoldTone()
    {
        var failed = TaskWorldSignal.FromJson(new JObject { ["state"] = "failed", ["tone"] = "gold", ["alpha"] = 1.0 });
        Color c = failed.GlowColor();
        Assert.IsTrue(c.r > 0.8f && c.g < 0.4f, "failed seal must stay ember-red regardless of tone hint");
        Assert.AreEqual("done", TaskWorldSignal.NormalizeState("done"));
    }
}
#endif
