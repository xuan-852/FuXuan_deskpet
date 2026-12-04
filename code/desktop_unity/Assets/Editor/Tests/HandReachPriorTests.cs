using NUnit.Framework;
using UnityEngine;

public class HandReachPriorTests
{
    [Test]
    public void LearnedPathsDifferWithStyleAndKeepBothEndpoints()
    {
        var prior = HandReachPrior.LoadDefault();
        Assert.That(prior, Is.Not.Null);
        var start = new Vector3(.18f, 1.0f, .05f);
        var end = new Vector3(.23f, 1.24f, .22f);
        var styleA = new Vector2(-1f, .3f);
        var styleB = new Vector2(1f, -.3f);
        Vector3 Path(float phase, Vector2 style) =>
            prior.Evaluate(start, end, Vector3.right, Vector3.forward, phase, style);
        Assert.That(Path(0f, styleA), Is.EqualTo(start));
        Assert.That(Vector3.Distance(Path(1f, styleB), end), Is.LessThan(1e-6f));
        Assert.That(Vector3.Distance(Path(.5f, styleA), Path(.5f, styleB)), Is.GreaterThan(.004f));
        Assert.That(Path(.5f, styleA), Is.EqualTo(Path(.5f, styleA)));
        Assert.That(Vector3.Distance(Path(.01f, styleA), Vector3.Lerp(start, end, .01f)), Is.LessThan(.001f));
        Assert.That(Vector3.Distance(Path(.99f, styleA), Vector3.Lerp(start, end, .99f)), Is.LessThan(.001f));
    }

    [Test]
    public void UpdatedTargetMovesThePathAndAReleasedReachReturnsToItsStart()
    {
        var prior = HandReachPrior.LoadDefault();
        Assert.That(prior, Is.Not.Null);
        var start = new Vector3(.20f, 1f, 0f);
        var end = new Vector3(.11f, 1.35f, .24f);
        var endShift = new Vector3(.08f, -.015f, .035f);
        var style = new Vector2(.4f, -.8f);
        Vector3 Sample(Vector3 target, float phase) =>
            prior.Evaluate(start, target, Vector3.right, Vector3.forward, phase, style);
        Assert.That(Vector3.Distance(Sample(end + endShift, .65f), Sample(end, .65f)), Is.InRange(.015f, .09f));
        Vector3 chord = end - start;
        Vector3 arc = Sample(end, .5f) - Vector3.Lerp(start, end, .5f);
        Assert.That(Mathf.Abs(Vector3.Dot(arc, chord.normalized)), Is.LessThan(.0001f));
        Assert.That(arc.magnitude, Is.LessThanOrEqualTo(.25f * chord.magnitude + .0001f));
        Vector3 last = Sample(end, .65f);
        for (int i = 1; i <= 30; i++)
        {
            Vector3 point = Sample(end, Mathf.Lerp(.65f, 0f, i / 30f));
            Assert.That(Vector3.Distance(last, point), Is.LessThan(.025f));
            last = point;
        }
        Assert.That(last, Is.EqualTo(start));
        Assert.That(HandReachPrior.FromJson("{\"schema\":1,\"variation\":[]}"), Is.Null);
    }
}
