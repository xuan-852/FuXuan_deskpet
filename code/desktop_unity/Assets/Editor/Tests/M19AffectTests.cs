using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class M19AffectTests
{
    [TestCase("miss")]
    [TestCase("escaped")]
    [TestCase("abandoned")]
    [TestCase("blocked")]
    public void ASetbackOutlastsReleaseButDecays(string result)
    {
        var a = new M19Affect();
        a.Assess(new M18Plan { Result = result }, true);
        float initial = a.Concern;
        Assert.That(initial, Is.GreaterThan(0));
        for (int i = 0; i < 30; i++) a.Step(1f / 30, 0);
        Assert.That(a.Concern, Is.InRange(.1f, initial - .01f));
        Assert.AreEqual(0, a.Satisfaction);
        for (int i = 0; i < 300; i++) a.Step(1f / 30, 0);
        Assert.Less(a.Concern,.01f);
    }

    [Test]
    public void ARevisionIsNotAReward()
    {
        var a = new M19Affect();
        a.Assess(new M18Plan { Revision = "assist", RevisionProgress = .42f }, true);
        Assert.Greater(a.Resolve, .50f);
        Assert.AreEqual(0, a.Satisfaction);
        a.Impact(.8f, false, -1);
        Assert.AreEqual(0, a.Satisfaction);
        Assert.Greater(a.Uncertainty, .5f);
        a.Impact(.8f, true, 1);
        Assert.Greater(a.Satisfaction, .5f);
        Assert.AreEqual(0, a.Warmth);
        a.Step(.05f, .4f);
        Assert.That(a.Warmth, Is.InRange(.001f, a.Satisfaction));
    }

    [TestCase("cancelled")]
    [TestCase("revoked")]
    [TestCase("busy")]
    [TestCase("interrupted")]
    public void HandoverReleasesEveryChannel(string stop)
    {
        var a = new M19Affect();
        a.Assess(new M18Plan { Result = "escaped" }, true);
        a.Impact(.8f, true, -1);
        a.Step(.1f, .5f);
        a.Assess(new M18Plan { Result = stop }, true);
        Assert.AreEqual(0, a.Satisfaction + a.Inquiry + a.Warmth + a.Concern + a.Focus + a.Resolve + a.Uncertainty);
        a.Impact(.5f, true, 1);
        a.Assess(default, false);
        Assert.AreEqual(0, a.Satisfaction);
    }

    [Test]
    public void RecheckingRequiresVisibilityAndNoCompetingTarget()
    {
        var a = new M19Affect();
        a.Impact(.8f, false, 1);
        Assert.IsTrue(a.CanLookAgain(default, true));
        Assert.IsFalse(a.CanLookAgain(default, false));
        Assert.IsFalse(a.CanLookAgain(new M18Plan { Look = M18Focus.Cue }, true));
        Assert.IsFalse(a.CanLookAgain(new M18Plan { Reach = .55f }, true));
        Assert.IsFalse(a.CanLookAgain(new M18Plan { Step = .1f }, true));
        for (int i = 0; i < 60; ++i) a.Step(1f / 30, .2f);
        Assert.IsFalse(a.CanLookAgain(default, true));
    }

    [Test]
    public void DurationDoesNotDependOnPresentationRate()
    {
        var a = new M19Affect();
        var b = new M19Affect();
        foreach (var face in new[] { a, b })
        {
            face.Impact(.5f, true, 1);
            face.Assess(new M18Plan { Result = "miss" }, true);
        }
        for (int i = 0; i < 15; ++i) a.Step(1f / 15, .1f);
        for (int i = 0; i < 60; ++i) b.Step(1f / 60, .1f);
        Assert.AreEqual(a.Concern, b.Concern, .0001f);
        Assert.AreEqual(a.Satisfaction, b.Satisfaction, .0001f);
        Assert.AreEqual(a.Warmth, b.Warmth, .003f);
    }
}
