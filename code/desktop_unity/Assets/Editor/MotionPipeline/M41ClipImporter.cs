using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using FuXuanPet.Core.M1;
using UnityEngine;

/// <summary>
/// M4.1 offline pipeline -> Unity. Reads the per-clip JSON produced by
/// tools/motion_pipeline and authors generic transform AnimationClips that can
/// be dropped straight into LocomotionProfile slots.
/// </summary>
public static class M41ClipImporter
{
    private const string ClipFolder = "Assets/MotionPipeline/M4/MotionClips";
    private const string VerifyDataAsset = "Assets/MotionPipeline/M4/VerifyData.json";
    private static readonly string[] AllowedRoles =
    {
        "Hips", "Spine", "Chest", "Neck", "Head",
        "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
        "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand",
        "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes",
        "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes"
    };

    [Serializable]
    private class BoneJson
    {
        public string name;
        public string path;
        public float[] rotation;
        public float[] position;
    }

    [Serializable]
    private class ClipJson
    {
        public string name;
        public string category;
        public float fps;
        public bool loop;
        public float duration;
        public int frameCount;
        public float[] rootYaw;
        public float[] rootTranslation;
        public BoneJson[] bones;
    }

    [Serializable]
    private class VerifyClip
    {
        public string name;
        public float duration;
        public bool loop;
        public float[] rootYaw;
        public float[] rootTranslation;
    }

    [Serializable]
    private class VerifyData
    {
        public VerifyClip[] clips;
        public string[] bodyPaths;
        public string hipsPath;
    }

    [MenuItem("Tools/Fu Xuan/M4.1/Import motion clips")]
    public static void ImportAll()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        string sourceDir = Path.Combine(projectRoot, "tools/motion_pipeline/exported_anim");
        if (!Directory.Exists(sourceDir))
            throw new DirectoryNotFoundException("Run the Python pipeline first: " + sourceDir);

        if (!AssetDatabase.IsValidFolder("Assets/MotionPipeline"))
            AssetDatabase.CreateFolder("Assets", "MotionPipeline");
        if (!AssetDatabase.IsValidFolder("Assets/MotionPipeline/M4"))
            AssetDatabase.CreateFolder("Assets/MotionPipeline", "M4");
        if (!AssetDatabase.IsValidFolder(ClipFolder))
            AssetDatabase.CreateFolder("Assets/MotionPipeline/M4", "MotionClips");

        var allowed = LoadBodyPaths();
        var verify = new VerifyData();
        var verifyClips = new List<VerifyClip>();
        var bodyPaths = new List<string>();
        string hipsPath = null;
        string[] files = Directory.GetFiles(sourceDir, "*.json");
        Array.Sort(files, StringComparer.Ordinal);
        if (files.Length == 0) throw new InvalidOperationException("No motion bridges found at " + sourceDir);
        foreach (string file in files)
        {
            var json = JsonUtility.FromJson<ClipJson>(File.ReadAllText(file, Encoding.UTF8));
            Validate(json, file, allowed);
            if (bodyPaths.Count == 0)
                foreach (BoneJson bone in json.bones)
                    if (allowed.ContainsKey(bone.name))
                    {
                        bodyPaths.Add(bone.path);
                        if (bone.name == "Hips") hipsPath = bone.path;
                    }
            AnimationClip clip = Author(json);
            string clipPath = ClipFolder + "/" + json.name + ".anim";
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (existing == null) AssetDatabase.CreateAsset(clip, clipPath);
            else
            {
                EditorUtility.CopySerialized(clip, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(clip);
            }
            verifyClips.Add(new VerifyClip
            {
                name = json.name,
                duration = json.duration,
                loop = json.loop,
                rootYaw = json.rootYaw,
                rootTranslation = json.rootTranslation
            });
            Debug.Log($"[M4.1] clip {json.name}: {json.frameCount} frames, {json.bones.Length} body bones, loop={json.loop}");
        }

        verify.clips = verifyClips.ToArray();
        verify.bodyPaths = bodyPaths.ToArray();
        verify.hipsPath = hipsPath;
        File.WriteAllText(VerifyDataAsset, JsonUtility.ToJson(verify, true), new UTF8Encoding(false));
        AssetDatabase.ImportAsset(VerifyDataAsset);
        AssetDatabase.SaveAssets();
        foreach (VerifyClip entry in verifyClips)
            File.Copy(ClipFolder + "/" + entry.name + ".anim", Path.Combine(sourceDir, entry.name + ".anim"), true);
        AssetDatabase.Refresh();
        Debug.Log($"[M4.1] imported {verifyClips.Count} clips, bodyPaths={bodyPaths.Count} -> {ClipFolder}");
    }

    private static AnimationClip Author(ClipJson json)
    {
        var clip = new AnimationClip { name = json.name, frameRate = json.fps };
        float fps = Mathf.Max(1f, json.fps);
        int frames = json.frameCount;
        foreach (BoneJson bone in json.bones)
        {
            // All paths were checked against the official rig before creating the clip.
            for (int component = 0; component < 4; component++)
            {
                string property = "m_LocalRotation." + "xyzw"[component];
                var curve = new AnimationCurve();
                for (int frame = 0; frame < frames; frame++)
                    curve.AddKey(new Keyframe(frame / fps, bone.rotation[frame * 4 + component]));
                SetLinear(curve);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(bone.path, typeof(Transform), property), curve);
            }
            if (bone.name == "Hips" && bone.position != null && bone.position.Length >= frames * 3)
            {
                for (int component = 0; component < 3; component++)
                {
                    string property = "m_LocalPosition." + "xyz"[component];
                    var curve = new AnimationCurve();
                    for (int frame = 0; frame < frames; frame++)
                        curve.AddKey(new Keyframe(frame / fps, bone.position[frame * 3 + component]));
                    SetLinear(curve);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(bone.path, typeof(Transform), property), curve);
                }
            }
        }
        clip.EnsureQuaternionContinuity();
        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = json.loop;
        settings.loopBlend = json.loop;
        settings.loopBlendOrientation = false;
        settings.loopBlendPositionY = true;
        settings.loopBlendPositionXZ = false;
        settings.keepOriginalOrientation = false;
        settings.keepOriginalPositionY = false;
        settings.keepOriginalPositionXZ = false;
        settings.heightFromFeet = true;
        settings.mirror = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }

    private static void SetLinear(AnimationCurve curve)
    {
        for (int key = 0; key < curve.length; key++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, key, AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(curve, key, AnimationUtility.TangentMode.Linear);
        }
    }

    private static Dictionary<string, string> LoadBodyPaths()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FuXuanOfficialImporter.ResourcesPrefabPath);
        var profile = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        if (prefab == null || profile == null) throw new InvalidOperationException("Official prefab or CharacterRigProfile missing.");
        var copy = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var animator = copy.GetComponentInChildren<Animator>();
            var paths = new Dictionary<string, string>();
            foreach (string role in AllowedRoles)
            {
                var id = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), role);
                var bone = profile.ResolveBone(animator, id);
                if (bone == null) throw new InvalidOperationException("Unmapped Humanoid role: " + role);
                paths.Add(role, AnimationUtility.CalculateTransformPath(bone, animator.transform));
            }
            return paths;
        }
        finally { UnityEngine.Object.DestroyImmediate(copy); }
    }

    private static void Validate(ClipJson clip, string file, Dictionary<string, string> allowed)
    {
        if (clip == null || clip.name != Path.GetFileNameWithoutExtension(file) || clip.fps != 60f ||
            clip.frameCount < 2 || clip.bones == null || clip.bones.Length != allowed.Count ||
            Mathf.Abs(clip.duration - (clip.frameCount - 1) / 60f) > .0001f ||
            !IsTrack(clip.rootYaw, clip.frameCount) || !IsTrack(clip.rootTranslation, clip.frameCount * 3))
            throw new InvalidDataException("Invalid 60 fps motion bridge: " + file);
        if (clip.loop != (clip.category == "idle" || clip.category == "walk"))
            throw new InvalidDataException("Invalid loop policy: " + file);
        var seen = new HashSet<string>();
        foreach (BoneJson bone in clip.bones)
        {
            if (bone == null || !seen.Add(bone.name) || !allowed.TryGetValue(bone.name, out string path) ||
                path != bone.path || string.IsNullOrEmpty(path) || !IsTrack(bone.rotation, clip.frameCount * 4) ||
                (bone.name == "Hips" ? !IsTrack(bone.position, clip.frameCount * 3) : bone.position?.Length > 0))
                throw new InvalidDataException("Non-Humanoid path or malformed bone track: " + bone?.path);
        }
    }

    private static bool IsTrack(float[] values, int count)
    {
        if (values == null || values.Length != count) return false;
        foreach (float value in values)
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
        return true;
    }
}
