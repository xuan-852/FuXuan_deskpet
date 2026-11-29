using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// M4.1 isolated verification scene and player builder. The scene contains only
/// the official model, a portrait camera, a directional light and the playback
/// runner; the V1 desktop scene is never opened or modified.
/// </summary>
public static class M41RetargetVerifyBuilder
{
    private const string ScenePath = "Assets/MotionPipeline/M4/M41RetargetVerify.unity";
    private const string DefaultOutput = "Build/M41RetargetVerify/M41RetargetVerify.exe";

    [MenuItem("Tools/Fu Xuan/M4.1/Create verification scene")]
    public static void CreateScene()
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var cameraObject = new GameObject("M41 Camera");
        cameraObject.tag = "MainCamera";
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.transform.position = new Vector3(.45f, .92f, 3.45f);
        cameraObject.transform.LookAt(new Vector3(0f, .74f, 0f));
        camera.fieldOfView = 30f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 20f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.10f, 0.09f, 0.12f, 1f);
        camera.allowHDR = false;
        camera.allowMSAA = true;

        var lightObject = new GameObject("M41 Key Light");
        var light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.05f;
        light.color = new Color(1f, 0.97f, 0.94f);
        lightObject.transform.rotation = Quaternion.Euler(32f, -28f, 0f);

        var runner = new GameObject("M41 Verify Runner");
        var component = runner.AddComponent<M41RetargetVerifyRunner>();
        var clipGuids = AssetDatabase.FindAssets("t:AnimationClip", new[] { "Assets/MotionPipeline/M4/MotionClips" });
        var clipList = new List<AnimationClip>();
        foreach (string guid in clipGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip != null) clipList.Add(clip);
        }
        clipList.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        var verifyData = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/MotionPipeline/M4/VerifyData.json");
        Debug.Log($"[M4.1] scene clips={clipList.Count} verifyData={(verifyData != null)}");
        if (clipList.Count == 0)
            throw new InvalidOperationException(
                "No motion clips found. Run Tools/Fu Xuan/M4.1/Import motion clips first.");
        component.Configure(clipList.ToArray(), verifyData, CreateGround());

        if (!Directory.Exists(Path.Combine(Application.dataPath, "Scenes")))
            AssetDatabase.CreateFolder("Assets", "Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);

        AssetDatabase.SaveAssets();
        Debug.Log("[M4.1] verification scene created: " + ScenePath);
    }

    private static Transform CreateGround()
    {
        const string folder = "Assets/MotionPipeline/M4/Generated";
        if (!AssetDatabase.IsValidFolder(folder))
            AssetDatabase.CreateFolder("Assets/MotionPipeline/M4", "Generated");
        var root = new GameObject("Metric floor (0.25 m grid)").transform;
        var floor = ReviewMaterial(folder + "/Floor.mat", new Color(.24f, .22f, .30f));
        var grid = ReviewMaterial(folder + "/Grid.mat", new Color(.36f, .31f, .45f));
        AddGroundPiece(root, Vector3.down * .052f, new Vector3(24f, .10f, 24f), floor);
        for (int i = -48; i <= 48; i++)
        {
            AddGroundPiece(root, new Vector3(i * .25f, -.002f, 0f), new Vector3(.004f, .001f, 24f), grid);
            AddGroundPiece(root, new Vector3(0f, -.002f, i * .25f), new Vector3(24f, .001f, .004f), grid);
        }
        return root;
    }

    private static Material ReviewMaterial(string path, Color color)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        material = new Material(Shader.Find("Unlit/Color")) { color = color };
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void AddGroundPiece(Transform root, Vector3 position, Vector3 scale, Material material)
    {
        var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.Object.DestroyImmediate(obj.GetComponent<Collider>());
        obj.transform.SetParent(root, false);
        obj.transform.localPosition = position;
        obj.transform.localScale = scale;
        obj.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    [MenuItem("Tools/Fu Xuan/M4.1/Build verification player")]
    public static void BuildPlayer()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        M41ClipImporter.ImportAll();
        M41ClipDiagnostics.Check();
        CreateScene();

        string outputExe = Path.Combine(repoRoot, DefaultOutput);
        Directory.CreateDirectory(Path.GetDirectoryName(outputExe));
        var options = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = outputExe,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(options);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new System.InvalidOperationException("M4.1 verification build failed: " + report.summary.result);
        Debug.Log($"[M4.1] verification player built: {outputExe} bytes={report.summary.totalSize}");
    }
}