#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M3;
using NUnit.Framework;
using UnityEngine;

public sealed class Exhibit49Tests
{
    [Test]
    public void ExistingProfileKeepsItsPolicyAndNewComponentPublishesASelector()
    {
        var yaml = FxProfile.Read(Path.Combine(Application.streamingAssetsPath, "Profiles"), "r48");
        var slot = new FxPort<Func<float,float,int,int>>("stage/exhibit-side");
        using var old = FxRuntime.Compile(yaml,true);
        Assert.IsFalse(old.HasPort(slot));
        using var selected = FxRuntime.Compile(yaml.Replace("  - ink.stars48",
            "  - ink.stars48\n  - stage.exhibit49"),true);
        using var startup = new FxGraph(selected.Units.Where(u => u.Id == "stage.exhibit49"),3);
        startup.Run(FxDomain.Startup,null);
        var choose = startup.Read(slot);
        Assert.AreEqual(-1, choose(3,.5f,0));
        Assert.AreEqual(1, choose(.5f,3,0));
        Assert.AreEqual(0, choose(3,.5f,1));
    }

    [Test]
    public void OneWorkKeepsItsSideAndCannotBorrowSpaceFromAnotherScreen()
    {
        var stage = new DesktopStageSpace(1500,.2f,.8f,300,true);
        Assert.IsTrue(FxExhibit49.Fits(stage,1100,1100,100,140,-1));
        Assert.IsFalse(FxExhibit49.Fits(stage,1100,1100,100,140,1));
        Assert.IsFalse(FxExhibit49.Fits(stage,1100,1200,100,140,-1));
        Assert.IsFalse(FxExhibit49.Fits(stage,1100,820,100,140,-1));
        Assert.IsFalse(Studio47Light.Fits(stage,1100,1100,100,140));
        Assert.AreEqual(0, FxExhibit49.Choose(1.91f,1.91f));
        Assert.AreEqual(0, FxExhibit49.Choose(float.NaN,4));
        Assert.AreEqual(0, FxExhibit49.Choose(3,float.PositiveInfinity));
        Assert.AreEqual(-1, FxExhibit49.Choose(3,2));
        Assert.AreEqual(-1, FxExhibit49.Choose(2,3,-1));
        Assert.AreEqual(0, FxExhibit49.Choose(1,3,-1));
    }

    [Test]
    public void CameraAndTravelSpaceFollowTheSameAnchor()
    {
        var a = FxExhibit49.ViewBounds(2.14f,5,-1);
        var b = FxExhibit49.ViewBounds(5,2.14f,1);
        Assert.AreEqual(-b.y,a.x,.0001f);
        Assert.AreEqual(-b.x,a.y,.0001f);
        Assert.That(a.x, Is.EqualTo(-1.70f).Within(.001f));
        Assert.AreEqual(Vector2.zero,FxExhibit49.ViewBounds(1,5,-1));
        foreach (int side in new[] { -1,1 })
        {
            const float width = 3.52f;
            float anchor = width * FxExhibit49.CropAnchor(side);
            float centre = anchor + FxExhibit49.Centre(side).x;
            Assert.Greater(centre-FxExhibit49.Radius,0);
            Assert.Less(centre+FxExhibit49.Radius,width);
            float eye = .218f;
            Assert.Less(FxExhibit49.Hub(side,eye).y+R40Orbit.Small,eye-.08f);
        }
    }

    [TestCase(-1,-1)]
    [TestCase(1,1)]
    [TestCase(1,-1)]
    public void OnlyAMeasuredPenSweepAndOutwardReleaseCanExpandTheWork(int palm, int display)
    {
        // Ideal post-commit samples exercise the orbit contract, not the rig's IK.
        var hub = FxExhibit49.Hub(palm,.29f);
        var target = FxExhibit49.Centre(display);
        var held = hub+new Vector3(.03f*palm,-.16f,0);
        var art = new R40Orbit(new[] {Vector3.zero},hub,false,palm,display);
        int frame = 0;
        void Observe(Vector3 tip, bool solved = true) =>
            art.Observe(frame++,tip,held,true,solved,.02f,target,FxExhibit49.Radius);
        Observe(hub);
        Observe(hub);
        Observe(art.Goal);
        Assert.AreEqual(R40Orbit.Task.Stroke,art.State);
        for(int i=1; i<=40; ++i)
        {
            float a=.04f*i-.91f;
            Observe(hub+new Vector3(-palm*.130f*Mathf.Cos(a),.133f*Mathf.Sin(a),-.076f));
        }
        Assert.AreEqual(R40Orbit.Task.Open,art.State);
        Observe(hub+.56f*palm*Vector3.right);
        Assert.AreEqual(R40Orbit.Task.Open,art.State);
        Observe(hub-.56f*palm*Vector3.right);
        Assert.AreEqual(R40Orbit.Task.Show,art.State);
        for(int i=0; i<400; ++i)
        {
            var previous=art.Centre;
            Observe(held,false);
            Assert.Less(Vector3.Distance(previous,art.Centre),.02f);
            if (Mathf.Abs(art.Centre.x)<.24f) Assert.Less(art.Radius,.22f);
        }
        Assert.Less(Vector3.Distance(art.Centre,target),.002f);
        Assert.AreEqual(FxExhibit49.Radius,art.Radius,.002f);
    }
}
#endif
