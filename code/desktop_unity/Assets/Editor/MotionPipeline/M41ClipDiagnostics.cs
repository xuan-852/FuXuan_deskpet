using System;
using System.Collections.Generic;
using FuXuanPet.Core.M1;
using UnityEditor;
using UnityEngine;

public static class M41ClipDiagnostics
{
    [MenuItem("Tools/Fu Xuan/M4.1/Diagnose clips")]
    public static void Check()
    {
        const string folder = "Assets/MotionPipeline/M4/MotionClips/";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FuXuanOfficialImporter.ResourcesPrefabPath);
        var rig = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        var profile = Resources.Load<LocomotionProfile>("M1/LocomotionProfile");
        if (prefab == null || rig == null || profile == null)
            throw new InvalidOperationException("Official rig and locomotion profile are required.");
        var copy = UnityEngine.Object.Instantiate(prefab);
        var candidate = UnityEngine.Object.Instantiate(profile);
        try
        {
            var animator = copy.GetComponentInChildren<Animator>();
            var paths = new HashSet<string>();
            foreach (HumanBodyBones role in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (role == HumanBodyBones.LastBone) continue;
                Transform bone = rig.ResolveBone(animator, role);
                if (bone != null) paths.Add(AnimationUtility.CalculateTransformPath(bone, animator.transform));
            }

            foreach (string clipName in new[] { "m41_idle", "m41_walk", "m41_turn_left", "m41_turn_right" })
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(folder + clipName + ".anim");
                if (clip == null || clip.empty || clip.legacy || clip.frameRate != 60f)
                    throw new InvalidOperationException("Invalid clip asset: " + clipName);
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                if (!settings.heightFromFeet || settings.loopTime != (clipName == "m41_idle" || clipName == "m41_walk"))
                    throw new InvalidOperationException("Root Y or loop setting differs: " + clipName);
                var curves = AnimationUtility.GetCurveBindings(clip);
                foreach (var curve in curves)
                    if (curve.type != typeof(Transform) || !paths.Contains(curve.path))
                        throw new InvalidOperationException("Curve targets a non-Humanoid transform: " + curve.path);
                Debug.Log($"[M4.1] verified {clipName}, body curves={curves.Length}, feet={settings.heightFromFeet}, loop={settings.loopTime}");
                if (clipName == "m41_walk") candidate.walkLoopClip = clip;
                if (clipName == "m41_turn_left") candidate.turnLeftClip = clip;
                if (clipName == "m41_turn_right") candidate.turnRightClip = clip;
            }
            Debug.Log($"[M4.1] profile copy accepted {candidate.walkLoopClip.name}, " +
                $"{candidate.turnLeftClip.name}, {candidate.turnRightClip.name}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(candidate);
            UnityEngine.Object.DestroyImmediate(copy);
        }
    }
}
