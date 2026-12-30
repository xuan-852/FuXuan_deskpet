#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R32ActingTests
{
    static M18Plan Cue => new M18Plan { Look = M18Focus.Cue, X = .37f, Y = .42f, FollowWithHead = true };
    const float Dt = 1f / 60;

    static Vector3 Ray(float yaw, float pitch)
    {
        float x = yaw * Mathf.Deg2Rad, y = pitch * Mathf.Deg2Rad;
        return new Vector3(-Mathf.Sin(x) * Mathf.Cos(y), -Mathf.Sin(y), -Mathf.Cos(x) * Mathf.Cos(y));
    }

    static R32Acting Watch(float x, float y, int frames = 60, int rate = 60, bool follow = true,
        float closure = 0, float smile = .7f, float corner = 55, float reaction = 0)
    {
        var a = default(R32Acting);
        var plan = Cue;
        plan.FollowWithHead = follow;
        for (int i = 0; i < frames; i++)
            a.Observe(i, 7, plan, Vector3.back, Ray(x, y), closure, smile, reaction, corner, 1f / rate);
        return a;
    }

    [Test]
    public void CorrectionRequiresFreshEvidenceForTheSameTargetAndControl()
    {
        var a = Watch(3, -2);
        Assert.IsTrue(a.Fresh(60, 7, Cue, Dt));
        Assert.IsFalse(a.Fresh(59, 7, Cue, Dt));
        Assert.IsFalse(a.Fresh(61, 7, Cue, Dt));
        Assert.IsFalse(a.Fresh(60, 8, Cue, Dt));
        Assert.IsFalse(a.Fresh(60, 7, Cue, .2f));
        var other = Cue;
        other.X += .051f;
        Assert.IsFalse(a.Fresh(60, 7, other, Dt));
        other = Cue;
        other.Desktop = true;
        Assert.IsFalse(a.Fresh(60, 7, other, Dt));
        other = Cue;
        other.Look = M18Focus.Horizon;
        Assert.IsFalse(a.Fresh(60, 7, other, Dt));
        a.Observe(60, 8, Cue, Vector3.back, Vector3.back, 0, .7f, 0, 55, Dt);
        Assert.Zero(a.UpperEase + a.MouthEase + a.Head.sqrMagnitude + a.Eye.sqrMagnitude);
    }

    [Test]
    public void AGlanceNeverBorrowsTheNeckOrPullsTheChinDown()
    {
        var glance = Watch(-9, -12, follow: false);
        Assert.Zero(glance.Head.sqrMagnitude);
        Assert.Less(glance.Eye.x, 0);
        Assert.Less(glance.Eye.y, 0);
        Assert.LessOrEqual(new Vector2(glance.Eye.x / 11, glance.Eye.y / 7.5f).magnitude, .171f);
        var low = Watch(9, 12);
        Assert.Greater(low.Eye.y, 0);
        Assert.Greater(low.Head.x, 0);
        Assert.Zero(low.Head.y);
        var behind = Watch(167, 0);
        Assert.Zero(behind.Eye.sqrMagnitude + behind.Head.sqrMagnitude + behind.Lift + behind.UpperEase);
    }

    [Test]
    public void ActualAlignmentAndVisibleWarmthAreBothRequiredForRelease()
    {
        var face = Watch(2, 1, frames: 24);
        Assert.Greater(face.UpperEase, face.MouthEase);
        Assert.Greater(face.MouthEase, 0);
        Assert.Zero(Watch(11, 0).UpperEase);
        Assert.Zero(Watch(0, 0, closure: 100).UpperEase);
        Assert.Zero(Watch(0, 0, corner: 12).UpperEase);
        Assert.Zero(Watch(0, 0, reaction: 1).UpperEase);
        Assert.Zero(Watch(0, 0, smile: 0).UpperEase);
        Assert.Greater(face.Lift, Watch(2, 1, frames: 240).Lift);
    }

    [Test]
    public void MissingAxesGapsOrAnotherOwnerDiscardTheOldExpression()
    {
        foreach (var focus in new[] { M18Focus.None, M18Focus.Hand, M18Focus.Object,
            M18Focus.Wing, M18Focus.Panel })
        {
            var p = Cue;
            p.Look = focus;
            Assert.IsFalse(R32Acting.Accepts(p));
        }
        foreach (Vector3 ray in new[] { Vector3.zero, Vector3.back * 2, new Vector3(float.NaN, 0, 0) })
        {
            var a = Watch(3, -2);
            a.Observe(60, 7, Cue, ray, Vector3.back, 0, .7f, 0, 55, Dt);
            Assert.IsFalse(a.Fresh(61, 7, Cue, Dt));
            Assert.Zero(a.UpperEase + a.MouthEase + a.Lift);
        }
        var gap = Watch(1, 0);
        gap.Observe(60, 7, Cue, Vector3.back, Vector3.back, 0, .7f, 0, 55, .13f);
        Assert.IsFalse(gap.Fresh(61, 7, Cue, Dt));
    }

    [Test]
    public void AStaticMissConvergesAcrossTheRearSeamAtDifferentFrameRates()
    {
        foreach (int hz in new[] { 15, 30, 60, 120 })
        {
            var a = default(R32Acting);
            var plan = Cue;
            plan.Look = M18Focus.Horizon;
            plan.Desktop = true;
            float last = 0;
            for (int i = 0; i < 4 * hz; i++)
            {
                var ray = Ray(177 + a.Head.x + a.Eye.x, 3 + a.Head.y + a.Eye.y);
                a.Observe(i, 7, plan, ray, Ray(-178, 0), 0, 0, 0, 12, 1f / hz);
                if (i > 3 * hz) Assert.AreEqual(last, a.Eye.x + a.Head.x, .01f);
                last = a.Eye.x + a.Head.x;
            }
            Assert.That(last, Is.InRange(2.6f, 3.1f));
            Assert.That(a.Eye.y + a.Head.y, Is.InRange(-2f, -1.4f));
        }
    }
}
#endif
