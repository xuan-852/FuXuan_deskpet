using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class BuildBridgePlayer
{
    public static void Build()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("Arm41BridgeHumanoidFixture");
        var skeleton = new List<SkeletonBone>();
        var human = new List<HumanBone>();
        AddSkeleton(root.transform, skeleton);
        var hips = Add("Hips", root.transform, new Vector3(0, 1, 0), skeleton, human);
        var spine = Add("Spine", hips, new Vector3(0, .2f, 0), skeleton, human);
        var chest = Add("Chest", spine, new Vector3(0, .2f, 0), skeleton, human);
        var neck = Add("Neck", chest, new Vector3(0, .15f, 0), skeleton, human);
        Add("Head", neck, new Vector3(0, .15f, 0), skeleton, human);
        foreach (var side in new[] { "Left", "Right" })
        {
            float sign = side == "Left" ? 1 : -1;
            var shoulder = Add(side+"Shoulder", chest, new Vector3(sign*.12f, .13f, 0), skeleton, human);
            var upper = Add(side+"UpperArm", shoulder, new Vector3(sign*.16f, 0, 0), skeleton, human);
            var lower = Add(side+"LowerArm", upper, new Vector3(sign*.26f, 0, 0), skeleton, human);
            Add(side+"Hand", lower, new Vector3(sign*.23f, 0, 0), skeleton, human);
            var thigh = Add(side+"UpperLeg", hips, new Vector3(sign*.14f, -.08f, 0), skeleton, human);
            var shin = Add(side+"LowerLeg", thigh, new Vector3(0, -.45f, .03f), skeleton, human);
            var foot = Add(side+"Foot", shin, new Vector3(0, -.43f, -.03f), skeleton, human);
            Add(side+"Toes", foot, new Vector3(0, -.04f, .13f), skeleton, human);
        }
        var desc = new HumanDescription { skeleton=skeleton.ToArray(), human=human.ToArray(),
            upperArmTwist=.5f, lowerArmTwist=.5f, upperLegTwist=.5f, lowerLegTwist=.5f,
            armStretch=.05f, legStretch=.05f, feetSpacing=0, hasTranslationDoF=false };
        var avatar = AvatarBuilder.BuildHumanAvatar(root, desc);
        if (avatar == null || !avatar.isValid || !avatar.isHuman)
            throw new System.InvalidOperationException("Fixture Humanoid Avatar failed");
        avatar.name = "BridgeFixtureAvatar";
        AssetDatabase.CreateAsset(avatar, "Assets/BridgeFixtureAvatar.asset");
        var animator = root.AddComponent<Animator>();
        animator.avatar = avatar;
        animator.applyRootMotion = false;
        root.AddComponent<BodyPoseCommit>();
        root.AddComponent<BridgePlayerProbe>();

        const string scenePath = "Assets/BridgeProbe.unity";
        EditorSceneManager.SaveScene(scene, scenePath);
        Directory.CreateDirectory("build");
        PlayerSettings.productName = "FuXuan Arm41 Bridge Probe";
        var report = BuildPipeline.BuildPlayer(new[]{scenePath}, "build/Arm41BridgePlayer.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new System.InvalidOperationException(report.summary.result.ToString());
        Debug.Log("ARM41_PLAYER_BUILD_OK");
    }

    private static void AddSkeleton(Transform t, List<SkeletonBone> skeleton) =>
        skeleton.Add(new SkeletonBone { name=t.name, position=t.localPosition,
            rotation=t.localRotation, scale=t.localScale });

    private static Transform Add(string bone, Transform parent, Vector3 position,
        List<SkeletonBone> skeleton, List<HumanBone> human)
    {
        var t = new GameObject(bone).transform;
        t.SetParent(parent, false);
        t.localPosition = position;
        AddSkeleton(t, skeleton);
        foreach (var official in HumanTrait.BoneName)
            if (official.Replace(" ", "") == bone)
            {
                human.Add(new HumanBone { boneName=bone, humanName=official,
                    limit=new HumanLimit { useDefaultValues=true }});
                return t;
            }
        throw new System.ArgumentException(bone);
    }
}
