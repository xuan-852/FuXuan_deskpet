#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class LifeWingTests
{
    [TestCase(1, true, 30)]
    [TestCase(-1, true, 120)]
    [TestCase(1, false, 60)]
    public void OneReleaseFindsARealLandmarkThenDisappears(int side, bool high, int fps)
    {
        var w = new LifeWing();
        var head = new Vector3(.01f,1.25f,.02f);
        var cuff = new Vector3(.22f*side,.74f,-.1f);
        var start = new Vector3(.12f*side,1.02f,-.36f);
        Assert.IsFalse(w.Flying);
        Assert.IsTrue(w.Release(start,head,side,high));
        Assert.IsFalse(w.Release(start,head,-side,high));
        bool seen = false, landed = false;
        for (int i=0;i<fps*6;++i)
        {
            w.Advance(1f/fps,head,cuff,0,.73f,false);
            seen |= w.Seen;
            landed |= w.Flying && w.Settled;
            Assert.LessOrEqual(w.SamplesUsed,19);
            Assert.Less(w.Velocity.magnitude,.77f);
            Assert.That(w.Opacity, Is.InRange(0f,1f));
        }
        Assert.IsTrue(seen);
        Assert.IsTrue(landed);
        Assert.IsFalse(w.Flying);
        Assert.Zero(w.SamplesUsed);
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void LandingNeedsAPresentedFingertipAndAnUninterruptedOffer(int side)
    {
        Vector3 p = new Vector3(side*.3f,1.17f,-.14f);
        Vector3 top = new Vector3(0,1.29f,0);
        Vector3 wrist = p - Vector3.up*.05f;
        Vector3 index = p + Vector3.up*.057f;
        var hand = new M21Hand(wrist,p,index,index,index);
        var sample = new M18Input { Stable=true, Free=true, LeftProgress=.83f, RightProgress=.86f };
        for(int v=0;v<3;v++)
        {
            var w=new LifeWing();
            w.Release(index,top,side,true);
            var plan = default(M18Plan);
            var s=sample;
            bool perched=false;
            for (int j=0;j<420;++j)
            {
                if (j%15==0)
                {
                    if (v==2 && j>=36) s.Revoked=true;
                    plan=default;
                    w.Offer(ref plan,s,true,.9f);
                    if (s.Revoked) Assert.Zero(plan.Reach);
                    if (j==0)
                    {
                        Assert.AreEqual(side,plan.Side);
                        Assert.Greater(new M18Goal(plan).Reach,.52f);
                        Assert.IsFalse(w.Recognized);
                    }
                }
                w.Advance(1f/60,top,wrist,0,.78f,s.Revoked,v==1 ? default : hand);
                perched |= w.Recognized;
            }
            Assert.AreEqual(v==0,perched);
            Assert.IsFalse(w.Flying);
        }
    }

    [TestCase(-1, 30)]
    [TestCase(1, 60)]
    [TestCase(-1, 120)]
    public void OnlyAnActualLandingCanSettleOnTheHeaddress(int side, int fps)
    {
        Vector3 top = new Vector3(0,1.29f,0);
        Vector3 p = top + new Vector3(.31f*side,-.1f,-.14f);
        Vector3 wrist = p - Vector3.up*.05f;
        Vector3 tip = p + Vector3.up*.057f;
        Vector3 clasp = top + new Vector3(.12f*side,.145f,-.13f);
        var hand = new M21Hand(wrist,p,tip,tip,tip);
        var s = new M18Input { Stable=true, Free=true, LeftProgress=.78f, RightProgress=.87f };
        for(int attempt=0; attempt<3; ++attempt)
        {
            var w=new LifeWing();
            w.Release(tip,top,side,true);
            bool met = false;
            for (int i=0; i<fps*7; i++)
            {
                if (i%(fps/4)==0)
                {
                    var plan=default(M18Plan);
                    w.Offer(ref plan,s,true,.9f);
                }
                Vector3 before=w.Point;
                bool cancelled=attempt==2 && w.Fold>0;
                w.Advance(1f/fps,top,wrist,0,.78f,cancelled,attempt==1 ? default : hand,clasp,.4f*side);
                if (w.Flying || w.Pinned)
                    Assert.Less((w.Point-before).magnitude,.76f/fps+.015f);
                met |= w.Recognized;
                if (!met) Assert.Zero(w.Fold);
            }
            Assert.IsFalse(w.Flying);
            Assert.AreEqual(attempt==0,w.Pinned);
            if (!w.Pinned) continue;
            Assert.IsFalse(w.Seen);
            Assert.IsFalse(w.Release(tip,top,side,true));
            w.Stir();
            w.Advance(.06f,top,wrist,0,.78f,false,default,clasp+Vector3.up*.023f);
            Assert.AreEqual(clasp+Vector3.up*.023f,w.Point);
            for (int j=0;j<16;++j)
                w.Advance(.05f,top,wrist,0,.78f,false,default,clasp,.2f,j==0);
            Assert.False(w.Pinned);
            Assert.IsTrue(w.Release(tip,top,side,true));
        }
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void BothProfilesKeepTheFoldAboveTheEyesAndHideTheFarSide(int side)
    {
        var m = new LifeWing.Mount();
        var h = new Vector3(.09f,1.23f,-.16f);
        var e = h + Vector3.up*.068f + Vector3.back*.11f;
        Assert.False(m.Bind(e,e,h,Quaternion.identity,side));
        Assert.True(m.Bind(e+Vector3.right*.041f,e-Vector3.right*.041f,h,Quaternion.identity,side));
        Vector3 last=default;
        for (int yaw=-110; yaw<=110; yaw++)
        {
            var q=Quaternion.Euler(0,yaw,0);
            Vector3 pos=m.Project(h,q,side,out float angle,out float visibility);
            Assert.Greater(pos.y,e.y+.08f);
            if (yaw>-110) Assert.Less((pos-last).magnitude,.006f);
            if (yaw*side>75) Assert.AreEqual(1f,visibility);
            if (yaw*side< -75) Assert.Zero(visibility);
            Assert.Less(Mathf.Abs(angle),1);
            last=pos;
        }
    }

    [Test]
    public void AnOpaqueWaistKeepsPriorityOverDecorationsButTheirHaloNeverDoes()
    {
        var bounds = new Rect(94.5f,1234f,147f,294f);
        var point = new Vector2(168,1381);
        Assert.True(Model3DRenderer.LifeSolidCentre(point,bounds,255));
        Assert.True(Model3DRenderer.LifeSolidCentre(point+Vector2.right*11,bounds,254));
        Assert.False(Model3DRenderer.LifeSolidCentre(point,bounds,0));
        Assert.False(Model3DRenderer.LifeSolidCentre(point,bounds,156));
        Assert.False(Model3DRenderer.LifeSolidCentre(point+Vector2.right*19,bounds,255));
        Assert.False(Model3DRenderer.LifeSolidCentre(point+Vector2.up*33,bounds,255));
        Assert.False(Model3DRenderer.LifeSolidCentre(point,default,255));
    }

    [Test]
    public void InterruptionDoesNotDragAFlyingOrnament()
    {
        var w=new LifeWing();
        w.Release(Vector3.right*.22f,Vector3.zero,1,true);
        w.Advance(.02f,Vector3.zero,Vector3.zero,1.2f,1,false);
        Assert.IsFalse(w.Flying);
        Assert.IsFalse(w.Seen);
        w.Release(Vector3.right*.22f,Vector3.zero,1,true);
        for (int i=0;i<40;i++)
            w.Advance(.02f,Vector3.zero,Vector3.zero,0,1,true);
        Assert.False(w.Flying);
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void DeadlineFollowsActualPanelThenAcknowledgesViewerOnce(int side)
    {
        var l=new LifeStudy(57);
        var s=new M18Input { Free=true, Stable=true };
        var edge=new Vector2(side*.28f,-.16f);
        var p=default(M18Plan);
        Assert.False(l.Indicate(ref p,edge,0,true,false,.1f,.1f,false));
        l.Prepare(ref s,false,true,1,false,1,1,1);
        Assert.True(l.Indicate(ref p,edge,0,true,false,.1f,.1f,false));
        Assert.AreEqual(side,p.Side);
        Assert.AreEqual(M18Focus.Panel,p.Look);
        Assert.That(new M18Goal(p).Reach,Is.GreaterThan(.5f));
        for (int i=0;i<2;++i)
            Assert.True(l.Indicate(ref p,edge,0,true,false,.69f,.69f,false));
        Assert.AreEqual(M18Focus.Viewer,p.Look);
        for (int i=0;i<6;++i) l.Indicate(ref p,edge,0,true,false,.69f,.69f,false);
        Assert.False(l.Indicate(ref p,edge,0,true,false,.1f,.1f,false));
    }
}
#endif
