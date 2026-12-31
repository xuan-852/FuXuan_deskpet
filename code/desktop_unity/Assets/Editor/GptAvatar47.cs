using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Explicit, editor-only local import. No asset postprocessor, startup hook or player changes.
public static class GptAvatar47
{
    const string Rig = "E:/FuXuanLab/scratch/20270101-R47/rig";
    const string Bundle = "gpt_avatar47";
    const string Address = "avatar47.prefab";
    const string ShaderName = "FuXuan/DragonInk47";

#pragma warning disable 0649 // Populated by JsonUtility.
    [Serializable] sealed class Spec
    {
        public int schema;
        public string packId, modelRelativePath, textureRelativePath, modelSha256, textureSha256;
        public float heightMeters;
        public Mapping[] humanBones;
        public Surface[] materials;
    }
    [Serializable] sealed class Mapping { public string humanName, boneName; }
    [Serializable] sealed class Surface { public string name, color, texture; }
#pragma warning restore 0649

    [Serializable] sealed class Report
    {
        public bool ok, avatarValid, human, stageRemoved;
        public string packId, modelSha256, textureSha256, rigErrors, rigWarnings, error;
        public string bundle, bundleSha256, prefab = Address, preview;
        public string[] bones, meshes, materials;
        public int vertices, triangles, blendShapes, visiblePixels;
        public float humanScale, heightMeters, measuredHeight;
        public float leftTravelMm, rightTravelMm, lidTravelMm;
        public int glancePixels, blinkPixels;
        public Vector3 center, size, facing;
    }

    static void Check(bool pass, string message)
    {
        if (!pass) throw new InvalidDataException(message);
    }

    static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }

    static void RejectLink(string path)
    {
        if (Directory.Exists(path) || File.Exists(path))
            Check((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0, "Linked path: " + path);
    }

    static string Input(string root, string relative, string format)
    {
        Check(!string.IsNullOrEmpty(relative) && !Path.IsPathRooted(relative), "Expected relative path");
        string file = Path.GetFullPath(Path.Combine(root, relative));
        Check(file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
              Regex.IsMatch(Path.GetExtension(file), format, RegexOptions.IgnoreCase) && File.Exists(file),
              "Invalid source file: " + relative);
        for (string p = file; !string.Equals(p, root, StringComparison.OrdinalIgnoreCase); p = Path.GetDirectoryName(p))
            RejectLink(p);
        return file;
    }

    public static void Verify()
    {
        string path = Environment.GetEnvironmentVariable("FX_AVATAR47");
        if (string.IsNullOrWhiteSpace(path)) return;
        var dir = new DirectoryInfo(path);
        Check(dir.Exists && Regex.IsMatch(dir.Name, @"^v[0-9]+$") &&
              string.Equals(dir.Parent?.FullName, Path.GetFullPath(Rig), StringComparison.OrdinalIgnoreCase),
              "FX_AVATAR47 must name an existing rig/vN directory");
        for (var d = dir; d != null; d = d.Parent) RejectLink(d.FullName);
        string root = dir.FullName.TrimEnd('\\', '/');
        string reportPath = Path.Combine(root, "verifyUnity.json");
        RejectLink(reportPath);
        var report = new Report();
        string guid = null;
        string stage = "GptAvatar47_" + Guid.NewGuid().ToString("N");
        try
        {
            string manifest = Input(root, "unity47.json", @"^\.json$");
            var spec = JsonUtility.FromJson<Spec>(File.ReadAllText(manifest));
            Check(spec.schema == 1 && spec.packId == "gpt_white_dragon" && spec.heightMeters > 0 &&
                  spec.humanBones?.Length > 0 && spec.materials?.Length > 0, "Invalid avatar manifest");
            report.packId = spec.packId;
            report.heightMeters = spec.heightMeters;
            string model = Input(root, spec.modelRelativePath, @"^\.fbx$");
            string texture = Input(root, spec.textureRelativePath, @"^\.(jpg|jpeg|png)$");
            report.modelSha256 = Digest(model);
            report.textureSha256 = Digest(texture);
            Check(string.Equals(spec.textureSha256, report.textureSha256, StringComparison.OrdinalIgnoreCase),
                  "Atlas SHA256 mismatch");
            Check(string.Equals(spec.modelSha256, report.modelSha256, StringComparison.OrdinalIgnoreCase),
                  "FBX SHA256 mismatch");
            guid = AssetDatabase.CreateFolder("Assets/Editor", stage);
            string folder = AssetDatabase.GUIDToAssetPath(guid);
            Check(folder == "Assets/Editor/" + stage, "Cannot create isolated asset folder");
            string prefab = Import(spec, model, texture, folder, report);
            Export(prefab, root, report);
            ValidateBundle(spec, root, report);
            report.ok = true;
        }
        catch (Exception e)
        {
            report.error = e.ToString();
            throw;
        }
        finally
        {
            string owned = "Assets/Editor/" + stage;
            if (!string.IsNullOrEmpty(guid) && AssetDatabase.GUIDToAssetPath(guid) == owned)
                report.stageRemoved = AssetDatabase.DeleteAsset(owned);
            File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
            Debug.Log("[GptAvatar47] " + reportPath + " ok=" + report.ok + " cleanup=" + report.stageRemoved);
        }
    }

    static string Copy(string source, string folder)
    {
        string asset = folder + "/" + Path.GetFileName(source);
        File.Copy(source, asset, false);
        AssetDatabase.ImportAsset(asset, ImportAssetOptions.ForceSynchronousImport);
        return asset;
    }

    static string Import(Spec spec, string model, string atlas, string folder, Report report)
    {
        string image = Copy(atlas, folder);
        var tex = (TextureImporter)AssetImporter.GetAtPath(image);
        tex.textureType = TextureImporterType.Default;
        tex.sRGBTexture = true;
        tex.maxTextureSize = 4096;
        tex.mipmapEnabled = true;
        tex.textureCompression = TextureImporterCompression.CompressedHQ;
        tex.filterMode = FilterMode.Trilinear;
        tex.anisoLevel = 4;
        tex.SaveAndReimport();
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(image);
        var shader = Shader.Find(ShaderName);
        Check(texture && shader, "Missing atlas or toon shader");
        string fbx = Copy(model, folder);
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        importer.globalScale = 1;
        importer.useFileScale = true;
        importer.importBlendShapes = true;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.importAnimation = false;
        importer.optimizeGameObjects = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.animationType = ModelImporterAnimationType.Generic;
        bool painted = spec.materials.Any(s => s.name == "WD_Eye");
        foreach (var s in spec.materials)
        {
            Check(Regex.IsMatch(s.name, @"^WD_[a-zA-Z0-9_]+$") &&
                  (string.IsNullOrEmpty(s.texture) || s.texture == texture.name + Path.GetExtension(atlas)),
                  "Invalid material: " + s.name);
            Check(ColorUtility.TryParseHtmlString(s.color, out var color), "Invalid color: " + s.name);
            var mat = new Material(shader) { name = s.name };
            mat.SetColor("_Color", color);
            if (!string.IsNullOrEmpty(s.texture)) mat.SetTexture("_MainTex", texture);
            // Values are local to this role. Never recolour the daily model.
            bool skin = s.name == "WD_Body" || s.name == "WD_Palm";
            bool wing = s.name == "WD_Wing", hair = s.name == "WD_Hair";
            bool fine = s.name == "WD_Trim" || s.name == "WD_Ivory";
            bool detail = s.name == "WD_Eye" || s.name == "WD_Lid" || s.name == "WD_Lash";
            // The crown and rear locks share one texture. Their bone assignment
            // splits a continuous surface across two slots, so keep its pen uniform.
            bool shared = painted && (hair || s.name == "WD_Body");
            mat.SetFloat("_Paint47", detail ? 2f : shared ? 1f : 0f);
            mat.SetFloat("_Stroke47", detail ? 0f : shared ? .76f : skin ? .59f : fine ? .52f : hair ? .94f : wing ? 1.15f : .87f);
            mat.SetFloat("_Porcelain47", skin ? 1f : 0f);
            mat.SetFloat("_Value47", skin ? 1.025f : wing ? 1.045f : fine ? .98f : 1.025f);
            mat.SetColor("_Ink47", skin ? new Color(.43f,.25f,.34f) : new Color(.235f,.19f,.34f));
            mat.SetColor("_Shade47", skin ? new Color(.98f,.72f,.77f) : hair ?
                new Color(.78f,.73f,.90f) : new Color(.75f,.69f,.92f));
            AssetDatabase.CreateAsset(mat, folder + "/" + s.name + ".mat");
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), s.name), mat);
        }
        importer.SaveAndReimport();

        var description = Describe(AssetDatabase.LoadAssetAtPath<GameObject>(fbx), spec);
        importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.humanDescription = description;
        importer.SaveAndReimport();
        using (var serialized = new SerializedObject(AssetImporter.GetAtPath(fbx)))
        {
            report.rigErrors = serialized.FindProperty("m_RigImportErrors")?.stringValue;
            report.rigWarnings = serialized.FindProperty("m_RigImportWarnings")?.stringValue;
        }
        var avatar = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Avatar>().FirstOrDefault(a => a.isHuman && a.isValid);
        Check(avatar, "Missing valid humanoid avatar. " + report.rigErrors);
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        var copy = Object.Instantiate(source);
        try
        {
            copy.name = source.name;
            var animator = copy.GetComponent<Animator>() ?? copy.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            foreach (var skin in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skin.updateWhenOffscreen = true;
            string prefab = folder + "/Avatar47.prefab";
            PrefabUtility.SaveAsPrefabAsset(copy, prefab, out bool saved);
            Check(saved, "Cannot save isolated prefab");
            return prefab;
        }
        finally { Object.DestroyImmediate(copy); }
    }

    // Only the humanoid reference pose is straightened. The original model and skin bind matrices stay intact.
    static HumanDescription Describe(GameObject source, Spec spec)
    {
        var clone = Object.Instantiate(source);
        try
        {
            clone.name = source.name;
            var all = clone.GetComponentsInChildren<Transform>(true);
            var mapped = spec.humanBones.ToDictionary(m => m.humanName, m => all.Single(t => t.name == m.boneName));
            var lateral = Vector3.ProjectOnPlane(mapped["LeftUpperArm"].position - mapped["RightUpperArm"].position,
                mapped["Head"].position - mapped["Hips"].position).normalized;
            foreach (string side in new[] { "Left", "Right" })
            {
                var axis = side == "Left" ? lateral : -lateral;
                Straighten(mapped[side + "UpperArm"], mapped[side + "LowerArm"], axis);
                Straighten(mapped[side + "LowerArm"], mapped[side + "Hand"], axis);
                if (mapped.TryGetValue(side + " Middle Proximal", out var middle))
                    Straighten(mapped[side + "Hand"], middle, axis);
            }
            return new HumanDescription
            {
                human = spec.humanBones.Select(m => new HumanBone
                {
                    humanName = m.humanName, boneName = m.boneName, limit = new HumanLimit { useDefaultValues = true }
                }).ToArray(),
                skeleton = all.Select(t => new SkeletonBone
                {
                    name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale
                }).ToArray(),
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                armStretch = .05f, legStretch = .05f
            };
        }
        finally { Object.DestroyImmediate(clone); }
    }

    static void Straighten(Transform joint, Transform child, Vector3 axis)
    {
        var direction = child.position - joint.position;
        Check(direction.sqrMagnitude > 1e-10f && axis.sqrMagnitude > .9f, "Invalid joint: " + joint.name);
        joint.rotation = Quaternion.FromToRotation(direction, axis) * joint.rotation;
    }

    static void Export(string prefab, string root, Report report)
    {
        string output = Path.Combine(root, "bundle");
        RejectLink(output);
        Directory.CreateDirectory(output);
        foreach (string path in Directory.EnumerateFileSystemEntries(output)) RejectLink(path);
        var build = new AssetBundleBuild
        {
            assetBundleName = Bundle, assetNames = new[] { prefab }, addressableNames = new[] { Address }
        };
        var manifest = BuildPipeline.BuildAssetBundles(output, new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode |
            BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        Check(manifest && manifest.GetAllAssetBundles().Contains(Bundle) &&
              manifest.GetAllDependencies(Bundle).Length == 0, "Could not export self-contained avatar bundle");
        report.bundle = Path.Combine(output, Bundle);
        report.bundleSha256 = Digest(report.bundle);
    }

    static void ValidateBundle(Spec spec, string root, Report report)
    {
        var bundle = AssetBundle.LoadFromFile(report.bundle);
        Check(bundle, "Cannot open exported bundle");
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var prefab = bundle.LoadAsset<GameObject>(Address);
            Check(prefab, "Missing bundled " + Address);
            var go = Object.Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(go, scene);
            var animator = go.GetComponent<Animator>();
            report.avatarValid = animator && animator.avatar && animator.avatar.isValid;
            report.human = report.avatarValid && animator.avatar.isHuman;
            Check(report.human, "Missing valid human avatar in bundle");
            animator.Rebind();
            report.humanScale = animator.humanScale;
            var bones = new List<string>();
            foreach (var m in spec.humanBones)
            {
                var bone = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), m.humanName.Replace(" ", ""));
                var transform = animator.GetBoneTransform(bone);
                Check(transform && transform.name == m.boneName, "Bone mismatch: " + m.humanName);
                bones.Add(transform.name);
            }
            report.bones = bones.ToArray();
            Vector3 Position(HumanBodyBones id) => animator.GetBoneTransform(id).position;
            var forward = Position(HumanBodyBones.LeftToes) - Position(HumanBodyBones.LeftFoot) +
                          Position(HumanBodyBones.RightToes) - Position(HumanBodyBones.RightFoot);
            report.facing = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            Check(report.facing.sqrMagnitude > .9f, "Cannot determine facing from feet");
            Measure(go, spec, report);
            string path = Path.Combine(root, "previewUnity.png");
            RejectLink(path);
            Render(scene, path, report, animator);
            report.preview = path;
            Check(Math.Abs(report.measuredHeight / spec.heightMeters - 1) < .15f, "Height outside tolerance");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            bundle.Unload(true);
        }
    }

    static void Measure(GameObject go, Spec spec, Report report)
    {
        var skins = go.GetComponentsInChildren<SkinnedMeshRenderer>();
        report.meshes = skins.Select(s => s.name).ToArray();
        var names = new HashSet<string>();
        var bounds = new Bounds();
        var baked = new Mesh();
        try
        {
            foreach (var skin in skins)
            {
                var mesh = skin.sharedMesh;
                Check(skin.enabled && mesh && mesh.subMeshCount == skin.sharedMaterials.Length &&
                      skin.bones.Length > 0 && skin.bones.All(b => b), "Invalid skinned mesh: " + skin.name);
                foreach (var material in skin.sharedMaterials)
                {
                    Check(material && material.shader && material.shader.name == ShaderName,
                          "Missing toon shader: " + skin.name);
                    var slot = spec.materials.Single(s => s.name == material.name);
                    if (!string.IsNullOrEmpty(slot.texture))
                        Check(material.mainTexture && material.mainTexture.name == Path.GetFileNameWithoutExtension(slot.texture),
                              "Missing texture on " + slot.name);
                    names.Add(material.name);
                }
                report.blendShapes += mesh.blendShapeCount;
                skin.BakeMesh(baked);
                report.triangles += baked.triangles.Length / 3;
                foreach (var vertex in baked.vertices)
                {
                    Vector3 point = skin.transform.TransformPoint(vertex);
                    if (report.vertices++ == 0) bounds = new Bounds(point, Vector3.zero);
                    else bounds.Encapsulate(point);
                }
            }
        }
        finally { Object.DestroyImmediate(baked); }
        report.materials = names.OrderBy(n => n).ToArray();
        report.center = bounds.center;
        report.size = bounds.size;
        report.measuredHeight = bounds.size.y;
        Check(report.triangles > 0 && report.measuredHeight > 0 && names.SetEquals(spec.materials.Select(s => s.name)),
              "Missing skinned geometry or material slots");
    }

    // Only perturb the private preview instance. Measure geometry and actual
    // image changes separately, so an unused bone cannot pass this check.
    static void CheckEyes(Camera cam, Animator animator, string path, Report report)
    {
        RejectLink(path);
        var skins = animator.GetComponentsInChildren<SkinnedMeshRenderer>();
        var face = skins[0];
        int blink = face.sharedMesh.GetBlendShapeIndex("まばたき");
        Check(face.name == "GPT_Body_Hair_Costume" && blink >= 0 && report.blendShapes == 1,
            "Main skin requires a single blink: " + string.Join(", ", skins.Select(s => s.name + "/" +
            string.Join("+", Enumerable.Range(0, s.sharedMesh.blendShapeCount).Select(s.sharedMesh.GetBlendShapeName)))));
        var left = animator.GetBoneTransform(HumanBodyBones.LeftEye);
        var right = animator.GetBoneTransform(HumanBodyBones.RightEye);
        Check(left && right && left != right, "Missing eye pivots");
        SkinnedMeshRenderer Globe(Transform pivot)
        {
            var skin = skins.Single(s => s.name == pivot.name + "Globe");
            Check(skin.bones.Contains(pivot) && skin.sharedMaterials.Single().name == "WD_Eye", "Eye skin mismatch");
            return skin;
        }
        var l = Globe(left);
        var r = Globe(right);
        foreach (var s in new[] { face, l, r })
            Check(s.sharedMesh.HasVertexAttribute(VertexAttribute.Color), "Missing colours on " + s.name);
        var l0 = left.rotation;
        var r0 = right.rotation;
        float rest = face.GetBlendShapeWeight(blink);
        Check(Mathf.Abs(rest) < .01f, "Unexpected initial blink weight: " + rest);
        const int side = 440;
        var sheet = new Texture2D(3 * side, side, TextureFormat.RGB24, false);
        var target = RenderTexture.GetTemporary(side, side, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
        var previous = RenderTexture.active;
        var saved = cam.targetTexture;
        var mesh = new Mesh();
        Vector3[] Positions(SkinnedMeshRenderer skin)
        {
            skin.BakeMesh(mesh);
            return mesh.vertices.Select(skin.transform.TransformPoint).ToArray();
        }
        float Travel(Vector3[] before, SkinnedMeshRenderer skin) =>
            1000f * before.Zip(Positions(skin), Vector3.Distance).Max();
        void Panel(int index)
        {
            // Camera.Render in one editor tick may reuse the first skin buffer.
            // Give each pose its own SkinnedMeshRenderer before its first draw.
            var sample = Object.Instantiate(animator.gameObject);
            try
            {
                SceneManager.MoveGameObjectToScene(sample, cam.scene);
                var rig = sample.GetComponent<Animator>();
                rig.Rebind();
                rig.GetBoneTransform(HumanBodyBones.LeftEye).rotation = left.rotation;
                rig.GetBoneTransform(HumanBodyBones.RightEye).rotation = right.rotation;
                sample.GetComponentInChildren<SkinnedMeshRenderer>().SetBlendShapeWeight(blink,
                    face.GetBlendShapeWeight(blink));
                foreach (var s in skins) s.enabled = false;
                cam.Render();
                RenderTexture.active = target;
                sheet.ReadPixels(new Rect(0, 0, side, side), index * side, 0);
            }
            finally
            {
                foreach (var s in skins) s.enabled = true;
                Object.DestroyImmediate(sample);
            }
        }
        try
        {
            cam.targetTexture = target;
            cam.orthographicSize = .112f;
            cam.transform.SetPositionAndRotation(.5f * (left.position + right.position) + report.facing,
                Quaternion.LookRotation(-report.facing, Vector3.up));
            var a = Positions(l);
            var b = Positions(r);
            var c = Positions(face);
            Panel(0);
            var angle = Quaternion.AngleAxis(12f, Vector3.up);
            left.rotation = angle * l0;
            right.rotation = angle * r0;
            report.leftTravelMm = Travel(a, l);
            report.rightTravelMm = Travel(b, r);
            Panel(1);
            left.rotation = l0;
            right.rotation = r0;
            face.SetBlendShapeWeight(blink, 100f);
            report.lidTravelMm = Travel(c, face);
            Panel(2);
            sheet.Apply();
            File.WriteAllBytes(path, sheet.EncodeToPNG());
            var pixels = sheet.GetPixels32();
            for (int y = 0; y < side; ++y)
                for (int x = 0; x < side; ++x)
                {
                    int i = 3 * side * y + x;
                    if (Changed(pixels[i], pixels[i + side])) ++report.glancePixels;
                    if (Changed(pixels[i], pixels[i + side * 2])) ++report.blinkPixels;
                }
            Check(report.leftTravelMm > .5f && report.rightTravelMm > .5f && report.lidTravelMm > 1f &&
                  report.glancePixels > 100 && report.blinkPixels > 200, "Missing visible eye actuation");
        }
        finally
        {
            left.rotation = l0;
            right.rotation = r0;
            face.SetBlendShapeWeight(blink, rest);
            cam.targetTexture = saved;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(sheet);
            Object.DestroyImmediate(mesh);
        }
    }

    static bool Changed(Color32 a, Color32 b) =>
        Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 45;

    static void Render(Scene scene, string path, Report report, Animator animator)
    {
        Check(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "Preview requires graphics. Omit -nographics.");
        var cameraObject = new GameObject("Avatar preview camera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var cam = cameraObject.AddComponent<Camera>();
        cam.scene = scene;
        cam.enabled = false;
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.15f, .18f, .25f);
        var lightObject = new GameObject("Avatar preview key");
        SceneManager.MoveGameObjectToScene(lightObject, scene);
        var light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.05f;
        const int side = 1024;
        var frame = new Texture2D(side * 2, side, TextureFormat.RGB24, false);
        var target = RenderTexture.GetTemporary(side, side, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
        var previous = RenderTexture.active;
        try
        {
            cam.targetTexture = target;
            cam.aspect = 1;
            for (int i = 0; i < 2; i++)
            {
                Vector3 view = Quaternion.AngleAxis(i * 135, Vector3.up) * report.facing;
                cam.transform.SetPositionAndRotation(report.center + view * report.size.magnitude * 2,
                    Quaternion.LookRotation(-view, Vector3.up));
                Vector3 right = cam.transform.right;
                float width = Mathf.Abs(right.x) * report.size.x + Mathf.Abs(right.z) * report.size.z;
                cam.orthographicSize = .54f * Mathf.Max(report.size.y, width);
                light.transform.rotation = cam.transform.rotation * Quaternion.Euler(30, -25, 0);
                cam.Render();
                RenderTexture.active = target;
                frame.ReadPixels(new Rect(0, 0, side, side), side * i, 0);
            }
            frame.Apply();
            File.WriteAllBytes(path, frame.EncodeToPNG());

            // Compare the asset from the reference sheet angles. Keep the same
            // orthographic scale in each panel, including the tail in side view.
            string sheetPath = Path.Combine(Path.GetDirectoryName(path), "threeViews.png");
            RejectLink(sheetPath);
            const int panel = 800;
            var sheet = new Texture2D(3 * panel, side, TextureFormat.RGB24, false);
            try
            {
                cam.backgroundColor = new Color(.98f, .975f, .995f);
                cam.orthographicSize = .545f * report.size.y;
                for (int i = 0; i < 3; i++)
                {
                    var view = Quaternion.AngleAxis(-90 * i, Vector3.up) * report.facing;
                    cam.transform.SetPositionAndRotation(report.center + view * report.size.magnitude * 2,
                        Quaternion.LookRotation(-view, Vector3.up));
                    cam.Render();
                    RenderTexture.active = target;
                    sheet.ReadPixels(new Rect((side - panel) / 2, 0, panel, side), panel * i, 0);
                }
                sheet.Apply();
                File.WriteAllBytes(sheetPath, sheet.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(sheet); }
            if (report.materials.Contains("WD_Eye"))
                CheckEyes(cam, animator, Path.Combine(Path.GetDirectoryName(path), "eyesUnity.png"), report);
            Color32[] pixels = frame.GetPixels32();
            var bg = pixels[0];
            int pink = 0;
            foreach (var p in pixels)
            {
                if (Math.Abs(p.r - bg.r) + Math.Abs(p.g - bg.g) + Math.Abs(p.b - bg.b) > 30) report.visiblePixels++;
                if (p.r > 245 && p.b > 245 && p.g < 15) pink++;
            }
            Check(report.visiblePixels > pixels.Length / 100 && pink < report.visiblePixels / 100,
                  "Blank or missing-shader preview");
        }
        finally
        {
            cam.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(frame);
        }
    }
}
