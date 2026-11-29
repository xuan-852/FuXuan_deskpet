using System;
using System.IO;
using FuXuanPet.Core.M4;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class M42MotionReviewBuilder
{
    private const string Generated = "Assets/MotionPipeline/M4/Generated";
    private const string ScenePath = Generated + "/M42Review.unity";
    private const string ProfilePath = "Assets/Resources/M4/MotionBrainProfile.asset";
    private const string DatabasePath = "Assets/Resources/M4/MotionMatching.bytes";

    [MenuItem("Tools/Fu Xuan/M4.2/Build isolated motion matching review")]
    public static void Build()
    {
        string repo = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.."));
        if (!File.Exists(DatabasePath))
            throw new InvalidOperationException("Run tools/motion_pipeline/scripts/build_motion_database.py.");
        AssetDatabase.ImportAsset(DatabasePath, ImportAssetOptions.ForceSynchronousImport);
        if (AssetDatabase.LoadAssetAtPath<MotionBrainProfile>(ProfilePath) == null)
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<MotionBrainProfile>(), ProfilePath);
        if (!AssetDatabase.IsValidFolder(Generated))
            AssetDatabase.CreateFolder(Path.GetDirectoryName(Generated), Path.GetFileName(Generated));

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var camera = new GameObject("Review Camera").AddComponent<Camera>();
        camera.gameObject.tag = "MainCamera";
        camera.orthographic = true;
        camera.orthographicSize = .90f;
        camera.nearClipPlane = .05f;
        camera.farClipPlane = 30f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.096f, .084f, .12f);
        camera.allowHDR = false;
        camera.transform.position = new Vector3(.79f, 1.01f, 3.25f);
        camera.transform.LookAt(Vector3.up * .74f);
        var light = new GameObject("Key Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(34, -28, 0);
        light.intensity = 1.05f;
        new GameObject("M4.2 Review").AddComponent<M42MotionReview>();
        DrawGround();
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();

        string output = Path.Combine(repo, "Build/M42MotionReview/M42MotionReview.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        var result = BuildPipeline.BuildPlayer(new[] { ScenePath }, output, BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (result.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Isolated motion matching build: " + result.summary.result);
        Debug.Log("[M4.2] built " + output);
    }

    private static void DrawGround()
    {
        var floor = Material("M42Floor", new Color(.239f, .22f, .29f));
        var grid = Material("M42Grid", new Color(.36f, .327f, .41f));
        var ground = new GameObject("Quarter-metre ground grid").transform;
        Cube(ground, new Vector3(0, -.051f, 0), new Vector3(48, .10f, 48), floor);
        for (int i = -32; i <= 32; i++)
        {
            Cube(ground, new Vector3(0, -.001f, i * .25f), new Vector3(16, .0008f, .0035f), grid);
            Cube(ground, new Vector3(i * .25f, -.001f, 0), new Vector3(.0035f, .0008f, 16), grid);
        }
    }

    private static Material Material(string name, Color color)
    {
        string path = Generated + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        material = new Material(Shader.Find("Unlit/Color")) { color = color };
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void Cube(Transform ground, Vector3 position, Vector3 size, Material material)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.transform.SetParent(ground, false);
        cube.transform.localPosition = position;
        cube.transform.localScale = size;
        cube.GetComponent<MeshRenderer>().sharedMaterial = material;
    }
}
