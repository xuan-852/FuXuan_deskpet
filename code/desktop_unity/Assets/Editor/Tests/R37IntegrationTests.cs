using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R37IntegrationTests
{
    [TestCase("r36",98,false,false,false,false)]
    [TestCase("r37focus",99,true,false,false,false)]
    [TestCase("r37space",99,true,true,false,false)]
    [TestCase("r37pose",101,true,true,true,false)]
    [TestCase("daily",102,true,true,true,true)]
    public void SwapByAssemblyOnly(string name,int size,bool focus,bool space,bool pose,bool extend)
    {
        using var graph=FxRuntime.Compile(File.ReadAllText(Path.Combine(
            Application.streamingAssetsPath,"Profiles",name+".yaml")),true);
        var ids=graph.Units.Select(u=>u.Id).ToArray();
        Assert.AreEqual(size,ids.Length);
        Assert.AreEqual("planner.m18",graph.Provider(FxRuntime.Brain));
        Assert.AreEqual("motion.m17",graph.Provider(FxRuntime.Worker));
        Assert.AreEqual(space?"workspace.priority37":"workspace.verify",graph.Provider(FxRuntime.Clearance));
        Assert.AreEqual(focus,ids.Contains("attention.shared37"));
        Assert.AreEqual(pose,ids.Contains("body.bearing37"));
        Assert.AreEqual(pose,ids.Contains("pose.poise37"));
        Assert.AreEqual(extend,ids.Contains("life.extension37"));
        Assert.AreEqual(1,ids.Count(id=>id=="body.commit"));
    }

    static R32Workspace.Layout Body => new R32Workspace.Layout { Width=2560,Height=1600,Top=1234,
        Bottom=1528,Center=1400,HalfWidth=68,MinCenter=120,MaxCenter=2440,PixelsPerMetre=200 };
    static R32Workspace.Sample Parked(bool fresh=true,int keys=4,int moves=0) =>
        new R32Workspace.Sample(.547f,.873f,16000,keys,moves,true,-1,-1,fresh);

    [Test]
    public void RenewedAreaRequiresNewInputAndAnotherConfirmedSampleForMotion()
    {
        var w=new R37Workspace();
        for (int i=1;i<=4;i++)
        {
            var s=Parked();
            Assert.AreEqual(i>=3,w.Reserve(i*.25,1,s,Body,true));
            Assert.AreEqual(i==4,w.Evaluate(i*.25,1,s,Body,true,true,0,0).RequestPixels!=0);
        }
        Assert.IsFalse(w.Reserve(1.25,1,Parked(),Body,false));
        Assert.IsFalse(w.Fallback);
    }

    [Test]
    public void PointerCannotOverrideRemoteCaretOrInterruptedAuthority()
    {
        var w=new R37Workspace();
        for (int i=1;i<=8;i++)
        {
            var s=new R32Workspace.Sample(.547f,.873f,16000,5,0,true,.1f,.1f);
            Assert.IsFalse(w.Reserve(i*.25,1,s,Body,true));
            Assert.AreEqual(0,w.Evaluate(i*.25,1,s,Body,true,true,0,0).RequestPixels);
        }
        Assert.IsFalse(w.Reserve(3,1,Parked(),Body,true));
        Assert.IsFalse(w.Reserve(3.25,1,Parked(),Body,true));
        Assert.IsFalse(w.Reserve(3.5,2,Parked(),Body,true));
        Assert.IsFalse(w.Reserve(3.75,2,Parked(false),Body,true));
        Assert.IsFalse(w.Reserve(4,2,Parked(true,5,2),Body,true));
        Assert.IsFalse(w.Reserve(4.25,2,Parked(true,0),Body,true));
    }

    [Test]
    public void PriorityOnlyYieldsAndCannotForceAnUnreadyBodyToMove()
    {
        var w=new R37Workspace();
        var s=new R32Workspace.Sample(.1f,.1f,10,5,1,true,.547f,.873f);
        for (int i=1;i<=5;i++)
        {
            Assert.AreEqual(i>=2,w.Reserve(i*.25,1,s,Body,true));
            Assert.AreEqual(0,w.Evaluate(i*.25,1,s,Body,true,false,0,0).RequestPixels);
        }
        Assert.AreNotEqual(0,w.Evaluate(1.5,1,s,Body,true,true,0,0).RequestPixels);
    }

    [TestCase(-90f)]
    [TestCase(90f)]
    public void OnlyPersistentUnoccupiedProfileMayOfferRestTurn(float yaw)
    {
        var b=new R37Bearing();
        Assert.IsFalse(b.Offer(1,1,yaw,true,out _));
        Assert.IsFalse(b.Offer(1.25,1,yaw,false,out _));
        Assert.IsFalse(b.Offer(1.5,1,yaw,true,out _));
        Assert.IsFalse(b.Offer(1.75,1,yaw,true,out _));
        Assert.IsTrue(b.Offer(2,1,yaw,true,out var target));
        Assert.That(target*Mathf.Sign(yaw),Is.InRange(26f,39f));
        b.Accepted(2);
        for (int i=1;i<=8;i++) Assert.IsFalse(b.Offer(2+i*.25,1,yaw,true,out _));
        Assert.IsFalse(b.Offer(4.25,2,yaw,true,out _));
        Assert.IsFalse(b.Offer(4.5,2,target,true,out _));
    }
}
