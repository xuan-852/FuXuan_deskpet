using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FuXuanPet.Core.M1;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Installed only while building the isolated offline review player.
public static class M41PoseV2Bridge
{
    private const string AssetRoot = "Assets/MotionPipeline/M4";
    private const string ScenePath = AssetRoot + "/M41RetargetVerify.unity";
    private static readonly string[] Names = { "m41_idle", "m41_walk", "m41_turn_left", "m41_turn_right" };

    public static void Build()
    {
        string repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        string source = Path.Combine(repo, "tools/motion_pipeline/exported_anim");
        string clipFolder = AssetRoot + "/MotionClips";
        if (!AssetDatabase.IsValidFolder(clipFolder))
            AssetDatabase.CreateFolder(AssetRoot, "MotionClips");
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FuXuanOfficialImporter.ResourcesPrefabPath);
        var profile = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        if (prefab == null || profile == null)
            throw new InvalidOperationException("Official prefab or CharacterRigProfile missing.");
        Animator animator = prefab.GetComponentInChildren<Animator>(true);
        if (animator == null)
            throw new InvalidOperationException("Official prefab has no Animator.");

        // Reuse the original clip authoring settings and exact tangent rules.
        const BindingFlags privateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        Type importer = typeof(M41ClipImporter);
        Type inputType = importer.GetNestedType("ClipJson", BindingFlags.NonPublic);
        MethodInfo author = importer.GetMethod("Author", privateStatic);
        if (inputType == null || author == null)
            throw new InvalidOperationException("The M4.1 clip authoring interface changed.");

        var clips = new JArray();
        string[] commonPaths = null;
        string hipsPath = null;
        foreach (string name in Names)
        {
            string raw = File.ReadAllText(Path.Combine(source, name + ".json"));
            var input = JObject.Parse(raw);
            var bones = (JArray)input["bones"];
            int frames = (int)input["frameCount"];
            if ((string)input["name"] != name || (float)input["fps"] != 60f || frames < 2 ||
                ((JArray)input["rootYaw"]).Count != frames || ((JArray)input["rootTranslation"]).Count != 3 * frames ||
                bones.Count != 51 || bones.Select(bone => (string)bone["name"]).Distinct().Count() != bones.Count)
                throw new InvalidOperationException("Invalid body clip " + name);

            string[] paths = bones.Select(bone => ValidateBone(profile, animator, bone, frames)).ToArray();
            if (commonPaths != null && !paths.SequenceEqual(commonPaths))
                throw new InvalidOperationException("Clips bind different body paths: " + name);
            commonPaths = paths;
            hipsPath = (string)bones.Single(bone => (string)bone["name"] == "Hips")["path"];
            var clip = (AnimationClip)author.Invoke(null, new[] { JsonUtility.FromJson(raw, inputType) });
            string destination = clipFolder + "/" + name + ".anim";
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(destination);
            if (existing == null)
                AssetDatabase.CreateAsset(clip, destination);
            else
            {
                EditorUtility.CopySerialized(clip, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(clip);
            }

            var entry = new JObject();
            foreach (string field in new[] { "name", "duration", "loop", "rootYaw", "rootTranslation" })
                entry.Add(field, input[field].DeepClone());
            clips.Add(entry);
            Debug.Log($"[M4.1] v2 {name} frames={frames} body={paths.Length}, fingers=30");
        }

        string verifyData = AssetRoot + "/VerifyData.json";
        File.WriteAllText(verifyData, new JObject
        {
            ["clips"] = clips,
            ["bodyPaths"] = new JArray(commonPaths),
            ["hipsPath"] = hipsPath
        }.ToString());
        AssetDatabase.ImportAsset(verifyData, ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.SaveAssets();
        foreach (string name in Names)
            File.Copy(clipFolder + "/" + name + ".anim", Path.Combine(source, name + ".anim"), true);

        M41ClipDiagnostics.Check();
        M41RetargetVerifyBuilder.CreateScene();
        Camera camera = UnityEngine.Object.FindObjectOfType<Camera>();
        camera.gameObject.AddComponent<M41PoseReviewCamera>();
        EditorSceneManager.SaveScene(camera.gameObject.scene, ScenePath);
        string output = Path.Combine(repo, "Build/M41RetargetVerifyV2/M41RetargetVerifyV2.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        try
        {
            var report = BuildPipeline.BuildPlayer(new[] { ScenePath }, output, BuildTarget.StandaloneWindows64, BuildOptions.None);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("Isolated verification build failed: " + report.summary.result);
            Debug.Log("[M4.1] v2 verification player built: " + output);
        }
        finally
        {
            // Building a player can reload the Editor scene and invalidate
            // object references taken before BuildPlayer.
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var review = scene.GetRootGameObjects()
                .Select(root => root.GetComponent<M41PoseReviewCamera>())
                .FirstOrDefault(component => component != null);
            if (review != null)
                UnityEngine.Object.DestroyImmediate(review);
            EditorSceneManager.SaveScene(scene);
        }
    }

    private static string ValidateBone(CharacterRigProfile profile, Animator animator, JToken bone, int frames)
    {
        string name = (string)bone["name"];
        if (!Regex.IsMatch(name, @"^(Hips|Spine|Chest|Neck|Head|(Left|Right)(Shoulder|UpperArm|LowerArm|Hand|UpperLeg|LowerLeg|Foot|Toes|(Thumb|Index|Middle|Ring|Little)(Proximal|Intermediate|Distal)))$") ||
            !Enum.TryParse(name, out HumanBodyBones id) || ((JArray)bone["rotation"]).Count != 4 * frames ||
            (name == "Hips" ? ((JArray)bone["position"]).Count != 3 * frames : bone["position"] != null))
            throw new InvalidOperationException("Unexpected animation channel: " + name);
        var target = profile.ResolveBone(animator, id);
        if (target == null)
            throw new InvalidOperationException("Missing Humanoid role: " + name);
        string path = AnimationUtility.CalculateTransformPath(target, animator.transform);
        if (path != (string)bone["path"])
            throw new InvalidOperationException("Non-authoritative binding for " + name);
        return path;
    }
}
