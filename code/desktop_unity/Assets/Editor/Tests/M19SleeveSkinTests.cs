#if FX_DAILY || UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public sealed class M19SleeveSkinTests
{
    static readonly M19SkinFace Patch = new M19SkinFace(Vector3.zero, Vector3.right, Vector3.up);

    [Test]
    public void VertexDistanceIsToFiniteFaceIncludingEdgesAndCorners()
    {
        Assert.That(Patch.PointSq(new Vector3(.3f, .4f, .1f)), Is.EqualTo(.01f).Within(1e-6f));
        Assert.That(Patch.PointSq(new Vector3(1, 1, 0)), Is.EqualTo(.5f).Within(1e-6f));
        Assert.That(Patch.PointSq(new Vector3(-2, -1, 0)), Is.EqualTo(5f).Within(1e-6f));
        var collapsed = new M19SkinFace(Vector3.zero, Vector3.up, Vector3.up);
        Assert.That(collapsed.PointSq(Vector3.one), Is.EqualTo(2f).Within(1e-6f));
    }

    [Test]
    public void TransverseCrossingIsSymmetricEvenWhenTheVerticesAreFarAway()
    {
        var cut = new M19SkinFace(new Vector3(.3f, .2f, -1f),
            new Vector3(.3f, .2f, 1f), new Vector3(1.2f, .3f, 1f));
        Assert.That(Patch.Crosses(cut), Is.True);
        Assert.That(cut.Crosses(Patch), Is.True);
        var reverse = new M19SkinFace(cut.C, cut.B, cut.A);
        Assert.That(reverse.Crosses(Patch), Is.True);
    }

    [Test]
    public void TangencyCoplanarSeamsAndSeparateTrianglesDoNotReportCuts()
    {
        var tangent = new M19SkinFace(new Vector3(.3f, .2f, 0), Vector3.forward, Vector3.one);
        var separate = new M19SkinFace(new Vector3(.8f, .8f, -1),
            new Vector3(.8f, .8f, 1), new Vector3(2, 1, 1));
        Assert.That(Patch.Crosses(tangent), Is.False);
        Assert.That(Patch.Crosses(Patch), Is.False);
        Assert.That(Patch.Crosses(separate), Is.False);
    }
}
#endif
