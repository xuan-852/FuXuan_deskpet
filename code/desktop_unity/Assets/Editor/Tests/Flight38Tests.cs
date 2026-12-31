#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public sealed class Flight38Tests
{
    static int Sample(float t, int variant, out Flight38.Light a, out Flight38.Light b) =>
        Flight38.Sample(t, variant, out a, out b);

    static Vector3 Position(float t, int variant, out Flight38.Light light)
    {
        Assert.Greater(Sample(t, variant, out light, out _), 0, $"no light at {t}");
        return light.Position;
    }

    static void AssertFinite(in Flight38.Light l, string ctx)
    {
        Assert.IsFalse(float.IsNaN(l.Position.x) || float.IsNaN(l.Position.y) || float.IsNaN(l.Position.z) ||
                       float.IsInfinity(l.Position.x) || float.IsInfinity(l.Position.y) || float.IsInfinity(l.Position.z),
            ctx + " position must be finite");
    }

    [Test]
    public void ReturnCountsSentinelIdsBoundsAndOutOfRangeAreValid()
    {
        foreach (int variant in new[] { 0, 1, 2, 99 })
        {
            for (int i = -20; i <= 1620; i++)
            {
                float t = i * .1f;
                int n = Sample(t, variant, out var a, out var b);
                Assert.IsTrue(n == 0 || n == 1 || n == 2, $"variant={variant} t={t}: count must be 0/1/2, got {n}");
                if (n < 2) Assert.AreEqual(-1, b.Id, $"t={t} v={variant}: unused b must carry sentinel Id=-1");
                if (n == 0)
                {
                    Assert.AreEqual(-1, a.Id, $"t={t} v={variant}: count=0 sentinel a Id=-1");
                    Assert.AreEqual(Vector3.zero, a.Position);
                }
                if (n >= 1)
                {
                    Assert.GreaterOrEqual(a.Id, 1);
                    AssertFinite(a, $"v={variant} t={t}");
                    Assert.LessOrEqual(Mathf.Abs(a.Position.x), 1.2f);
                    Assert.LessOrEqual(a.Position.y, 1.0f);
                }
                if (n == 2)
                {
                    Assert.GreaterOrEqual(b.Id, 1);
                    Assert.AreNotEqual(a.Id, b.Id, "two simultaneous lights must have distinct Ids");
                    Assert.Greater(Vector3.Distance(a.Position, b.Position), .15f, "dual targets must not overlap");
                }
            }
        }

        foreach (float tOut in new[] { -0.001f, 160.001f, -10f, 200f })
        {
            Assert.AreEqual(0, Sample(tOut, 0, out _, out _));
            Assert.AreEqual(0, Sample(tOut, 1, out _, out _));
        }
        Assert.AreEqual(0, Sample(0f, 2, out var z1, out var z2));
        Assert.AreEqual(-1, z1.Id);
        Assert.AreEqual(-1, z2.Id);
    }

    [Test]
    public void FirstThirtySecondsApproachPalmReverseDirectionAwayAndVanish()
    {
        for (float t = 0f; t < 1f; t += .25f) Assert.AreEqual(0, Sample(t, 0, out _, out _));
        for (float t = 1f; t < 28f; t += .5f)
        {
            int n = Sample(t, 0, out var a, out _);
            Assert.AreEqual(1, n);
            Assert.AreEqual(1, a.Id, "Id=1 must stay one continuous target through 0..28s");
        }

        Vector3 early = Position(2f, 0, out _);
        Vector3 palm = Position(6f, 0, out _);
        Assert.Less(palm.x, early.x - .2f, "approaches right palm from far right (x decreasing)");
        Assert.Greater(palm.x, .12f);
        Assert.Less(palm.x, .4f);
        Assert.Greater(palm.y, -.22f);
        Assert.Less(palm.y, .10f);
        Assert.Greater(palm.z, .18f);
        Assert.Less(palm.z, .36f);

        Vector3 turnStart = Position(9f, 0, out _);
        Vector3 turnMid = Position(12f, 0, out _);
        Vector3 far = Position(25f, 0, out _);
        Assert.Greater(turnMid.x, turnStart.x + .05f, "turns from leftward palm approach into rightward flight");
        Assert.Greater(turnMid.y, turnStart.y + .02f, "also turns upward");
        Assert.Greater(far.x, Position(14f, 0, out _).x, "moves away to far region");
        Assert.Greater(Vector3.Distance(far, palm), Vector3.Distance(turnStart, palm), "distance from palm grows in away phase");

        for (float t = 28f; t < 30f; t += .25f) Assert.AreEqual(0, Sample(t, 0, out _, out _), "vanishes inside 0..30s and stays gone until 30s");
    }

    [Test]
    public void FixedIdsAreContinuousAndNeverReusedAcrossAllVariants()
    {
        foreach (int variant in new[] { 0, 1 })
        {
            var retired = new HashSet<int>();
            var activePrev = new Dictionary<int, Vector3>();
            float maxSameIdStep = 0f;
            const float dt = .05f;
            for (int step = 0; step <= 3200; step++)
            {
                float t = step * dt;
                int n = Sample(t, variant, out var a, out var b);
                var nowIds = new HashSet<int>();
                if (n >= 1) nowIds.Add(a.Id);
                if (n >= 2) nowIds.Add(b.Id);

                foreach (int prevId in activePrev.Keys)
                    if (!nowIds.Contains(prevId)) retired.Add(prevId);

                if (n >= 1)
                {
                    Assert.IsFalse(retired.Contains(a.Id), $"v={variant} t={t}: Id={a.Id} reused after retirement");
                    if (activePrev.TryGetValue(a.Id, out var prevPos))
                    {
                        float d = Vector3.Distance(prevPos, a.Position);
                        maxSameIdStep = Mathf.Max(maxSameIdStep, d);
                        Assert.Less(d, .08f, $"v={variant} t={t}: same Id={a.Id} position must be continuous (d={d:F3}m)");
                    }
                }
                if (n == 2)
                {
                    Assert.IsFalse(retired.Contains(b.Id));
                    if (activePrev.TryGetValue(b.Id, out var prevPosB))
                    {
                        float d = Vector3.Distance(prevPosB, b.Position);
                        maxSameIdStep = Mathf.Max(maxSameIdStep, d);
                        Assert.Less(d, .08f);
                    }
                }

                activePrev.Clear();
                if (n >= 1) activePrev[a.Id] = a.Position;
                if (n >= 2) activePrev[b.Id] = b.Position;
            }
            TestContext.Out.WriteLine($"[Flight38] variant={variant} max same-Id step at dt={dt}s: {maxSameIdStep:F4} m");
        }

        // Explicit instantaneous target switch: new Id + large position jump is allowed only across different Ids.
        int nBefore = Sample(116.99f, 0, out var b10, out _);
        int nAt = Sample(117f, 0, out var b11, out _);
        Assert.AreEqual(1, nBefore);
        Assert.AreEqual(1, nAt);
        Assert.AreEqual(10, b10.Id);
        Assert.AreEqual(11, b11.Id);
        Assert.Greater(Vector3.Distance(b10.Position, b11.Position), .4f);
    }

    [Test]
    public void MidFlightReversalKeepsSameIdAndContinuousPosition()
    {
        Vector3 pBefore = Position(71.5f, 0, out var b1);
        Vector3 pKink = Position(72f, 0, out var bk);
        Vector3 pAfter = Position(73f, 0, out var b2);
        Assert.AreEqual(5, b1.Id);
        Assert.AreEqual(5, bk.Id);
        Assert.AreEqual(5, b2.Id);
        Assert.Greater(pKink.x, pBefore.x, "before 72s moving right (+x)");
        Assert.Less(pAfter.x, pKink.x, "after 72s moving left (-x): mid-flight direction change");
        Assert.Less(Vector3.Distance(pKink, pBefore), .08f, "position continuous across reversal knot");
    }

    [Test]
    public void VariantOneMatchesVariantZeroBeforeTenThenDivergesContinuouslyAndMirrorsAfter28()
    {
        for (int i = 0; i <= 199; i++)
        {
            float t = i * .05f; // [0, 9.95]
            int n0 = Sample(t, 0, out var a0, out var b0);
            int n1 = Sample(t, 1, out var a1, out var b1);
            Assert.AreEqual(n0, n1);
            Assert.AreEqual(a0.Id, a1.Id);
            Assert.AreEqual(b0.Id, b1.Id);
            Assert.AreEqual(a0.Position.x, a1.Position.x, 0f);
            Assert.AreEqual(a0.Position.y, a1.Position.y, 0f);
            Assert.AreEqual(a0.Position.z, a1.Position.z, 0f);
        }

        // Continuous branch point at t=10 on the same Id=1.
        Vector3 pre10 = Position(9.999f, 1, out var preL);
        Vector3 at10 = Position(10f, 1, out var atL);
        Assert.AreEqual(preL.Id, atL.Id);
        Assert.AreEqual(1, atL.Id);
        Assert.Less(Vector3.Distance(pre10, at10), .01f, "counterfactual branch must not teleport at t=10");

        // Diverged direction at t=20 (same Id, separated positions).
        int n20_0 = Sample(20f, 0, out var c0, out _);
        int n20_1 = Sample(20f, 1, out var c1, out _);
        Assert.AreEqual(1, n20_0);
        Assert.AreEqual(1, n20_1);
        Assert.AreEqual(c0.Id, c1.Id);
        Assert.Greater(c0.Position.y, c1.Position.y + .3f, "main flies up-right, counterfactual flies down-right");
        Assert.Greater(Vector3.Distance(c0.Position, c1.Position), .3f);

        // t >= 28 left/right mirror of main.
        for (float t = 28f; t <= 160f; t += .5f)
        {
            int n0 = Sample(t, 0, out var m0, out var mb0);
            int n1 = Sample(t, 1, out var m1, out var mb1);
            Assert.AreEqual(n0, n1, $"mirror count mismatch at t={t}");
            Assert.AreEqual(m0.Id, m1.Id);
            Assert.AreEqual(mb0.Id, mb1.Id);
            if (n0 >= 1)
            {
                Assert.AreEqual(-m0.Position.x, m1.Position.x, 0f);
                Assert.AreEqual(m0.Position.y, m1.Position.y, 0f);
                Assert.AreEqual(m0.Position.z, m1.Position.z, 0f);
            }
        }
    }

    [Test]
    public void PassiveDualOutOfBoundsAndSpeedContrastSegmentsAreReadable()
    {
        // Passive stationary [56,68): exact constant position.
        Vector3 s0 = Position(56f, 0, out var sa);
        int idStatic = sa.Id;
        for (float t = 56f; t < 68f; t += .3f)
        {
            int n = Sample(t, 0, out var s, out _);
            Assert.AreEqual(1, n);
            Assert.AreEqual(idStatic, s.Id);
            Assert.AreEqual(s0.x, s.Position.x, 0f);
            Assert.AreEqual(s0.y, s.Position.y, 0f);
            Assert.AreEqual(s0.z, s.Position.z, 0f);
        }

        // Dual targets [96,114): two distinct simultaneous lights, stable left/right order in a/b, wide separation.
        float minSep = float.MaxValue;
        for (float t = 96f; t < 114f; t += .25f)
        {
            int n = Sample(t, 0, out var a, out var b);
            Assert.AreEqual(2, n);
            Assert.AreEqual(8, a.Id);
            Assert.AreEqual(9, b.Id);
            Assert.Less(a.Position.x, 0f);
            Assert.Greater(b.Position.x, 0f);
            minSep = Mathf.Min(minSep, Vector3.Distance(a.Position, b.Position));
        }
        Assert.Greater(minSep, .3f, "dual targets stay well separated");

        // Out-of-bounds high [82,89) and far lateral [89,96).
        for (float t = 82.1f; t < 89f; t += 1f)
        {
            int n = Sample(t, 0, out var a, out _);
            Assert.AreEqual(1, n);
            Assert.Greater(a.Position.y, .65f, "high out-of-bounds light above max y=.6");
        }
        for (float t = 89.1f; t < 96f; t += 1f)
        {
            int n = Sample(t, 0, out var a, out _);
            Assert.AreEqual(1, n);
            Assert.Greater(Mathf.Abs(a.Position.x), .8f, "far lateral out-of-bounds light beyond |x|=.78");
        }

        // Speed contrast: slow left approach [30,38) vs fast dive [44,46.2).
        Vector3 slow0 = Position(30f, 0, out var sl0);
        Vector3 slow1 = Position(38f, 0, out var sl1);
        Vector3 fast0 = Position(44f, 0, out var fa0);
        Vector3 fast1 = Position(46.2f, 0, out var fa1);
        float slowChordSpeed = Vector3.Distance(slow0, slow1) / 8f;
        float fastChordSpeed = Vector3.Distance(fast0, fast1) / 2.2f;
        TestContext.Out.WriteLine($"[Flight38] slow chord speed={slowChordSpeed:F3} m/s, fast chord speed={fastChordSpeed:F3} m/s, minDualSep={minSep:F3} m");
        Assert.Greater(fastChordSpeed, slowChordSpeed * 2.5f);

        // Empty recovery tail [150,160].
        for (float t = 150f; t <= 160f; t += 1f) Assert.AreEqual(0, Sample(t, 0, out _, out _));
    }
}
#endif
