using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class M1LandingClipBuilder
{
    private const string AssetPath = "Assets/Resources/M1/LandingCushionPlaceholder.anim";
    private const string ProfilePath = "Assets/Resources/M1/LandingProfile.asset";
    private const float PeakTime = 0.21f;
    private const float Duration = 0.6f;

    [MenuItem("Tools/Fu Xuan/M1/Regenerate landing placeholder")]
    public static void Build()
    {
        GameObject original = AssetDatabase.LoadAssetAtPath<GameObject>(FuXuanOfficialImporter.ResourcesPrefabPath);
        if (original == null)
            throw new InvalidOperationException("Import the official Fu Xuan prefab before generating the M1 landing placeholder.");

        GameObject fixture = UnityEngine.Object.Instantiate(original);
        try
        {
            var animator = fixture.GetComponentInChildren<Animator>();
            var procedural = fixture.AddComponent<FuXuanProceduralMotion>();
            procedural.Initialize(fixture);
            procedural.Step(1f / 60f);
            Vector3 forward = fixture.transform.TransformDirection(procedural.LocalCharacterForward);
            Vector3 hipAxis = Vector3.Cross(Vector3.down, forward).normalized;
            Vector3 torsoAxis = -hipAxis;
            var joints = new Dictionary<HumanBodyBones, Transform>();
            var neutral = new Dictionary<HumanBodyBones, Quaternion>();
            foreach (HumanBodyBones id in new[]
            {
                HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.LeftLowerLeg,
                HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm
            })
            {
                Transform bone = animator.GetBoneTransform(id);
                if (bone == null)
                    throw new InvalidOperationException($"Official prefab is missing {id}.");
                joints.Add(id, bone);
                neutral.Add(id, bone.localRotation);
            }

            Transform hips = joints[HumanBodyBones.Hips];
            Vector3 neutralHips = hips.localPosition;
            Vector3 neutralFeet = MidFeet(joints);
            Quaternion leftFoot = joints[HumanBodyBones.LeftFoot].rotation;
            Quaternion rightFoot = joints[HumanBodyBones.RightFoot].rotation;

            foreach (HumanBodyBones id in new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg })
                Swing(joints[id], hipAxis, 36f);
            foreach (HumanBodyBones id in new[] { HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg })
                Swing(joints[id], -hipAxis, 68f);
            joints[HumanBodyBones.LeftFoot].rotation = leftFoot;
            joints[HumanBodyBones.RightFoot].rotation = rightFoot;

            Swing(joints[HumanBodyBones.Spine], torsoAxis, 12f);
            Swing(joints[HumanBodyBones.Chest], torsoAxis, 5f);
            Swing(joints[HumanBodyBones.LeftUpperArm], -hipAxis, 12f);
            Swing(joints[HumanBodyBones.RightUpperArm], -hipAxis, 12f);
            // Author a weight-bearing pelvis key from the two shoes in the peak pose.
            hips.localPosition += hips.parent.InverseTransformVector(neutralFeet - MidFeet(joints));

            if (!AssetDatabase.IsValidFolder("Assets/Resources/M1"))
                AssetDatabase.CreateFolder("Assets/Resources", "M1");
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetPath);
            bool create = clip == null;
            if (create) clip = new AnimationClip();
            else clip.ClearCurves();
            clip.name = "LandingCushionPlaceholder";
            clip.frameRate = 60f;
            clip.wrapMode = WrapMode.Once;
            foreach (KeyValuePair<HumanBodyBones, Transform> entry in joints)
            {
                Quaternion a = neutral[entry.Key];
                Quaternion b = entry.Value.localRotation;
                string path = AnimationUtility.CalculateTransformPath(entry.Value, animator.transform);
                Record(clip, path, "m_LocalRotation.x", a.x, b.x);
                Record(clip, path, "m_LocalRotation.y", a.y, b.y);
                Record(clip, path, "m_LocalRotation.z", a.z, b.z);
                Record(clip, path, "m_LocalRotation.w", a.w, b.w);
            }
            string hipsPath = AnimationUtility.CalculateTransformPath(hips, animator.transform);
            Record(clip, hipsPath, "m_LocalPosition.x", neutralHips.x, hips.localPosition.x);
            Record(clip, hipsPath, "m_LocalPosition.y", neutralHips.y, hips.localPosition.y);
            Record(clip, hipsPath, "m_LocalPosition.z", neutralHips.z, hips.localPosition.z);
            clip.EnsureQuaternionContinuity();
            if (create) AssetDatabase.CreateAsset(clip, AssetPath);
            EditorUtility.SetDirty(clip);
            var profile = AssetDatabase.LoadAssetAtPath<FuXuanPet.Core.M1.M1LandingProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<FuXuanPet.Core.M1.M1LandingProfile>();
                profile.landingCushionClip = clip;
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[M1 Landing] authored placeholder {AssetPath}: {clip.length:F2}s");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
        }
    }

    private static void Swing(Transform bone, Vector3 axis, float angle)
    {
        bone.rotation = Quaternion.AngleAxis(angle, axis) * bone.rotation;
    }

    private static Vector3 MidFeet(Dictionary<HumanBodyBones, Transform> joints)
    {
        return (joints[HumanBodyBones.LeftFoot].position + joints[HumanBodyBones.RightFoot].position) * 0.5f;
    }

    private static void Record(AnimationClip clip, string path, string property, float neutral, float peak)
    {
        var curve = new AnimationCurve(new Keyframe(0f, neutral), new Keyframe(PeakTime, peak), new Keyframe(Duration, neutral));
        for (int i = 0; i < curve.length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
            AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
        }
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), property), curve);
    }
}
