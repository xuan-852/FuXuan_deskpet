using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class M21GarmentTests
{
    [Test]
    public void FrontPanelCanYieldButCannotPushThroughLeg()
    {
        var section = new[] {
            new M21Garment.Point(Vector3.forward*.140f,M21Garment.Kind.Cloth),
            new M21Garment.Point(Vector3.forward*.135f,M21Garment.Kind.Body)
        };
        float limit=M21Garment.Support(section,Vector3.forward,0,1);
        Assert.GreaterOrEqual(limit,.135f);
        Assert.Less(M21Garment.Support(new[] {section[0]},Vector3.forward,0,1),.14f);
        Assert.That(M21Garment.Support(section,Vector3.back,0,1),Is.Zero);
        Assert.That(M21Garment.Support(section,Vector3.forward,.2f,1),Is.Zero);
    }

    [Test]
    public void SeparationPreservesReachAndLimitsOutliers()
    {
        Vector3 ray=new Vector3(-.16f,-.45f,.2f);
        Vector3 pressure=Vector3.right*.08f;
        float angle=M21Garment.Reach(ray,pressure,out var axis);
        Vector3 moved=Quaternion.AngleAxis(angle,axis)*ray;
        Assert.That(moved.magnitude,Is.EqualTo(ray.magnitude).Within(1e-5f));
        Assert.That(moved.x-ray.x,Is.EqualTo(pressure.x).Within(1e-5f));
        Assert.That(M21Garment.Reach(ray,10*pressure,out _),Is.EqualTo(18));
        Assert.That(M21Garment.Reach(ray,Vector3.zero,out _),Is.Zero);
        Assert.That(M21Garment.Reach(ray,ray,out _),Is.Zero);
    }

    [Test]
    public void UsesNearestFaceWithoutSnappingOnTies()
    {
        Vector3 Normal(float a,float b) =>
            M21Garment.ClosestNormal(Vector3.right,Vector3.forward,.08f,a,b,1);
        Assert.That(Normal(.07f,.07f),Is.EqualTo(Vector3.right));
        Vector3 v=Normal(.03f,.08f);
        Assert.That(v.z,Is.Positive);
        Assert.That(v.magnitude,Is.EqualTo(1).Within(1e-5f));
        Assert.That(Vector3.Angle(v,Vector3.right),Is.LessThan(30.001f));
        Assert.That(Normal(.08f,.03f).z, Is.EqualTo(-v.z).Within(1e-5f));
    }

    [Test]
    public void ContactIsLocalToTheFingerAndItsSideOfTheSkirt()
    {
        float Pressure(float x,float y=0,float z=0,float scale=1)
        {
            var point=new Vector3(x,y,z)*scale;
            var finger=new Vector3(.175f,0,0)*scale;
            return M21Garment.DrapePressure(new[]{point},new[]{finger},Vector3.right,scale);
        }
        Assert.Less(Pressure(.152f),0);
        Assert.That(Pressure(.186f),Is.EqualTo(.014f).Within(.00001f));
        Assert.That(Pressure(.186f,scale:2),Is.EqualTo(.028f).Within(.00001f));
        Assert.Less(Pressure(.195f,.03f),0);
        Assert.Less(Pressure(.195f,0,.03f),0);
        Assert.Less(Pressure(.186f,.01f),Pressure(.186f));
    }

    [Test]
    public void PressureIsBoundedAtContactAndDecaysInFreeSpace()
    {
        float a=0;
        for(int i=0;i<20;i++)
        {
            float next=M21Garment.Yield(a,.03f,.03f,1);
            Assert.LessOrEqual(next-a,.00421f);
            a=next;
        }
        Assert.That(a,Is.EqualTo(.02f).Within(.00001f));
        Assert.AreEqual(a,M21Garment.Yield(a,0,.03f,1));
        Assert.AreEqual(a,M21Garment.Yield(a,-.0005f,.03f,1));
        Assert.Greater(M21Garment.Yield(a,-.008f,.03f,1),a-.0006f);
        for(int i=0;i<50;i++) a=M21Garment.Yield(a,-.008f,.03f,1);
        Assert.AreEqual(0f,a);
    }

    [Test]
    public void HandoffForgetsPressureAndWithdrawalDirection()
    {
        var arm=new M21Garment.ArmContact();
        var panel=new[]{Vector3.right*.186f};
        var fingers=new[]{Vector3.right*.175f};
        for(int i=0;i<12;i++)
            arm.Resolve(Vector3.right,.016f,.18f,panel,fingers,.03f,1,out _);
        Assert.Greater(arm.Yielded,0f);
        var uninterrupted=arm;
        Assert.Greater(uninterrupted.Resolve(Vector3.right,0,0,panel,fingers,.03f,1,out _).x,0f);
        arm.Reset();
        Assert.AreEqual(0f,arm.Yielded);
        Assert.AreEqual(Vector3.zero,arm.Resolve(Vector3.right,0,0,panel,fingers,.03f,1,out _));
        arm.Reset();
        var fresh=arm.Resolve(Vector3.forward,.016f,.18f,panel,fingers,.03f,1,out _);
        Assert.That(fresh.z,Is.EqualTo(.015f).Within(.00001f));
        Assert.AreEqual(0f,fresh.x);
    }

    [Test]
    public void TheSameApproachDependsOnWhatIsWorn()
    {
        float Limit(float size,M21Garment.Kind kind) => M21Garment.Support(
            new[] {new M21Garment.Point(Vector3.right*.18f*size,kind)},Vector3.right,0,size);
        Assert.That(Limit(2,M21Garment.Kind.Cloth),Is.EqualTo(2*Limit(1,M21Garment.Kind.Cloth)).Within(.00001f));
        Assert.Greater(Limit(1,M21Garment.Kind.Trim),Limit(1,M21Garment.Kind.Cloth));
        Assert.AreEqual(M21Garment.Kind.Ignore,M21Garment.OfficialSlot("下裙+"));
        Assert.AreEqual(M21Garment.Kind.Cloth,M21Garment.OfficialSlot("下裙"));
    }
}
