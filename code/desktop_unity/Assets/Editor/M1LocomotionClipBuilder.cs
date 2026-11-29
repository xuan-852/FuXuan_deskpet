using System;
using System.Collections.Generic;
using FuXuanPet.Core.M1;
using UnityEditor;
using UnityEngine;

public static class M1LocomotionClipBuilder
{
    private const string Folder = "Assets/Resources/M1/Locomotion";
    private const string Profile = "Assets/Resources/M1/LocomotionProfile.asset";
    private static readonly HumanBodyBones[] Authored =
    {
        HumanBodyBones.Spine, HumanBodyBones.Chest,
        HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot
    };

    [MenuItem("Tools/Fu Xuan/M1/Create locomotion defaults")]
    public static void Build()
    {
        GameObject original = AssetDatabase.LoadAssetAtPath<GameObject>(FuXuanOfficialImporter.ResourcesPrefabPath);
        if (original == null)
            throw new InvalidOperationException("Import the official Fu Xuan prefab first.");

        GameObject fixture = UnityEngine.Object.Instantiate(original);
        try
        {
            var rig = fixture.GetComponentInChildren<Animator>();
            var motion = fixture.AddComponent<FuXuanProceduralMotion>();
            motion.Initialize(fixture);
            motion.Step(1f / 60f);
            Vector3 forward = fixture.transform.TransformDirection(motion.LocalCharacterForward);
            Vector3 pitch = Vector3.Cross(Vector3.down, forward).normalized;
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets/Resources/M1", "Locomotion");

            var profile = AssetDatabase.LoadAssetAtPath<LocomotionProfile>(Profile);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<LocomotionProfile>();
                AssetDatabase.CreateAsset(profile, Profile);
            }
            if (profile.turnLeftClip == null) profile.turnLeftClip = Author(rig, pitch, "TurnLeft", 0.43f, 0, false);
            if (profile.turnRightClip == null) profile.turnRightClip = Author(rig, pitch, "TurnRight", 0.43f, 1, false);
            if (profile.walkStartClip == null) profile.walkStartClip = Author(rig, pitch, "WalkStart", 0.62f, 0, false);
            if (profile.walkLoopClip == null) profile.walkLoopClip = Author(rig, pitch, "WalkLoop", 1.10f, 0, true);
            if (profile.walkStopClip == null) profile.walkStopClip = Author(rig, pitch, "WalkStop", 0.51f, 1, false);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            Debug.Log("[M1.2] locomotion assets ready");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
        }
    }

    private static AnimationClip Author(Animator rig, Vector3 axis, string name, float seconds, int first, bool loop)
    {
        string path = Folder + "/" + name + ".anim";
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing != null) return existing;

        var clip = new AnimationClip { name = name, frameRate = 60f };
        var bones = new Dictionary<HumanBodyBones, Transform>();
        var normal = new Dictionary<HumanBodyBones, Quaternion>();
        foreach (HumanBodyBones id in Authored)
        {
            Transform t = rig.GetBoneTransform(id);
            if (t == null) continue;
            bones[id] = t;
            normal[id] = t.localRotation;
        }
        float[] clock = loop ? new[] { 0f, .25f, .5f, .75f, 1f } : new[] { 0f, .5f, 1f };
        var samples = new Dictionary<HumanBodyBones, List<Quaternion>>();
        foreach (HumanBodyBones id in bones.Keys) samples[id] = new List<Quaternion>();
        for (int key = 0; key < clock.Length; key++)
        {
            foreach (HumanBodyBones id in bones.Keys) bones[id].localRotation = normal[id];
            if (key % 2 == 1)
            {
                int foot = key == 1 ? first : 1 - first;
                Swing(bones, HumanBodyBones.Spine, axis, -4f);
                Swing(bones, HumanBodyBones.Chest, Vector3.forward, foot == 0 ? 2f : -2f);
                Swing(bones, HumanBodyBones.LeftUpperArm, axis, foot == 0 ? -8f : 7f);
                Swing(bones, HumanBodyBones.RightUpperArm, axis, foot == 0 ? 7f : -8f);
                Swing(bones, foot == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, axis, 17f);
                Swing(bones, foot == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, axis, -29f);
            }
            foreach (HumanBodyBones id in bones.Keys) samples[id].Add(bones[id].localRotation);
        }

        foreach (HumanBodyBones id in bones.Keys)
        {
            string hierarchy = AnimationUtility.CalculateTransformPath(bones[id], rig.transform);
            string[] channels = { "x", "y", "z", "w" };
            for (int component = 0; component < channels.Length; component++)
            {
                var keys = new Keyframe[clock.Length];
                for (int key = 0; key < keys.Length; key++)
                    keys[key] = new Keyframe(clock[key] * seconds, samples[id][key][component]);
                var curve = new AnimationCurve(keys);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(
                    hierarchy, typeof(Transform), "m_LocalRotation." + channels[component]), curve);
            }
        }

        clip.EnsureQuaternionContinuity();
        AssetDatabase.CreateAsset(clip, path);
        return clip;
    }

    private static void Swing(Dictionary<HumanBodyBones, Transform> bones, HumanBodyBones id, Vector3 axis, float angle)
    {
        if (bones.TryGetValue(id, out Transform bone))
            bone.rotation = Quaternion.AngleAxis(angle, axis) * bone.rotation;
    }
}
