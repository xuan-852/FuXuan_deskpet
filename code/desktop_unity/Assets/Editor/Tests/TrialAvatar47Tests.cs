#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using FuXuanPet.Core.M4;
using UnityEngine;

// No file or environment probes outside the checked-in profiles. The actual
// reviewed AssetBundle is intentionally absent from the test assembly.
public sealed class TrialAvatar47Tests
{
    const string Task = @"E:\FuXuanLab\scratch\AvatarHarness";
    const string Account = Task + @"\Dragon01";
    const string Player = Task + @"\player\DesktopPet_Data";

    static string Env(string key)
    {
        switch (key)
        {
            case "FU_XUAN_VISUAL_CAPTURE": return "0";
            case "FX_DRAGON47":
            case "FU_XUAN_NO_CLOUD":
            case "FX_R26_REVIEW":
            case "FX_R32_PROBE": return "1";
            default: return Account;
        }
    }

    static FxGraph Compile(string name) => FxRuntime.Compile(
        FxProfile.Read(Path.Combine(Application.streamingAssetsPath, "Profiles"), name), true);

    [Test]
    public void OnlyExplicitTrialOffersTheRigWithoutOpeningIt()
    {
        using var regular = Compile("r47");
        using var trial = Compile(TrialAvatar47.Profile);
        Assert.IsFalse(regular.HasPort(TrialAvatar47.Port));
        Assert.AreEqual(TrialAvatar47.Id, trial.Provider(TrialAvatar47.Port));
        Assert.AreEqual(FxDomain.Startup, trial.Units.Single(u => u.Id == TrialAvatar47.Id).Domain);
        Assert.AreEqual(0, trial.Applied(TrialAvatar47.Id));
        Assert.AreEqual("motion.m17", trial.Provider(FxRuntime.Worker));
        CollectionAssert.AreEquivalent(regular.Units.Select(u => u.Id),
            trial.Units.Where(u => u.Id != TrialAvatar47.Id).Select(u => u.Id));
    }

    [Test]
    public void EyeRigReplacesExactlyOneTrialProvider()
    {
        using var trial = Compile(TrialAvatar47.Profile);
        using var eyes = Compile(TrialAvatar47.EyesProfile);
        Assert.AreEqual(TrialAvatar47.EyesId, eyes.Provider(TrialAvatar47.Port));
        Assert.AreEqual(0, eyes.Applied(TrialAvatar47.EyesId));
        CollectionAssert.AreEquivalent(trial.Units.Where(u => u.Id != TrialAvatar47.Id).Select(u => u.Id),
            eyes.Units.Where(u => u.Id != TrialAvatar47.EyesId).Select(u => u.Id));
        Assert.IsTrue(TrialAvatar47.Matches(TrialAvatar47.EyesProfile, TrialAvatar47.EyesId));
        Assert.IsFalse(TrialAvatar47.Matches(TrialAvatar47.Profile, TrialAvatar47.EyesId));
        Assert.IsFalse(TrialAvatar47.Matches(TrialAvatar47.EyesProfile, TrialAvatar47.Id));
        Assert.IsFalse(TrialAvatar47.Matches("r47", TrialAvatar47.EyesId));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47eyes-custom", "C", Account, Player, Env));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47eyes", "B", Account, Player, Env));
        Assert.IsFalse(TrialAvatar47.Reviewed(new byte[23590414], true));
    }

    [Test]
    public void HumanoidGazeSurvivesRenamedJointsWithoutAcceptingAnotherActor()
    {
        var actor = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        var other = new GameObject("other actor");
        try
        {
            var rig = actor.GetComponentInChildren<Animator>();
            foreach (var id in new[] { HumanBodyBones.Head, HumanBodyBones.LeftEye, HumanBodyBones.RightEye })
                rig.GetBoneTransform(id).name = id.ToString();
            var gaze = rig.gameObject.AddComponent<FuXuanLookAtController>();
            gaze.Initialize(rig.gameObject, null);
            Assert.IsFalse(gaze.BindHumanoidGaze(other.AddComponent<Animator>()));
            Assert.IsTrue(gaze.BindHumanoidGaze(rig));
            gaze.SetGazeTarget(1f, .5f);
            gaze.Step(.04f);
            Assert.Greater(gaze.CurrentEyeAnglesDeg.x, 1f);
            Assert.Greater(gaze.CurrentEyeAnglesDeg.y, .5f);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(actor);
            UnityEngine.Object.DestroyImmediate(other);
        }
    }

    [TestCase("FX_DRAGON47")]
    [TestCase("FU_XUAN_NO_CLOUD")]
    [TestCase("FU_XUAN_VISUAL_CAPTURE")]
    [TestCase("FX_R26_REVIEW")]
    [TestCase("FX_R32_PROBE")]
    [TestCase("FU_XUAN_DATA")]
    [TestCase("USERPROFILE")]
    [TestCase("LOCALAPPDATA")]
    [TestCase("APPDATA")]
    [TestCase("TEMP")]
    [TestCase("TMP")]
    public void RefusesMissingIsolation(string omitted)
    {
        Assert.IsTrue(TrialAvatar47.IsTrial("r47eyes", "C", Account, Player, Env));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47eyes", "C", Account, Player,
            key => key == omitted ? null : Env(key)));
        Assert.IsTrue(TrialAvatar47.IsTrial("r47dragon", "C", Account, Player, Env));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47dragon", "C", Account, Player,
            key => key == omitted ? null : Env(key)));
    }

    [Test]
    public void RejectsOrdinaryProfileMissingCeilingAndOtherPlayers()
    {
        Assert.IsFalse(TrialAvatar47.IsTrial("r47", "C", Account, Player, Env));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47dragon", "", Account, Player, Env));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47dragon", "C", Account,
            Task + @"\..\Other\player\DesktopPet_Data", Env));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47dragon", "C", Account,
            Task + @"\install\DesktopPet_Data", Env));
        Assert.IsFalse(TrialAvatar47.IsTrial("r47dragon", "C", Account, Account, Env));
    }

    [Test]
    public void MeasuredLegScaleRequiresVerifiedRigAndKnownWorker()
    {
        // Independent v3 FBX hip/knee/foot distances versus the SOMA skeleton.
        // These are fixtures only. Runtime uses M9Retarget.Calibrate directly.
        const float measured = (2 * (.31060604f + .41988266f)) / (.85530784f + .85631081f);
        const float stage = .811783433f;
        Assert.AreEqual(.951051f, M17TestChannel.MetricRatio(measured, stage, true), 1e-5f);
        Assert.AreEqual(1f, M17TestChannel.MetricRatio(stage, stage, false));
        Assert.Throws<InvalidDataException>(() => M17TestChannel.MetricRatio(measured, stage, false));
        Assert.Throws<InvalidDataException>(() => M17TestChannel.MetricRatio(measured, 1f, true));
        Assert.Throws<InvalidDataException>(() => M17TestChannel.MetricRatio(float.NaN, stage, true));
        Assert.Throws<InvalidDataException>(() => M17TestChannel.MetricRatio(.15f, stage, true));
    }

    [Test]
    public void RigNameDoesNotGrantPreparedCalibration()
    {
        var actor = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            actor.name = "gpt_white_dragon";
            var body = actor.AddComponent<BodyPoseCommit>();
            body.Initialize(actor.GetComponentInChildren<Animator>(true));
            Assert.IsFalse(M17TestChannel.VerifiedTrial(body));
        }
        finally { UnityEngine.Object.DestroyImmediate(actor); }
    }

    [Test]
    public void SizeAloneDoesNotAuthorizeAnyPayload()
    {
        Assert.IsFalse(TrialAvatar47.Reviewed(null));
        Assert.IsFalse(TrialAvatar47.Reviewed(Array.Empty<byte>()));
        Assert.IsFalse(TrialAvatar47.Reviewed(new byte[20448469]));
    }
}
#endif
