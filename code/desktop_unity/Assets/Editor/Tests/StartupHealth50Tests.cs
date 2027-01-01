#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using System.Collections.Generic;
using NUnit.Framework;

public sealed class StartupHealth50Tests
{
    static readonly string[] Paths = {
        "desktop/sense", "resident/observed", "world/observation", "body/measured",
        "intent/proposal", "plan/snapshot", "plan/life", "plan/workspace", "plan/locomotion",
        "plan/goal", "body/goal", "body/submitted", "body/dispatch", "body/presented"
    };
    static Dictionary<string,long> Running(long n)
    {
        var frame = new Dictionary<string,long>();
        foreach (string key in Paths) frame[key]=n;
        frame["body/presented"] = n*10;
        return frame;
    }

    [Test]
    public void AnAnimatingBodyAloneDoesNotPass()
    {
        var state=new StartupHealth50();
        var before=Running(0);
        before["body/presented"]=92000;
        Assert.AreEqual("starting",state.Check(before,false,false,false));
        var next=Running(0);
        next["body/presented"]=93000;
        Assert.AreEqual("stalled",state.Check(next,true,false,false));
        Assert.AreEqual("desktop-sense",state.Missing);
    }

    [Test]
    public void AnyStalledBoundaryMustAdvanceAgain()
    {
        foreach(string path in Paths)
        {
            var state=new StartupHealth50();
            state.Check(Running(10),true,false,false);
            var partial=Running(20);
            partial[path]=Running(10)[path];
            Assert.AreEqual("stalled",state.Check(partial,true,false,false),path);
            Assert.AreEqual("ready",state.Check(Running(30),true,false,false),path);
        }
    }

    [Test]
    public void NoHealthyReceiptWhileBlockedOrDegraded()
    {
        var state=new StartupHealth50();
        Assert.AreEqual("starting",state.Check(Running(1),true,false,false));
        Assert.AreEqual("waiting-control",state.Check(Running(2),true,true,false));
        Assert.AreEqual("degraded",state.Check(Running(3),true,false,true));
        var partial=Running(5);
        partial["body/dispatch"]=4;
        Assert.AreEqual("unmatched-receipts",state.Check(partial,true,false,false));
        Assert.AreEqual("ready",state.Check(Running(6),true,false,false));
    }
}
#endif
