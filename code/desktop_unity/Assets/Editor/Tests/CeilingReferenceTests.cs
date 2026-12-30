using System.Reflection;
using FuXuanPet.Core.M4;
using NUnit.Framework;

// The test fixture verifies the isolated input instrument, never how well
// the rendered avatar follows it. Reflection keeps the trial API non-public.
public sealed class CeilingReferenceTests
{
    static readonly System.Type Trial = typeof(Model3DRenderer)
        .GetNestedType("CeilingTrial", BindingFlags.NonPublic);
    static readonly MethodInfo At = Trial.GetMethod("At", BindingFlags.NonPublic | BindingFlags.Static);
    static readonly MethodInfo Condition = Trial.GetMethod("Condition", BindingFlags.NonPublic | BindingFlags.Instance);

    static M18Goal Goal(float seconds) => (M18Goal)Condition.Invoke(
        At.Invoke(null, new object[]{seconds}), null);

    [TestCase(2, 1)]
    [TestCase(50, -1)]
    [TestCase(103, 1)]
    public void SameChallengeIncludesPreparationBilateralPeakAndReturn(int onset, int side)
    {
        Assert.AreEqual(0f, Goal(onset).Reach);
        var prep = Goal(onset + .94f);
        Assert.Greater(prep.Bend, .20f);
        Assert.Less(prep.Lift, 0f);
        for (int tick = 15; tick <= 26; tick++)
        {
            var top = Goal(onset + tick * .25f);
            Assert.AreEqual(side, top.Side);
            Assert.Greater(top.Pair, .96f);
            Assert.AreEqual(1f, top.Lift, .00001f);
            Assert.AreEqual(1f, top.Spread, .00001f);
            Assert.AreEqual(1f, top.Reach, .00001f);
            Assert.Greater(top.Incline, 0f);
        }
        Assert.Greater(Goal(onset + 9).Reach, 0f);
        Assert.AreEqual(0f, Goal(onset + 11).Reach);
    }

    [Test]
    public void EntireTakeHasOnlyThreeBoutsAndNoStandingWristOutsideThem()
    {
        int bouts = 0;
        bool wasActive = false;
        for (int frame=0; frame<4500; frame++)
        {
            float t = frame / 30f;
            var goal = Goal(t); // M18Goal validates the complete condition.
            bool active = goal.Reach > 0;
            if (active && !wasActive) bouts++;
            if (!active) Assert.AreEqual(default(M18Goal), goal);
            else
            {
                Assert.IsTrue((t>2 && t<13) || (t>50 && t<61) || (t>103 && t<114));
                Assert.IsFalse(goal.Portable);
                Assert.Greater(goal.Incline, 0f);
            }
            wasActive = active;
        }
        Assert.AreEqual(3, bouts);
    }

    [Test]
    public void ZeroReachErasesAnOtherwiseValidStandingTorsoBid()
    {
        var goal = new M18Goal(new M18Plan { Reach=0, Bend=.23f, Incline=.41f });
        Assert.AreEqual(default(M18Goal), goal);
    }
}
