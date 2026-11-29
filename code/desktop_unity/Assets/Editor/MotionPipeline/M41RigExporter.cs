using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using FuXuanPet.Core.M1;
using UnityEngine;

/// <summary>
/// M4.1 offline motion pipeline: export the FuXuan rest hierarchy, Humanoid
/// mapping and body axes to tools/motion_pipeline/config/fuxuan_rig.json.
/// This file only reads the official prefab; it does not touch runtime code.
/// </summary>
public static class M41RigExporter
{
    private const string OutputPath = "tools/motion_pipeline/config/fuxuan_rig.json";

    [Serializable]
    private class BoneRecord
    {
        public string name;
        public string path;
        public int parent;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 localScale;
    }

    [Serializable]
    private class HumanRecord
    {
        public string humanName;
        public string boneName;
        public string path;
    }

    [Serializable]
    private class RigRecord
    {
        public string prefabPath;
        public string animatorPath;
        public bool isHuman;
        public float humanScale;
        public float modelHeightMeters;
        public float meshMinY;
        public Vector3 characterLeft;
        public Vector3 characterUp;
        public Vector3 characterForward;
        public float restFootLeftY;
        public float restFootRightY;
        public float restToeLeftY;
        public float restToeRightY;
        public BoneRecord[] bones;
        public HumanRecord[] human;
    }

    [MenuItem("Tools/Fu Xuan/M4.1/Export rig JSON")]
    public static void Export()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FuXuanOfficialImporter.ResourcesPrefabPath);
        if (prefab == null)
            throw new InvalidOperationException("Official Fu Xuan prefab missing: " + FuXuanOfficialImporter.ResourcesPrefabPath);

        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        try
        {
            Animator animator = instance.GetComponentInChildren<Animator>();
            if (animator == null || animator.avatar == null || !animator.isHuman)
                throw new InvalidOperationException("Official prefab has no valid Humanoid Animator.");

            Transform[] transforms = instance.GetComponentsInChildren<Transform>(true);
            var indexByTransform = new Dictionary<Transform, int>();
            for (int i = 0; i < transforms.Length; i++)
                indexByTransform[transforms[i]] = i;

            var bones = new BoneRecord[transforms.Length];
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                bones[i] = new BoneRecord
                {
                    name = t.name,
                    path = AnimationUtility.CalculateTransformPath(t, animator.transform),
                    parent = t.parent != null && indexByTransform.TryGetValue(t.parent, out int p) ? p : -1,
                    localPosition = t.localPosition,
                    localRotation = t.localRotation,
                    localScale = t.localScale
                };
            }

            var profile = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
            if (profile == null) throw new InvalidOperationException("Missing CharacterRigProfile.");
            var human = new List<HumanRecord>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var id = (HumanBodyBones)i;
                Transform bone = profile.ResolveBone(animator, id);
                if (bone == null) continue;
                human.Add(new HumanRecord
                {
                    humanName = id.ToString(),
                    boneName = bone.name,
                    path = AnimationUtility.CalculateTransformPath(bone, animator.transform)
                });
            }

            Transform armL = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform armR = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform footL = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform footR = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            Transform toeL = animator.GetBoneTransform(HumanBodyBones.LeftToes);
            Transform toeR = animator.GetBoneTransform(HumanBodyBones.RightToes);

            Vector3 up = Vector3.up;
            Vector3 left = Vector3.ProjectOnPlane(armL.position - armR.position, up).normalized;
            // Unity's anatomical left for a +Z-facing rig is -X.
            Vector3 forward = Vector3.Cross(up, left).normalized;

            Bounds bounds = new Bounds(instance.transform.position, Vector3.zero);
            bool hasBounds = false;
            foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
                else bounds.Encapsulate(renderer.bounds);
            }

            var record = new RigRecord
            {
                prefabPath = FuXuanOfficialImporter.ResourcesPrefabPath,
                animatorPath = AnimationUtility.CalculateTransformPath(animator.transform, instance.transform),
                isHuman = animator.isHuman,
                humanScale = animator.humanScale,
                modelHeightMeters = hasBounds ? bounds.size.y : 0f,
                meshMinY = hasBounds ? bounds.min.y : 0f,
                characterLeft = left,
                characterUp = up,
                characterForward = forward,
                restFootLeftY = footL != null ? footL.position.y : 0f,
                restFootRightY = footR != null ? footR.position.y : 0f,
                restToeLeftY = toeL != null ? toeL.position.y : 0f,
                restToeRightY = toeR != null ? toeR.position.y : 0f,
                bones = bones,
                human = human.ToArray()
            };

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            string output = Path.Combine(projectRoot, OutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(record, true), new UTF8Encoding(false));
            AssetDatabase.Refresh();
            Debug.Log($"[M4.1] rig exported bones={bones.Length} human={human.Count} height={record.modelHeightMeters:F3}m " +
                      $"meshMinY={record.meshMinY:F4} forward={record.characterForward} -> {output}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }
}
