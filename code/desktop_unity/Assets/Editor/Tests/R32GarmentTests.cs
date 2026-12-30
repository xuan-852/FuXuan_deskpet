#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Point = FuXuanPet.Core.M4.M21Garment.Point;
using Kind = FuXuanPet.Core.M4.M21Garment.Kind;
using Arm = FuXuanPet.Core.M4.R32Garment.Arm;

public sealed class R32GarmentTests
{
    [Test]
    public void OnlyAlignedMovementEarnsASecondSeparationTrial()
    {
        Assert.AreEqual(0, R32Garment.Travel(.04f, 90, -90));
        Assert.AreEqual(0, R32Garment.Travel(.36f, 44, -90));
        Assert.AreEqual(0, R32Garment.Travel(.36f, 90, 90));
        Assert.AreEqual(1, R32Garment.Travel(.36f, -90, 90));
        Assert.AreEqual(1, R32Garment.Travel(.36f, 90, -90));
        Assert.AreEqual(0, R32Garment.Travel(float.NaN, -90, 90));
    }

    static R32Garment.Band Hand(Vector3 normal, float size = 1)
    {
        var band = new R32Garment.Band();
        Vector3 lateral = new Vector3(-normal.z,0,normal.x);
        band.Include((normal*.21f-lateral*.03f-Vector3.up*.09f)*size,normal);
        band.Include((normal*.19f+lateral*.02f+Vector3.up*.02f)*size,normal);
        return band;
    }

    [Test]
    public void OnlyRemoteClothRelaxesAndBodyIsAlwaysHard()
    {
        foreach (float sign in new[] {1f,-1f})
        foreach (float size in new[] {.5f,1f,2f})
        {
            Vector3 normal = Vector3.right*sign;
            var hand = Hand(normal,size);
            Point At(float depth, float across, Kind kind) =>
                new Point(size*(normal*depth+Vector3.forward*(across*sign)),kind);
            var samples = new[] {At(.13f,.13f,Kind.Body), At(.14f,0,Kind.Cloth),
                At(.15f,-.11f,Kind.Trim), At(.24f,.09f,Kind.Cloth)};
            float Local() => M21Garment.Support(samples,normal,0,size,hand)/size;
            Assert.That(M21Garment.Support(samples,normal,0,size)/size,Is.EqualTo(.236f).Within(1e-6f));
            Assert.That(Local(),Is.EqualTo(.139f).Within(1e-6f));
            samples[2] = At(.15f,-.053f,Kind.Trim);
            Assert.That(Local(),Is.EqualTo(.155f).Within(1e-6f));
            samples[3] = At(.24f,.043f,Kind.Cloth);
            Assert.That(Local(),Is.EqualTo(.236f).Within(1e-6f));
        }
    }

    [Test]
    public void AChangeOfFacingCannotLowerTheBodyOrIncreaseTheOldBound()
    {
        for (int i=0;i<16;i++)
        {
            float yaw = i*Mathf.PI/8f;
            Vector3 n = new Vector3(Mathf.Cos(yaw),0,Mathf.Sin(yaw));
            Vector3 t = new Vector3(-n.z,0,n.x);
            var hand = Hand(n);
            var body = new[] {new Point(.13f*n+.18f*t,Kind.Body)};
            var section = new[] {body[0], new Point(.19f*n+.10f*t,Kind.Trim),
                new Point(.17f*n-.06f*t,Kind.Cloth)};
            float local = M21Garment.Support(section,n,0,1,hand);
            Assert.That(local,Is.InRange(M21Garment.Support(body,n,0,1),
                M21Garment.Support(section,n,0,1)));
            Assert.That(local,Is.LessThan(.15f));
        }
    }

    [Test]
    public void ContactTapersAndSweptFingerRestoresRemoteSurface()
    {
        Vector3 n = Vector3.right;
        var band = Hand(n);
        Vector3 panel = new Vector3(.22f,0,.056f);
        Assert.That(band.Influence(panel,n,1),Is.EqualTo(.5f).Within(1e-5f));
        Assert.That(band.Influence(panel+Vector3.forward*.02f,n,1),Is.Zero);
        var sweep = band;
        sweep.Include(new Vector3(.18f,0,.05f),n);
        Assert.That(sweep.Influence(panel,n,1),Is.EqualTo(1));
        Assert.That(sweep.Near,Is.LessThan(band.Near));
        Assert.That(sweep.DrapeLimit(new[]{panel},n,1),Is.GreaterThan(sweep.Near));
    }

    [Test]
    public void LiveDrapeWinsAndInvalidEvidenceCannotCreateRoom()
    {
        Vector3 n = Vector3.forward;
        var hand = Hand(n);
        var live = new[]{new Vector3(.01f,-.10f,.20f),new Vector3(.2f,0,.35f)};
        Assert.That(hand.DrapeLimit(live,n,1),Is.EqualTo(.205f).Within(1e-6f));
        Assert.IsTrue(float.IsPositiveInfinity(hand.DrapeLimit(null,n,1)));
        Assert.IsTrue(float.IsPositiveInfinity(hand.DrapeLimit(new Vector3[0],n,1)));
        Assert.IsTrue(float.IsPositiveInfinity(hand.DrapeLimit(new[]{n*float.NaN},n,1)));
        hand.Include(n*float.NaN,n);
        Assert.IsFalse(hand.Valid);
        Assert.AreEqual(1,hand.Influence(live[1],n,1));
        Assert.IsTrue(float.IsPositiveInfinity(hand.DrapeLimit(live,n,1)));
    }

    [Test]
    public void RecoveryHonoursClearanceAndCannotStartWhenBraking()
    {
        float Step(float room, float travel, float previous) =>
            R32Garment.Recovery(.21f,.16f,room,travel,previous,1,.02f);
        Assert.AreEqual(0,Step(.03f,R32Garment.Releasing,0));
        Assert.AreEqual(0,Step(.03f,0,.02f));
        Assert.AreEqual(0,Step(-.01f,1,.02f));
        Assert.AreEqual(0,Step(float.NaN,1,.02f));
        Assert.AreEqual(0,Step(float.PositiveInfinity,1,.02f));
        Assert.AreEqual(0,Step(.03f,1,float.NaN));
        float moved = 0;
        for(int i=0;i<25;i++)
        {
            float next = Step(.04f,1,moved);
            Assert.That(next-moved,Is.InRange(0f,.00361f));
            moved = next;
        }
        Assert.That(moved,Is.EqualTo(.04f).Within(1e-6f));
        Assert.That(Step(.001f,1,moved),Is.EqualTo(.001f).Within(1e-6f));
        for(int i=0;i<10;i++)
        {
            float next = Step(.04f,R32Garment.Releasing,moved);
            Assert.That(moved-next,Is.InRange(0f,.00521f));
            moved = next;
        }
        Assert.AreEqual(0,moved);
    }

    [Test]
    public void OnlyAnInwardLoadedFingerCanShareContact()
    {
        foreach (int sign in new[] {1,-1})
        {
            Vector3 side = Vector3.right*sign;
            Vector3 n = (side+.55f*Vector3.forward).normalized;
            var arm = new Arm(Vector3.up*.20f,Vector3.zero,Vector3.down*.05f,
                Vector3.down*.105f-side*.045f);
            float Step(float intrusion, float travel, float prior) =>
                R32Garment.HandRelief(arm,side,n,intrusion,travel,prior,.02f,out _);
            Assert.AreEqual(0,Step(-.04f,1,0));
            Assert.AreEqual(0,Step(float.NaN,1,0));
            Assert.AreEqual(0,Step(.04f,0,10));
            Assert.AreEqual(0,Step(.04f,R32Garment.Releasing,0));
            Assert.AreEqual(0,R32Garment.HandRelief(arm,-side,-n,.04f,1,0,.02f,out _));
            float previous = 0;
            for (int i=0;i<400;i++)
            {
                float roll = Step(.04f,1,previous);
                Assert.That(roll,Is.InRange(previous,Mathf.Min(14,previous+1.001f)));
                previous = roll;
            }
            Assert.Greater(previous,8);
            Assert.That(Step(.04f,1,previous),Is.EqualTo(previous));
            for (int i=0;i<12;i++) previous = Step(.04f,R32Garment.Releasing,previous);
            Assert.AreEqual(0,previous);
        }
    }

    [Test]
    public void NoHandReliefCanSpendTheLastContactMarginOrWorsenAnOverlap()
    {
        Vector3 n = Vector3.right;
        var surface = new[] {new Point(.13f*n,Kind.Body),new Point(.155f*n,Kind.Trim)};
        R32Garment.Band At(float depth)
        {
            var p = new R32Garment.Band();
            p.Include(n*depth,n);
            return p;
        }
        bool Safe(float old, float next, float skirt) => R32Garment.KeepsMargin(
            At(old),At(next),surface,new[] {surface[0]},new[] { n*skirt },n,1);
        Assert.IsTrue(Safe(.18f,.17f,.14f));
        Assert.IsFalse(Safe(.18f,.164f,.14f));
        Assert.IsFalse(Safe(.18f,.17f,.166f));
        Assert.IsFalse(Safe(.155f,.154f,.14f));
        Assert.IsFalse(Safe(.18f,.17f,float.NaN));
        Assert.IsFalse(R32Garment.KeepsMargin(default,At(.17f),surface,new[] {surface[0]},new[] {n*.14f},n,1));
        Assert.IsFalse(R32Garment.KeepsMargin(At(.18f),At(.17f),surface,null,new[] {n*.14f},n,1));
        Assert.IsFalse(Safe(.13f,.135f,.10f));
    }

    [Test]
    public void PalmAndTipMustRetainOutsideSpaceWithoutOverbendingTheWrist()
    {
        var baseline = Chain(.08f,.10f);
        bool Safe(Arm candidate) => R32Garment.KeepsHand(baseline,candidate,Vector3.right,Vector3.forward,1);
        Assert.IsTrue(Safe(baseline));
        Assert.IsFalse(Safe(Chain(.07f,.10f)));
        Assert.IsFalse(Safe(Chain(.08f,.11f)));
        Assert.IsFalse(Safe(new Arm(baseline.Elbow,baseline.Wrist,
            baseline.Knuckle+.04f*Vector3.right,baseline.Tip)));
        Assert.IsFalse(Safe(new Arm(baseline.Elbow,baseline.Wrist,
            baseline.Knuckle,baseline.Tip-.01f*Vector3.right)));
    }

    [Test]
    public void EachFingerKeepsItsOwnClearance()
    {
        var c = new R32Garment.Corridor();
        foreach (int sign in new[] {1,-1})
        foreach (float scale in new[] {.5f,1f,2f})
        {
            Vector3 n = Vector3.right*sign;
            Vector3 P(float x,float z) => (n*x+Vector3.forward*z)*scale;
            Vector3 trim = P(.194f,.05f);
            var section = new[]{new Point(P(.13f,0),Kind.Body),new Point(trim,Kind.Trim)};
            Assert.IsTrue(c.Prepare(P(.16f,0),n,scale,section,new[]{trim}));
            Assert.IsTrue(c.Keeps(P(.162f,-.05f),P(.160f,-.05f)));
            Assert.IsTrue(c.Keeps(P(.213f,.05f),P(.213f,.05f)));
            Assert.IsFalse(c.Keeps(P(.213f,.05f),P(.195f,.05f)));
            Assert.IsFalse(c.Keeps(P(.16f,0),P(.138f,0)));
        }
    }

    [Test]
    public void AVisibleObstacleBetweenTheEndpointsStillBlocksTheSweep()
    {
        var c = new R32Garment.Corridor();
        Vector3 n = Vector3.right, wrist = n*.16f;
        var body = new[]{new Point(n*.13f,Kind.Body)};
        var live = new[]{n*.19f};
        Vector3 first = wrist-Vector3.forward*.06f, last = wrist+Vector3.forward*.06f;
        Assert.IsTrue(c.Prepare(wrist,n,1,body,live));
        Assert.IsTrue(c.Keeps(first,first));
        Assert.IsTrue(c.Keeps(last,last));
        Assert.IsFalse(c.Keeps(first,last));
        Assert.IsFalse(c.Keeps(last,first));
        Assert.IsFalse(c.Keeps(last,last+Vector3.up));
        Assert.IsFalse(c.Keeps(last,last*float.NaN));
        Assert.IsFalse(c.Prepare(wrist,n,1,body,null));
        Assert.IsFalse(c.Keeps(last,last));
        Assert.IsFalse(c.Prepare(wrist,n,1,new[]{new Point(wrist,Kind.Trim)},live));
        Assert.IsFalse(c.Prepare(wrist,n,1,body,new[]{n*float.NaN}));
    }

    [Test]
    public void TheOuterArcPreservesTheOriginalContactPlaneOnBothSides()
    {
        foreach (int sign in new[] {1,-1})
        {
            Vector3 side = Vector3.right*sign, forward = Vector3.forward;
            Vector3 n = (side+.55f*forward).normalized;
            var raw = Chain(sign*.04f,.02f);
            var original = Chain(sign*.08f,.10f);
            float value = 0;
            for(int i=0;i<80;i++)
            {
                float next = R32Garment.AlongSurface(Vector3.zero,raw,original,n,
                    side,forward,value,1,.02f,out var axis);
                Assert.That(next-value,Is.InRange(0f,.00881f));
                value = next;
                Vector3 v = axis*Mathf.Sin(.5f*value);
                var q = new Quaternion(v.x,v.y,v.z,Mathf.Cos(.5f*value));
                var result = original.Rotate(Vector3.zero,q);
                Assert.That(Vector3.Dot(result.Wrist-original.Wrist,n),Is.EqualTo(0).Within(1e-6f));
                Assert.That(Vector3.Dot(result.Tip-original.Tip,n),Is.EqualTo(0).Within(1e-6f));
                Assert.That(Vector3.Dot(result.Wrist-original.Wrist,side),Is.GreaterThan(0));
                Assert.That(result.Wrist.z,Is.InRange(raw.Wrist.z,original.Wrist.z-.0001f));
            }
            Assert.That(value,Is.EqualTo(.0128f).Within(1e-6f));
            Assert.That(R32Garment.AlongSurface(Vector3.zero,raw,original,n,side,
                forward,value,1,.02f,out _),Is.EqualTo(value));
            for(int i=0;i<16;i++)
            {
                float next = R32Garment.AlongSurface(Vector3.zero,raw,original,n,
                    side,forward,value,R32Garment.Releasing,.02f,out _);
                Assert.That(value-next,Is.InRange(0f,.01281f));
                value = next;
            }
            Assert.AreEqual(0,value);
        }
    }

    [Test]
    public void TheOuterArcCannotStartWithoutAForwardCorrectionAndSideRoom()
    {
        Vector3 n = (Vector3.right+.5f*Vector3.forward).normalized;
        float Step(Arm solved, float travel = 1, float previous = 0) =>
            R32Garment.AlongSurface(Vector3.zero,Chain(.04f,.04f),solved,n,
                Vector3.right,Vector3.forward,previous,travel,.02f,out _);
        Assert.AreEqual(0,Step(Chain(.08f,.02f)));
        Assert.AreEqual(0,Step(Chain(.04f,.04f)));
        Assert.AreEqual(0,Step(Chain(.19f,.08f)));
        Assert.AreEqual(0,Step(Chain(.08f,.08f),R32Garment.Releasing));
        Assert.AreEqual(0,Step(Chain(.08f,.08f),1,float.NaN));
        Assert.AreEqual(0,Step(Chain(.08f,.08f),0));
    }

    [Test]
    public void ApproachingASampleCannotBorrowAnOverlapFromTheRestOfTheCell()
    {
        var c = new R32Garment.Corridor();
        foreach (float sign in new[]{-1f,1f})
        foreach (float scale in new[]{.5f,1f,2f})
        {
            Vector3 n = Vector3.right*sign, t = Vector3.forward*sign;
            Vector3 wrist = n*.16f*scale;
            var body = new Point(n*.13f*scale,Kind.Body);
            var empty = new[]{Vector3.zero};
            // Both endpoints are inside cells touched by the sample. Only
            // the proposed endpoint lies inside its true 24 mm radius.
            foreach (Vector3 dir in new[]{t,Vector3.up})
            {
                Vector3 obstacle = (n*.194f+dir*.039f)*scale;
                Vector3 next = wrist+dir*(.018f*scale);
                Assert.IsTrue(c.Prepare(wrist,n,scale,new[]{body},new[]{obstacle}));
                Assert.IsFalse(c.Keeps(wrist,next));
                foreach (var type in new[]{Kind.Cloth,Kind.Trim})
                {
                    Assert.IsTrue(c.Prepare(wrist,n,scale,new[]{body,new Point(obstacle,type)},empty));
                    Assert.IsFalse(c.Keeps(wrist,next));
                }
            }
            // A real, uniform preexisting contact can stay at that depth.
            Assert.IsTrue(c.Prepare(wrist,n,scale,new[]{body},new[]{n*.169f*scale}));
            Assert.IsTrue(c.Keeps(wrist,wrist+t*(.01f*scale)));
            Assert.IsFalse(c.Keeps(wrist,wrist-n*(.001f*scale)));
        }
    }

    [Test]
    public void EveryAcceptedLiveSweepAlsoKeepsTheContinuousPointMargin()
    {
        var c = new R32Garment.Corridor();
        var random = new System.Random(724);
        int accepted = 0, blocked = 0;
        for (int i=0;i<1024;i++)
        {
            float Number(float radius) => (float)(2*random.NextDouble()-1)*radius;
            float angle = Number(Mathf.PI), scale = 1+Number(.5f);
            Vector3 n = new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
            Vector3 t = new Vector3(-n.z,0,n.x);
            Vector3 P(float x,float z,float y) => (n*x+t*z+Vector3.up*y)*scale;
            var body = new[]{new Point(P(.125f,0,0),Kind.Body)};
            Vector3 wrist = P(.16f,0,0);
            Vector3 from = wrist+P(0,Number(.008f),Number(.008f));
            Vector3 to = from+P(Number(.01f),Number(.05f),Number(.015f));
            var panel = new[]{P(.176f+Number(.035f),Number(.055f),Number(.032f))};
            Assert.IsTrue(c.Prepare(wrist,n,scale,body,panel));
            if (!c.Keeps(from,to)) { blocked++; continue; }
            accepted++;
            float Gap(Vector3 p)
            {
                var b = new R32Garment.Band();
                b.Include(p,n);
                return b.Near-b.DrapeLimit(panel,n,scale);
            }
            float min = Mathf.Min(.005f*scale,Gap(from))-.000002f;
            for(int k=0;k<=20;k++)
                Assert.GreaterOrEqual(Gap(Vector3.Lerp(from,to,.05f*k)),min);
        }
        Assert.Greater(accepted,100);
        Assert.Greater(blocked,100);
    }

    [Test]
    public void ANewCollisionCanWithdrawTheEntireArcInOneReleaseStep()
    {
        var raw = Chain(.04f,.02f);
        var solved = Chain(.08f,.10f);
        Vector3 n = (Vector3.right+.55f*Vector3.forward).normalized;
        foreach (float dt in new[]{.008f,.016f,.02f,.025f,.05f,.08f})
        {
            float Step(float travel,float previous) => R32Garment.AlongSurface(
                Vector3.zero,raw,solved,n,Vector3.right,Vector3.forward,previous,travel,dt,out _);
            float value = Step(1,.12f);
            for(int i=0;i<40;i++) value = Step(1,value);
            Assert.That(value,Is.InRange(.001f,.64f*Mathf.Min(dt,.025f)));
            Assert.AreEqual(0,Step(R32Garment.Releasing,value));
            Assert.AreEqual(0,Step(0,value));
            // Even a sudden full veto is below 6.5 mm for this arm.
            Assert.Less(solved.Wrist.magnitude*value,.0065f);
        }
    }

    static Arm Chain(float x, float z, float lift = 0) => new Arm(
        new Vector3(.5f*x,-.2f,.5f*z), new Vector3(x,-.38f+lift,z),
        new Vector3(x,-.44f+lift,z), new Vector3(x,-.50f+lift,z));

    [Test]
    public void NoTradingForwardReachForWiderOrLiftedArms()
    {
        var initial = Chain(.08f,.10f);
        bool Safe(Arm next) => R32Garment.PreservesReach(Vector3.zero,initial,next,
            Vector3.right,Vector3.forward);
        Assert.IsTrue(Safe(Chain(.07f,.08f)));
        Assert.IsFalse(Safe(Chain(.081f,.08f)));
        Assert.IsFalse(Safe(Chain(.12f,.08f)));
        Assert.IsFalse(Safe(Chain(.07f,.08f,.02f)));
        Assert.IsFalse(Safe(Chain(.08f,.105f)));
        Assert.IsFalse(Safe(Chain(.07f,float.NaN)));
    }

    [Test]
    public void EitherSegmentAndFingertipsCanVetoAnOtherwiseValidSeparation()
    {
        var old = Chain(.08f,.1f);
        var trial = Chain(.08f,0);
        bool Clear(float y) => R32Garment.Clears(old,trial,
            new Vector3(-.04f,y,0), Vector3.right*.2f,.013f,.011f,.009f);
        Assert.IsFalse(Clear(-.27f));
        Assert.IsFalse(Clear(-.41f));
        Assert.IsFalse(Clear(-.50f));
        Assert.IsTrue(Clear(-.55f));
        Assert.IsFalse(R32Garment.Clears(old,trial, Vector3.one,Vector3.zero,0,.01f,.01f));
    }

    [Test]
    public void PreservesArmLengthsAndElbowAngle()
    {
        var arm = Chain(.08f,.1f);
        var shoulder = new Vector3(.02f,.08f,-.02f);
        var moved = arm.Rotate(shoulder, new Quaternion(0,.6f,0,.8f));
        Assert.That(moved.Length(shoulder), Is.EqualTo(arm.Length(shoulder)).Within(1e-5f));
        float Flex(Arm a) => Vector3.Angle(a.Elbow-shoulder, a.Wrist-a.Elbow);
        Assert.That(Flex(moved), Is.EqualTo(Flex(arm)).Within(.001f));
    }
}
#endif
