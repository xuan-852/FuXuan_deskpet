using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

[TestFixture]
public sealed class R32StanceTests
{
    R32Landing landing;
    int sequence;
    long epoch;
    Vector3 stage;
    float yaw;
    const float Step = .02f;

    [SetUp]
    public void Start()
    {
        landing = default;
        sequence = 0;
        epoch = 1;
        stage = Vector3.zero;
        yaw = 0;
    }

    void Frame(float depth = .056f, float width = .18f, bool flat = true, bool hold = true,
        float speed = 0, float dt = Step, bool fresh = true)
    {
        var right = new Vector3(Mathf.Cos(yaw*Mathf.Deg2Rad),0,-Mathf.Sin(yaw*Mathf.Deg2Rad));
        var span = right*width + Vector3.Cross(right,Vector3.up)*depth;
        var mid = new Vector3(0,-199.95f,0);
        if (fresh) sequence++;
        landing.Observe(sequence,epoch,dt,stage,yaw,hold,flat,mid+Vector3.up*.8f-right*.018f,
            mid-.5f*span,mid+.5f*span,speed);
    }

    void Walk()
    {
        Frame();
        for (int i=0;i<16;i++)
        {
            stage.x += .006f;
            Frame(hold:false,flat:false,speed:.3f);
        }
    }

    void Wait(int frames = 8, float depth = .056f, float width = .18f)
    {
        for (int i=0;i<frames;i++) Frame(depth,width);
    }

    [Test]
    public void AQuietColdStartOrIntentWithoutTravelDoesNothing()
    {
        Wait(300);
        for (int i=0;i<40;i++) Frame(hold:false);
        Wait(300);
        Assert.IsFalse(landing.Retained);
        Assert.AreEqual(Vector3.zero,landing.Correction(Vector3.right));
    }

    [TestCase(.056f)]
    [TestCase(-.056f)]
    public void RealLandingKeepsDirectionAndDoesNotInventAnOffset(float depth)
    {
        Walk();
        Frame(depth);
        for (int i=0;i<10;i++) Frame(depth,fresh:false);
        Assert.IsFalse(landing.Retained);
        Wait(8,depth);
        Assert.IsTrue(landing.Retained);
        Assert.AreEqual(depth,landing.Depth,.00001f);
        Assert.AreEqual(.2f,landing.Bias,.0001f);
        Assert.Less(landing.Correction(new Vector3(.18f,0,depth)).magnitude,.00001f);
        var shift = landing.Correction(new Vector3(.18f,.001f,0));
        Assert.AreEqual(depth*.5f,shift.z,.00001f);
        Assert.Zero(shift.y);
        Assert.LessOrEqual(landing.Correction(Vector3.right).magnitude,.03501f);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void RealTurnAcrossYawWrapUsesTheActorsAxes(int side)
    {
        yaw = side * 170;
        Frame();
        for (int i=0;i<20;i++)
        {
            yaw = Mathf.DeltaAngle(0,yaw+side);
            Frame(flat:false);
        }
        Wait();
        Assert.IsTrue(landing.Retained);
        Assert.AreEqual(.056f,landing.Depth,.00001f);
        Assert.AreEqual(.18f,landing.Width,.00001f);
        Assert.AreEqual(.2f,landing.Bias,.0001f);
        Vector3 right = new Vector3(Mathf.Cos(yaw*Mathf.Deg2Rad),0,-Mathf.Sin(yaw*Mathf.Deg2Rad));
        var shift = landing.Correction(.18f*right);
        Assert.AreEqual(.028f,Vector3.Dot(shift,Vector3.Cross(right,Vector3.up)),.00001f);
        Assert.Zero(shift.y);
    }

    [Test]
    public void TurningAboveFixedShoesCannotMakeAnApparentStaggerIntoALanding()
    {
        Frame();
        for (int i=0;i<36;i++)
        {
            float aim = Mathf.Min(i,19);
            landing.Observe(++sequence,epoch,Step,stage,aim,true,true,Vector3.up*.8f,
                new Vector3(-.09f,0,-.028f),new Vector3(.09f,0,.028f),0);
        }
        Assert.IsFalse(landing.Retained);
    }

    [Test]
    public void SmallTorsoTurnsNeitherMoveTheAnchorNorRevokeIt()
    {
        Walk();
        Wait();
        var before = landing.Correction(Vector3.right*.18f);
        for (int i=0;i<15;i++) { yaw+=.45f; Frame(); }
        Assert.IsTrue(landing.Retained);
        Assert.AreEqual(before,landing.Correction(Vector3.right*.18f));
    }

    [TestCase(0,.18f)]
    [TestCase(.007f,.18f)]
    [TestCase(.056f,-.18f)]
    [TestCase(.056f,.06f)]
    [TestCase(.25f,.2f)]
    [TestCase(.07f,.5f)]
    [TestCase(float.NaN,.18f)]
    public void NoCaptureForParallelCrossedOrUnsafeFeet(float depth,float width)
    {
        Walk();
        Wait(60,depth,width);
        Assert.IsFalse(landing.Retained);
    }

    [Test]
    public void AnOldTurnCannotBeReusedAfterAnUnverifiedLanding()
    {
        Walk();
        for (int i=0;i<60;i++) Frame(flat:false);
        Wait();
        Assert.IsFalse(landing.Retained);
    }

    [Test]
    public void EqualRootMotionDoesNotConcealFeetStillSliding()
    {
        Walk();
        for (int i=0;i<60;i++) Frame(i%2 == 0 ? .05f : .08f);
        Assert.IsFalse(landing.Retained);
    }

    [TestCase("owner")]
    [TestCase("gap")]
    [TestCase("lift")]
    [TestCase("travel")]
    [TestCase("turn")]
    public void InterruptionsRetireLandingEvidence(string why)
    {
        Walk();
        Wait();
        Assert.IsTrue(landing.Retained);
        if (why=="owner") epoch++;
        if (why=="turn") yaw+=2;
        Frame(flat:why!="lift",hold:why!="travel",dt:why=="gap"?.23f:Step);
        Assert.IsFalse(landing.Retained);
        Wait(40);
        Assert.IsFalse(landing.Retained);
    }

    [Test]
    public void SubmillimetreCorrectionsWaitWithoutLosingTheFootprint()
    {
        Walk();
        Wait();
        foreach (var delta in new[] {.00058f,.00088f,.00118f,.00122f})
        {
            var shift = landing.Correction(new Vector3(.18f,0,.056f-2*delta));
            Assert.AreEqual(delta >= .0012f,R32Landing.NeedsSolve(shift));
            Assert.IsTrue(landing.Retained);
        }
    }

    [Test]
    public void ReleasingTheCorrectionUnderATurningTorsoCannotTriggerAnotherLanding()
    {
        Walk();
        Wait();
        Assert.IsTrue(landing.Retained);
        var span = new Vector3(.18f,0,.016f);
        for (int i=0;i<40;i++)
        {
            float yawNow = Mathf.Clamp(i-4,0,18);
            var applied = Vector3.forward * Mathf.Clamp(.08f-i*.005f,0,.04f);
            var shown = (span+applied)*.5f;
            landing.Observe(++sequence,epoch,Step,stage,yawNow,true,true,Vector3.up*.8f,-shown,shown,0,applied);
        }
        Assert.IsFalse(landing.Retained);
    }

    [Test]
    public void PairedStepKeepsKneeBendAndFloorClearanceNearFullExtension()
    {
        var left = new Vector3(-.035f,-.77f,-.095f);
        var right = new Vector3(.06f,-.76f,-.09f);
        foreach (float sign in new[] {-1f,1f})
        foreach (float distance in new[] {0,.008f,.018f,.035f})
        foreach (float clearance in new[] {.0009f,.0015f,.013f})
        {
            var shift = sign * distance * new Vector3(.4f,0,.9f);
            float alpha = Mathf.Min(R32Landing.Fraction(left,-shift,clearance),
                R32Landing.Fraction(right,shift,clearance));
            Assert.That(alpha,Is.InRange(.001f,1f));
            void Check(Vector3 leg,Vector3 offset)
            {
                var aim = leg + alpha * offset;
                aim.y = -Mathf.Sqrt(leg.sqrMagnitude-aim.x*aim.x-aim.z*aim.z);
                Assert.AreEqual(leg.magnitude,aim.magnitude,1e-6f);
                Assert.LessOrEqual(Mathf.Abs(aim.y-leg.y),.00201f);
                Assert.GreaterOrEqual(clearance+aim.y-leg.y,.00049f);
            }
            Check(left,-shift);
            Check(right,shift);
        }
        Assert.Zero(R32Landing.Fraction(left,Vector3.zero,.0002f));
        Assert.Zero(R32Landing.Fraction(left,Vector3.up,.02f));
        Assert.Zero(R32Landing.Fraction(left,Vector3.zero,float.NaN));
    }

    [TestCase(.012f,.014f,.16f,true)]
    [TestCase(-.001f,.012f,.16f,false)]
    [TestCase(.002f,.028f,.16f,false)]
    [TestCase(.05f,.051f,.16f,false)]
    [TestCase(.011f,.012f,-.06f,false)]
    [TestCase(.011f,.012f,.034f,false)]
    [TestCase(float.NaN,.012f,.16f,false)]
    public void BothShoePatchesAndTheToeGapMustBeSafe(float low,float high,float span,bool ok) =>
        Assert.AreEqual(ok,R32Landing.Flat(low,high,span));
}
