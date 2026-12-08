using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

internal static class BuildRenderedBridgePlayer
{
    public static void Build()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        const string folder = "Assets/Models/FuxuanOfficial/";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder+"Resources/FuXuan_Official.prefab");
        var model = prefab == null ? null : PrefabUtility.InstantiatePrefab(prefab) as GameObject;
        var animator = model == null ? null : model.GetComponentInChildren<Animator>(true);
        if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.isHuman)
        {
            if (model != null) UnityEngine.Object.DestroyImmediate(model);
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(folder+"FuXuan_Official.fbx");
            if (fbx == null) throw new InvalidOperationException("Official FuXuan FBX failed to import");
            model = PrefabUtility.InstantiatePrefab(fbx) as GameObject;
            animator = model.GetComponentInChildren<Animator>(true);
        }
        if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.isHuman)
            throw new InvalidOperationException("Official FuXuan Humanoid Avatar is unavailable");
        animator.runtimeAnimatorController = null;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var root = model.AddComponent<BodyPoseCommit>();
        var spring = model.AddComponent<FuXuanSpringBone>();
        var player = model.AddComponent<RenderedBridgePlayer>();
        player.Animator = animator;
        player.Commit = root;
        player.Spring = spring;
        player.ModelAsset = AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(model));

        var camera = new GameObject("Bridge Camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.11f,.12f,.18f);
        camera.orthographic = true;
        camera.orthographicSize = 1.03f;
        camera.transform.position = new Vector3(2.2f,1.32f,4.5f);
        camera.transform.LookAt(new Vector3(0,.83f,0));
        camera.nearClipPlane=.05f;
        camera.farClipPlane=20;

        var key = new GameObject("Soft key").AddComponent<Light>();
        key.type=LightType.Directional;
        key.intensity=1.12f;
        key.transform.rotation=Quaternion.Euler(36,-31,0);
        key.shadows=LightShadows.Soft;
        RenderSettings.ambientMode=AmbientMode.Flat;
        RenderSettings.ambientLight=new Color(.54f,.53f,.62f);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name="Visual floor";
        floor.transform.localScale=Vector3.one*.32f;
        var mat=new Material(Shader.Find("Standard")) { color=new Color(.27f,.29f,.40f) };
        const string floorMat="Assets/RenderFloor.mat";
        AssetDatabase.CreateAsset(mat,floorMat);
        floor.GetComponent<Renderer>().sharedMaterial=mat;
        player.ProbeCamera=camera;
        player.Floor=floor.transform;
        const string scenePath="Assets/RenderBridgeScene.unity";
        EditorSceneManager.SaveScene(scene,scenePath);
        Directory.CreateDirectory("build");
        PlayerSettings.productName="FuXuan ARM41 Render Trial";
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth=960;
        PlayerSettings.defaultScreenHeight=720;
        PlayerSettings.enableFrameTimingStats=true;
        PlayerSettings.useFlipModelSwapchain=false;
        var result=BuildPipeline.BuildPlayer(new[]{scenePath}, "build/FuXuanArm41Render.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (result.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new InvalidOperationException(result.summary.result.ToString());
        Debug.Log("ARM41_RENDER_BUILD_OK");
    }
}
