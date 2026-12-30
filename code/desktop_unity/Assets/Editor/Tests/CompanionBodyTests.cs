using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class CompanionBodyTests
{
    [Test]
    public void ResidentRequiresOptInAndLegacyWins()
    {
        Assert.False(CompanionBody.Requested(new[] { "-h42collar1" }));
        Assert.True(CompanionBody.Requested(new[] { "-h42resident" }));
        Assert.False(CompanionBody.Requested(new[] { "-h42legacy", "-h42resident" }));
    }

    static int ListenerCount(BodyPoseCommit commit)
    {
        var field = typeof(BodyPoseCommit).GetField("PoseCommitted", BindingFlags.Instance | BindingFlags.NonPublic);
        var listeners = (System.Delegate)field.GetValue(commit);
        return listeners?.GetInvocationList().Length ?? 0;
    }

    [TestCase(1f)]
    [TestCase(.7f)]
    public void OneCommitOneSolverOneDrapeWithVersionedCollar(float scale)
    {
        var model = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            var rig = model.GetComponentInChildren<Animator>(true);
            var profile = CharacterRigAdaptation.FromEntry(null);
            var binding = CompanionBody.Bind(model, rig, profile);
            Assert.AreSame(binding, CompanionBody.Bind(model, rig));
            Assert.AreSame(profile, binding.Adaptation);
            Assert.AreSame(rig, binding.Commit.Rig);
            model.transform.localScale = Vector3.one * scale;
            var cloth = binding.InstallPhysics(true);
            Assert.AreSame(cloth, H34Cloth.Bind(model));
            Assert.AreEqual("spec=1|H35=0|H38=off|locks=0", binding.ResidentPhysics);
            int baseline = ListenerCount(binding.Commit);
            binding.EnableResidentPhysics(true);
            binding.EnableResidentPhysics(true);
            StringAssert.IsMatch(@"^spec=1\|H35=1\|H38=v2\|locks=[1-9][0-9]*$", binding.ResidentPhysics);
            binding.EnableResidentPhysics(false);
            StringAssert.Contains("|H38=v1|", binding.ResidentPhysics);
            Assert.AreEqual(1, model.GetComponents<BodyPoseCommit>().Length);
            Assert.AreEqual(1, model.GetComponents<FuXuanProceduralMotion>().Length);
            Assert.AreEqual(1, model.GetComponents<FuXuanSpringBone>().Length);
            var commit = binding.Commit;
            Assert.AreEqual(baseline + 1, ListenerCount(commit));
            Object.DestroyImmediate(binding);
            Assert.AreEqual(baseline, ListenerCount(commit));
        }
        finally { Object.DestroyImmediate(model); }
    }

    [Test]
    public void FringeFollowsHeadAndDoesNotChangeSharedMaterial()
    {
        var model = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            var rig = model.GetComponentInChildren<Animator>(true);
            var binding = CompanionBody.Bind(model, rig);
            var head = rig.GetBoneTransform(HumanBodyBones.Head);
            var forward = model.transform.TransformDirection(binding.Motion.LocalCharacterForward);
            Assert.AreEqual(1f, binding.FaceFront.w);
            Assert.Greater(Vector3.Dot((Vector3)binding.FaceFront, forward), .999f);
            head.rotation = Quaternion.AngleAxis(180f, Vector3.up) * head.rotation;
            Assert.Less(Vector3.Dot((Vector3)binding.FaceFront, forward), -.999f);
            var skin = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var mat = System.Array.Find(skin.sharedMaterials, m => m && m.HasProperty("_ThroughHairAlpha"));
            Assert.IsNotNull(mat);
            Assert.IsTrue(mat.HasProperty("_FXFaceFront"));
            Assert.AreEqual(0f, mat.GetVector("_FXFaceFront").w);
        }
        finally { Object.DestroyImmediate(model); }
    }

    [Test]
    public void NoHumanoidOrHairIsASafeFallback()
    {
        var model = new GameObject("No contacts");
        try
        {
            var binding = CompanionBody.Bind(model, null);
            binding.EnableResidentPhysics(true);
            Assert.IsNull(binding.Commit);
            Assert.AreEqual(Vector4.zero, binding.FaceFront);
            Assert.AreEqual("spec=0|H35=0|H38=off|locks=0", binding.ResidentPhysics);
        }
        finally { Object.DestroyImmediate(model); }
    }

    [Test]
    public void MissingShoulderRetainsDrapeAndSkipsCollar()
    {
        var model = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            var binding = CompanionBody.Bind(model, model.GetComponentInChildren<Animator>(true));
            binding.InstallPhysics(true);
            foreach (var bone in model.GetComponentsInChildren<Transform>(true))
                if (bone.name == "肩.L") bone.name = "Alternate shoulder";
            binding.EnableResidentPhysics(true);
            Assert.AreEqual("spec=1|H35=1|H38=off|locks=0", binding.ResidentPhysics);
        }
        finally { Object.DestroyImmediate(model); }
    }

    [Test]
    public void LoadedShoulderReducesLateralPush()
    {
        Vector3 anchor = new Vector3(1, .55f, .5f);
        Vector3 free = H38Collar.Project(anchor, Vector3.down, .3f, Vector3.down);
        Vector3 loaded = H38Collar.Project(anchor, Vector3.down, .3f, Vector3.down, 1);
        Assert.Less(loaded.x, free.x);
        Assert.Greater(loaded.z, free.z);
    }
}
