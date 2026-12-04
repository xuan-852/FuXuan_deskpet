using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;

// Offline render of official-prefab poses. No Player or production data is opened.
public static class StayStillMeshReview
{
    [Serializable] private class Frame
    {
        public float[] q;
        public Vector3 hips;
        public Vector3 root;
        public float yaw;
    }
    [Serializable] private class Clip { public string id; public Frame[] frames; }
    [Serializable] private class Batch
    {
        public string[] bones;
        public Clip[] clips;
        public float fps;
        public float[] views;
        public int sampleStride;
    }

    private sealed class ReviewPose : IPoseSource
    {
        private readonly HumanBodyBones[] _bones;
        public Frame Input { private get; set; }

        public ReviewPose(HumanBodyBones[] bones) => _bones = bones;

        public void WritePose(PoseFrame frame)
        {
            for (int j = 0; j < _bones.Length; j++)
            {
                int k = j * 4;
                frame.SetRotation(_bones[j], new Quaternion(Input.q[k], Input.q[k + 1], Input.q[k + 2], Input.q[k + 3]));
            }
            frame.HipsLocalPosition = Input.hips;
        }
    }

    private sealed class ReviewSkins : IDisposable
    {
        private readonly SkinnedMeshRenderer[] _skins;
        private readonly Mesh[] _meshes;

        public ReviewSkins(GameObject pet)
        {
            _skins = Array.FindAll(pet.GetComponentsInChildren<SkinnedMeshRenderer>(), skin => skin.enabled);
            _meshes = new Mesh[_skins.Length];
            for (int i = 0; i < _skins.Length; i++)
            {
                var skin = _skins[i];
                var host = new GameObject("Baked review skin") { layer = skin.gameObject.layer };
                host.transform.SetParent(skin.transform, false);
                _meshes[i] = new Mesh();
                host.AddComponent<MeshFilter>().sharedMesh = _meshes[i];
                var renderer = host.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = skin.sharedMaterials;
                renderer.shadowCastingMode = skin.shadowCastingMode;
                renderer.receiveShadows = skin.receiveShadows;
                skin.enabled = false;
            }
        }

        public void BakeFrame()
        {
            // Camera.Render does not advance the editor player loop between samples.
            for (int i = 0; i < _skins.Length; i++)
                _skins[i].BakeMesh(_meshes[i]);
        }

        public void Dispose()
        {
            foreach (var mesh in _meshes)
                UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    public static void Render()
    {
        string directory = Environment.GetEnvironmentVariable("FU_XUAN_MESH_REVIEW");
        var batch = JsonUtility.FromJson<Batch>(File.ReadAllText(Path.Combine(directory, "frames.json")));
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var prefab = Resources.Load<GameObject>("FuXuan_Official");
        var views = batch.views ?? new[] { 18f };
        bool simulate = batch.fps > 0;
        int width = simulate ? 480 : 320;
        int height = simulate ? 540 : 360;
        int stride = Math.Max(1, batch.sampleStride);
        var camera = new GameObject("Pose review camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.20f, .22f, .25f);
        camera.orthographic = true;
        var light = new GameObject("Key light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(35, -25, 0);
        RenderSettings.ambientLight = Color.gray;
        bool hasGraphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
        var target = new RenderTexture(width, height, 24) { antiAliasing = hasGraphics ? 2 : 1 };
        camera.targetTexture = target;
        var prior = RenderTexture.active;
        bool checkContact = Environment.GetEnvironmentVariable("FU_XUAN_CHECK_SLEEVES") == "1";
        bool priorBackfaces = Physics.queriesHitBackfaces;
        using var contacts = checkContact ? new StreamWriter(Path.Combine(directory, "sleeve-crossings.csv")) : null;
        using var points = checkContact ? new StreamWriter(Path.Combine(directory, "sleeve-contact-points.csv")) : null;
        using var joints = new StreamWriter(Path.Combine(directory, checkContact ? "joints-contacts.csv" : "joints-render.csv"));
        contacts?.WriteLine("clip,frame,sleeve_edges,body_triangles,intersecting_edges");
        points?.WriteLine("clip,frame,sleeve_material,body_material,model_x,model_y,model_z");
        joints.WriteLine("clip,frame,joint,model_x,model_y,model_z");
        if (checkContact) Physics.queriesHitBackfaces = true;
        var image = new Texture2D(width, height, TextureFormat.RGB24, false);
        try
        {
            foreach (var clip in batch.clips)
            {
                var pet = UnityEngine.Object.Instantiate(prefab);
                try
                {
                    RenderClip(batch, clip, pet, directory, views, stride, camera, target, image, contacts, points, joints);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(pet);
                }
            }
        }
        finally
        {
            camera.targetTexture = null;
            Physics.queriesHitBackfaces = priorBackfaces;
            RenderTexture.active = prior;
            target.Release();
            UnityEngine.Object.DestroyImmediate(image);
        }
    }

    private static void RenderClip(Batch batch, Clip clip, GameObject pet, string directory,
        float[] views, int stride, Camera camera, RenderTexture target, Texture2D image,
        StreamWriter contacts, StreamWriter points, StreamWriter joints)
    {
        var animator = pet.GetComponentInChildren<Animator>();
        var roles = Array.ConvertAll(batch.bones, name => (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), name));
        var bones = Array.ConvertAll(roles, animator.GetBoneTransform);
        if (Array.Exists(bones, bone => bone == null) || roles[0] != HumanBodyBones.Hips)
            throw new InvalidDataException("Invalid official humanoid bone contract");
        animator.enabled = false;
        var head = animator.GetBoneTransform(HumanBodyBones.Head);
        var foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        var leftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var rightArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var restCenter = (head.position + foot.position) * .5f + Vector3.up * .04f;
        var restForward = Vector3.Cross(Vector3.up, leftArm.position - rightArm.position).normalized;
        float restSize = (head.position.y - foot.position.y) * .81f;
        BodyPoseCommit commit = null;
        ReviewPose input = null;
        FuXuanSpringBone springs = null;
        if (batch.fps > 0)
        {
            commit = pet.AddComponent<BodyPoseCommit>();
            commit.Initialize(animator);
            pet.AddComponent<FuXuanProceduralMotion>().Initialize(pet);
            input = new ReviewPose(roles);
            springs = pet.AddComponent<FuXuanSpringBone>();
            springs.Initialize(pet);
            if (!springs.HasOfficialPhysicsSpec)
                throw new InvalidDataException("Missing official garment physics");
            springs.ImportedMotionWeight = 1f;
        }

        var folder = Path.Combine(directory, clip.id);
        Directory.CreateDirectory(folder);
        using var reviewSkins = contacts == null ? new ReviewSkins(pet) : null;
        for (int i = 0; i < clip.frames.Length; i++)
        {
            var frame = clip.frames[i];
            var rootRotation = Quaternion.Euler(0, frame.yaw, 0);
            if (commit != null)
            {
                input.Input = frame;
                // The pose commit invokes the same sleeve-root compensation used by the Player.
                commit.CommitPreparedFrame(input, new Pose(frame.root, rootRotation));
                springs.Step(1f / batch.fps);
            }
            else
            {
                pet.transform.SetPositionAndRotation(frame.root, rootRotation);
                for (int j = 0; j < bones.Length; j++)
                {
                    int k = j * 4;
                    bones[j].localRotation = new Quaternion(frame.q[k], frame.q[k + 1], frame.q[k + 2], frame.q[k + 3]);
                }
                bones[0].localPosition = frame.hips;
            }
            if (i % stride != 0)
                continue;
            for (int j = 0; j < roles.Length; j++)
            {
                var local = pet.transform.InverseTransformPoint(bones[j].position);
                joints.WriteLine(FormattableString.Invariant($"{clip.id},{i},{roles[j]},{local.x:F6},{local.y:F6},{local.z:F6}"));
            }
            if (contacts != null)
            {
                CheckSleeves(pet, contacts, points, clip.id, i);
                continue;
            }
            reviewSkins.BakeFrame();
            // Horizontal tracking maintains a fixed vertical reference and camera yaw through the sequence.
            var center = springs == null ? (head.position + foot.position) * .5f : restCenter + frame.root;
            var forward = springs == null
                ? Vector3.Cross(Vector3.up, leftArm.position - rightArm.position).normalized : restForward;
            camera.orthographicSize = springs == null ? (head.position.y - foot.position.y) * .72f : restSize;
            for (int view = 0; view < views.Length; view++)
            {
                camera.transform.position = center + Quaternion.AngleAxis(views[view], Vector3.up) * forward * 3;
                camera.transform.LookAt(center);
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0);
                image.Apply();
                string name = views.Length == 1 ? $"{i:D2}.png" : $"{i:D4}-{view:D2}.png";
                File.WriteAllBytes(Path.Combine(folder, name), image.EncodeToPNG());
            }
        }
    }

    private static void CheckSleeves(GameObject pet, StreamWriter output, StreamWriter points, string clip, int frame)
    {
        var edges = new List<(int Start, int End, string Material)>();
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        var triangleMaterials = new List<string>();
        foreach (var skin in pet.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            var baked = new Mesh();
            skin.BakeMesh(baked);
            var positions = Array.ConvertAll(baked.vertices, skin.transform.TransformPoint);
            int offset = vertices.Count;
            vertices.AddRange(positions);
            for (int s = 0; s < baked.subMeshCount; s++)
            {
                string material = skin.sharedMaterials[s].name;
                if (material.EndsWith("+")) continue;
                var indices = baked.GetTriangles(s);
                if (material.Contains("袖") || material.Contains("腕花"))
                {
                    var seen = new HashSet<(int, int)>();
                    for (int k = 0; k < indices.Length; k += 3)
                    {
                        for (int e = 0; e < 3; e++)
                        {
                            int a = indices[k + e], b = indices[k + (e + 1) % 3];
                            if (seen.Add((Math.Min(a, b), Math.Max(a, b))))
                                edges.Add((offset + a, offset + b, material));
                        }
                    }
                }
                else if (material.Contains("上衣") || material.Contains("裙"))
                {
                    foreach (int v in indices) triangles.Add(offset + v);
                    for (int k = 0; k < indices.Length; k += 3) triangleMaterials.Add(material);
                }
            }
            UnityEngine.Object.DestroyImmediate(baked);
        }
        if (triangles.Count == 0 || edges.Count == 0) throw new InvalidDataException("Missing garment regions");
        var body = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        body.SetVertices(vertices); body.SetTriangles(triangles, 0);
        var host = new GameObject("Garment query");
        var surface = host.AddComponent<MeshCollider>(); surface.sharedMesh = body;
        int hits = 0;
        try
        {
            foreach (var edge in edges)
            {
                var start = vertices[edge.Start];
                var delta = vertices[edge.End] - start;
                float length = delta.magnitude;
                if (length < .0004f) continue;
                Vector3 direction = delta / length;
                if (!surface.Raycast(new Ray(start + .0002f * direction, direction), out var hit, length - .0004f))
                    continue;
                hits++;
                var local = pet.transform.InverseTransformPoint(hit.point);
                points.WriteLine(FormattableString.Invariant(
                    $"{clip},{frame},{Csv(edge.Material)},{Csv(triangleMaterials[hit.triangleIndex])},{local.x:F5},{local.y:F5},{local.z:F5}"));
            }
            output.WriteLine($"{clip},{frame},{edges.Count},{triangles.Count / 3},{hits}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(body);
        }
    }

    private static string Csv(string field) => "\"" + field.Replace("\"", "\"\"") + "\"";
}
