#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public class R43FlightTests
{
    static R43Flight.Input Calm(float dt=.02f)=>new R43Flight.Input { Dt=dt };
    static R43Flight.Light At(Vector3 p)
    {
        var l=new R43Flight.Light();
        R43Flight.Advance(ref l,p,Vector3.zero,.9f,.8f,false,Calm(),out _);
        return l;
    }

    [Test] public void OnlyConsecutiveContactOnTheSameHandConveysMotion()
    {
        var c=new R43Flight.Contact();
        var x=Vector3.right*.009f;
        Vector3 Read(int f,int handle,int arm,float n,bool ok=true,bool pushed=true)=>
            c.Read(f,handle,arm,n*x,.02f,ok,pushed);
        Assert.AreEqual(Vector3.zero,Read(2,3,1,0));
        Assert.Greater(Read(3,3,1,1).x,.4f);
        Assert.AreEqual(Vector3.zero,Read(4,3,-1,2));
        Assert.AreEqual(Vector3.zero,Read(5,1,-1,3));
        Assert.AreEqual(Vector3.zero,Read(6,1,-1,4,false));
        Assert.AreEqual(Vector3.zero,Read(7,1,-1,5));
        Assert.AreEqual(Vector3.zero,Read(8,1,-1,6,true,false));
        Assert.AreEqual(Vector3.zero,Read(10,1,-1,7));
        Assert.AreEqual(Vector3.zero,Read(11,1,-1,90));
        Assert.AreEqual(Vector3.zero,Read(12,1,-1,90));
    }

    [Test] public void AStrokeLeavesALocalWakeOnly()
    {
        var p=new Vector3(.02f,0,0);
        var q=new Vector3(0,0,.21f);
        var near=At(p);
        var behind=At(q);
        var hand=Calm();
        hand.Touch=true;
        hand.Velocity=Vector3.right*.64f;
        Assert.IsTrue(R43Flight.Advance(ref near,p,Vector3.zero,1,.65f,false,hand,out _));
        Assert.IsFalse(R43Flight.Advance(ref behind,q,Vector3.zero,1,.65f,false,hand,out _));
        float x=near.Position.x;
        for(int i=0;i<17;i++) R43Flight.Advance(ref near,p,Vector3.zero,1,.65f,false,Calm(),out _);
        Assert.Greater(near.Position.x,x+.12f);
        Assert.AreEqual(q,behind.Position);
    }

    [Test] public void ContactAndGlowAloneCannotDisplace()
    {
        var l=At(Vector3.zero);
        l.Charge=1;
        var hand=Calm();
        hand.Touch=true;
        for(int i=0;i<80;i++)
            Assert.IsFalse(R43Flight.Advance(ref l,Vector3.zero,Vector3.up,1,1,false,hand,out _));
        Assert.AreEqual(Vector3.zero,l.Position);
    }

    [TestCase(1f)]
    [TestCase(-1f)]
    public void WindFollowsTheTravellingFrontAndRespectsPinnedTargets(float sign)
    {
        var at=At(Vector3.zero);
        var pin=At(Vector3.zero);
        var wind=Calm();
        wind.Wind=Vector3.right*1.18f*sign;
        Assert.AreEqual(1f,wind.GustAt(Vector3.zero));
        Assert.AreEqual(.19140625f,wind.GustAt(Vector3.right*.51f),.0001f);
        Assert.AreEqual(0f,wind.GustAt(Vector3.right*.68f),.0001f);
        Assert.AreEqual(0f,wind.GustAt(Vector3.left*.73f));
        wind.Front=.32f;
        Assert.Greater(wind.GustAt(Vector3.right*.32f*sign),
            wind.GustAt(Vector3.left*.32f*sign));
        float x=0;
        for(int i=0;i<38;i++)
        {
            wind.Front=(i-10)*.0292f;
            R43Flight.Advance(ref at,Vector3.zero,Vector3.zero,1,1,false,wind,out _);
            R43Flight.Advance(ref pin,Vector3.zero,Vector3.zero,1,1,true,wind,out _);
            x=Mathf.Max(x,sign*at.Position.x);
        }
        Assert.Greater(x,.38f);
        Assert.AreEqual(Vector3.zero,pin.Position);
        for(int i=0;i<460;i++)
            R43Flight.Advance(ref at,Vector3.zero,Vector3.zero,1,1,false,Calm(),out _);
        Assert.AreEqual(Vector3.zero,at.Position);
        Assert.AreEqual(Vector3.zero,at.Velocity);
    }

    [Test] public void WindResponseIsStableAcrossFrameRates()
    {
        float Peak(float dt)
        {
            float displacement=0;
            var l=At(Vector3.zero);
            var air=Calm(dt);
            air.Wind=Vector3.left;
            for(int i=0;i<6f/dt;i++)
            {
                air.Front=i*dt*1.46f-.6f;
                R43Flight.Advance(ref l,Vector3.zero,Vector3.up,.8f,.5f,false,air,out _);
                displacement=Mathf.Max(displacement,-l.Position.x);
            }
            return displacement;
        }
        float fine=Peak(1/90f);
        Assert.Greater(fine,.2f);
        Assert.AreEqual(fine,Peak(1/24f),.10f);
    }

    [Test] public void FallingBackIntoARotatingClusterDoesNotProduceAnotherRelease()
    {
        var p=Vector3.right*.31f;
        var l=At(p);
        var wind=Calm();
        wind.Wind=Vector3.right;
        wind.Front=.31f;
        for(int i=0;i<12;i++)
            R43Flight.Advance(ref l,p,Vector3.up,.89f,.93f,false,wind,out _);
        Assert.Greater(l.Freedom,0);
        float before=l.Position.x;
        R43Flight.Advance(ref l,p+Vector3.right*.1f,Vector3.up,.89f,.93f,false,Calm(),out _);
        Assert.Less(l.Position.x-before,.035f);
        for(int i=0;i<375;i++)
        {
            var home=Quaternion.Euler(0,i,0)*p;
            R43Flight.Advance(ref l,home,Vector3.up,.89f,.93f,false,Calm(),out _);
        }
        Assert.AreEqual(0,l.Excursion);
        Assert.AreEqual(Vector3.zero,l.Velocity);
    }

    [Test] public void NewLightNeverBridgesAMissingFrame()
    {
        var l=At(Vector3.zero);
        var hand=Calm(.23f);
        hand.Touch=true;
        hand.Velocity=Vector3.right;
        var home=new Vector3(.1f,0,0);
        Assert.IsFalse(R43Flight.Advance(ref l,home,Vector3.zero,.9f,.8f,false,hand,out _));
        Assert.AreEqual(home,l.Position);
        Assert.AreEqual(Vector3.zero,l.Velocity);
    }
}
#endif
