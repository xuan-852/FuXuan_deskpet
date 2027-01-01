using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public class R51BodyFlowTests
{
    static string Read(string id) => FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),id);

    [TestCase("r50","body.commit",false)]
    [TestCase("r51","body.commit51",true)]
    public void DailyProfilesKeepDistinctWriters(string profile, string name, bool managed)
    {
        using var g = FxRuntime.Compile(Read(profile),true);
        Assert.AreEqual(name,g.Provider(FxRuntime.Pose));
        Assert.AreEqual(managed,g.HasPort(FxBody51.Coordinator));
        if (managed)
        {
            g.RequirePath(FxBody51.Bearing,FxRuntime.Pose);
            g.RequirePath(FxBody51.Sight,FxRuntime.Pose);
            g.RequirePath(FxBody51.Reach,FxRuntime.Pose);
        }
    }

    [Test]
    public void CommitPairCanBeSwappedWithoutChangingThePlannerOrMotor()
    {
        var upgrade = Read("r50").Replace("  - body.commit","  - body.coordinator51\n  - body.commit51");
        using var g = FxRuntime.Compile(upgrade,true);
        Assert.AreEqual("body.coordinator51",g.Provider(FxBody51.Coordinator));
        Assert.AreEqual("motion.m17",g.Provider(FxRuntime.Worker));
    }

    [TestCase("  - body.coordinator51","")]
    [TestCase("  - body.commit51","  - body.commit")]
    [TestCase("  - body.commit51","  - body.commit51\n  - body.commit")]
    public void MissingOrBypassedCoordinatorCannotStart(string needle, string value)
    {
        Assert.Catch<Exception>(() => FxRuntime.Compile(Read("r51").Replace(needle,value),true));
    }

    [TestCase("Bearing",H.Hips,false,false,true,true)]
    [TestCase("Bearing",H.LeftFoot,false,false,false,false)]
    [TestCase("Bearing",H.RightHand,true,false,true,false)]
    [TestCase("Reach",H.LeftHand,true,false,false,true)]
    [TestCase("Reach",H.LeftHand,true,true,false,false)]
    [TestCase("Reach",H.LeftFoot,true,false,true,false)]
    [TestCase("Reach",H.RightEye,true,false,true,false)]
    [TestCase("Sight",H.RightEye,true,false,true,true)]
    [TestCase("Sight",H.Spine,true,false,true,false)]
    [TestCase("Sight",H.LeftShoulder,true,false,true,false)]
    public void ProposalDoesNotOwnTheWholeRig(string part,H bone,bool studying,bool supported,bool resting,bool allowed)
    {
        var type = typeof(FxBody51).Assembly.GetType("BodyCoordinator51",true);
        var method = type.GetMethod("CanWrite",BindingFlags.Static|BindingFlags.NonPublic);
        var role = Enum.Parse(method.GetParameters()[0].ParameterType,part);
        Assert.AreEqual(allowed,method.Invoke(null,new object[]{role,bone,studying,supported,resting}));
    }
}
