#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;

// Reviewed local assets for the private ceiling harness. The graph
// publishes a factory only. Compiling/running the graph never opens a file.
public static class TrialAvatar47
{
    public const string EyesId = "rig.eyes47";
    public const string EyesProfile = "r47eyes";
    public const string Id = "rig.dragon47";
    public const string Profile = "r47dragon";
    public static readonly FxPort<Func<GameObject>> Port = new FxPort<Func<GameObject>>("rig/isolated47");
    const string BundleHash = "edfd4117452a73602c27879ac85a389b45923fae01858278bd1d212768dc02be";
    const int BundleBytes = 20448469;

    const string EyesHash = "4ba202f382fde11d5fc2f14392e95b6a1ce77cb42757f2886473fe9948383966";
    const string EyesDirectory = "v52";
    const int EyesBytes = 23590414;

    [FxExport(Id)]
    static FxUnit Create() => FxUnit.Provide(Id, FxDomain.Startup, Port, _ => () => Load(false));

    [FxExport(EyesId)]
    static FxUnit CreateEyes() => FxUnit.Provide(EyesId, FxDomain.Startup, Port, _ => () => Load(true));

    public static bool IsTrialProfile(string profile) => profile == Profile || profile == EyesProfile;
    public static bool Matches(string profile, string provider) =>
        (profile == Profile && provider == Id) || (profile == EyesProfile && provider == EyesId);

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // A pure check so tests can exercise negative cases without reading real profiles.
    public static bool IsTrial(string profile, string mode, string data, string playerData,
        Func<string,string> env)
    {
        if (!IsTrialProfile(profile) || mode != "C" || env("FX_DRAGON47") != "1" ||
            env("FU_XUAN_NO_CLOUD") != "1" || env("FU_XUAN_VISUAL_CAPTURE") != "0" ||
            env("FX_R26_REVIEW") != "1" || env("FX_R32_PROBE") != "1" ||
            string.IsNullOrEmpty(data) || string.IsNullOrEmpty(playerData)) return false;
        var account = new DirectoryInfo(data);
        var player = new DirectoryInfo(playerData);
        var build = player.Parent;
        if (!Same(account.Parent?.Parent?.FullName, @"E:\FuXuanLab\scratch") ||
            !Same(build?.Parent?.FullName, account.Parent.FullName) ||
            !Same(player.Name, "DesktopPet_Data") ||
            !(build.Name == "player" || build.Name == "checkpack" || build.Name == "xpack") ||
            Same(account.Name, build.Name) || Same(account.Name, "rig")) return false;
        foreach (string key in new[] { "FU_XUAN_DATA", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "TEMP", "TMP" })
            if (!Same(env(key), account.FullName)) return false;
        return true;
    }

    // Pin the actual bytes passed to Unity. A changed report or a replaced
    // bundle on disk cannot authorize another model or a scripted prefab.
    public static bool Reviewed(byte[] bytes, bool eyes = false)
    {
        if (bytes == null || bytes.Length != (eyes ? EyesBytes : BundleBytes)) return false;
        using var hash = SHA256.Create();
        return Same(BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", ""), eyes ? EyesHash : BundleHash);
    }

    static void RequirePlain(FileSystemInfo path)
    {
        if (!path.Exists || (path.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Missing or redirected trial path: " + path.Name);
    }

    static GameObject Load(bool eyes)
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (!Matches(FxRuntime.Profile, eyes ? EyesId : Id) ||
            !IsTrial(FxRuntime.Profile, CeilingProbe.Mode, DataPathConfig.DataRoot,
                     Application.dataPath, Environment.GetEnvironmentVariable) || !DataPathConfig.IsTestMode)
            throw new InvalidOperationException("Dragon avatar requires an isolated ceiling C account");
        var account = new DirectoryInfo(DataPathConfig.DataRoot);
        var task = account.Parent;
        var file = new FileInfo(Path.Combine(task.FullName, "rig", eyes ? EyesDirectory : "v4", "bundle", "gpt_avatar47"));
        foreach (var start in new[] { account, new DirectoryInfo(Application.dataPath), file.Directory })
            for (var dir = start; dir != null; dir = dir.Parent) RequirePlain(dir);
        foreach (string marker in new[] { ".test_mode", ".ceiling-opt-in", "MANIFEST.json" })
            RequirePlain(new FileInfo(Path.Combine(account.FullName, marker)));
        RequirePlain(new FileInfo(Path.Combine(task.FullName, "MANIFEST.json")));
        RequirePlain(file);
        byte[] bytes;
        using (var input = new BinaryReader(file.OpenRead()))
        {
            int size = eyes ? EyesBytes : BundleBytes;
            if (input.BaseStream.Length != size) throw new InvalidDataException("Unexpected avatar size");
            bytes = input.ReadBytes(size);
        }
        if (!Reviewed(bytes, eyes)) throw new InvalidDataException("Unreviewed avatar bundle");
        var bundle = AssetBundle.LoadFromMemory(bytes);
        if (!bundle) throw new InvalidDataException("Cannot open reviewed avatar");
        bool keep = false;
        try
        {
            var prefab = bundle.LoadAsset<GameObject>("avatar47.prefab");
            if (!prefab || prefab.GetComponentsInChildren<Component>(true).Any(c =>
                    !(c is Transform || c is SkinnedMeshRenderer || c is Animator)))
                throw new InvalidDataException("Unexpected avatar components");
            var rig = prefab.GetComponent<Animator>();
            var skins = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (!rig || !rig.avatar || !rig.avatar.isValid || !rig.avatar.isHuman ||
                skins.Length != (eyes ? 7 : 5) || skins[0].name != "GPT_Body_Hair_Costume" ||
                skins.Any(s => !s.sharedMesh || s.sharedMesh.blendShapeCount != (eyes && s == skins[0] ? 1 : 0)) ||
                (eyes && skins[0].sharedMesh.GetBlendShapeIndex("まばたき") != 0))
                throw new InvalidDataException("Reviewed rig or skin mismatch");
            keep = true;
            return prefab;
        }
        finally { bundle.Unload(!keep); }
#else
        throw new InvalidOperationException("Dragon trial is only available in an isolated Windows daily Player");
#endif
    }

    // Weak identity ties calibration to this instantiated animator and its
    // current assembly. Neither a named character nor a clone inherits it.
    static readonly ConditionalWeakTable<Animator,FxGraph> bound = new ConditionalWeakTable<Animator,FxGraph>();

    internal static void RecordBinding(Animator rig)
    {
        var graph = FxRuntime.Current;
        if (graph == null || !Matches(FxRuntime.Profile, graph.Provider(Port)))
            throw new InvalidOperationException("Unexpected trial rig provider");
        if (FxRuntime.Profile == EyesProfile)
        {
            var skins = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var id in new[] { HumanBodyBones.LeftEye, HumanBodyBones.RightEye })
            {
                var pivot = rig.GetBoneTransform(id);
                if (!pivot || pivot.name != id.ToString() || !skins.Any(s =>
                    s.name == pivot.name + "Globe" && s.bones.Contains(pivot) &&
                    s.sharedMaterials.Length == 1 && s.sharedMaterials[0].name.Replace(" (Instance)", "") == "WD_Eye"))
                    throw new InvalidDataException("Missing bound eye: " + id);
            }
        }
        bound.Add(rig, graph);
    }

    internal static bool IsVerifiedRig(BodyPoseCommit body) =>
        body && body.Rig && body.Rig.gameObject == body.gameObject &&
        bound.TryGetValue(body.Rig, out var graph) && ReferenceEquals(graph, FxRuntime.Current);

    internal static CharacterBodyAssets.Slots Slots() => new CharacterBodyAssets.Slots
    {
        schema = 1, localOnly = true, roleId = "gpt_white_dragon", packId = "gpt_white_dragon",
        heightMeters = 1.65f, palmSlots = new[] { "WD_Palm" }, bodySlots = new[] { "WD_Body", "WD_Palm" },
        clothSlots = new[] { "WD_Dress", "WD_Sleeve" }, trimSlots = new[] { "WD_Trim" },
        frontLocks = Array.Empty<string>(), expressions = Array.Empty<CharacterBodyAssets.Expression>()
    };
}

public partial class Model3DRenderer
{
    CharacterBodyAssets.Slots _avatar47Slots;

    GameObject TrialPrefab47()
    {
        var graph = FxRuntime.Current;
        if (graph == null || !graph.HasPort(TrialAvatar47.Port))
        {
            if (TrialAvatar47.IsTrialProfile(FxRuntime.Profile))
                throw new InvalidOperationException("Missing isolated trial rig provider");
            return null;
        }
        try
        {
            var prefab = graph.Read(TrialAvatar47.Port)();
            _avatar47Slots = TrialAvatar47.Slots();
            return prefab;
        }
        catch
        {
            FxRuntime.Report("rig47", "refused");
            throw;
        }
    }

    Transform _left47, _right47;
    Quaternion _leftRest47, _rightRest47;
    int _sampleFrame47 = -1, _eyeFrames47, _bothMoved47, _closedFrames47;
    float _leftPeak47, _rightPeak47, _blinkPeak47;

    void BindTrialGaze47()
    {
        if (FxRuntime.Profile != TrialAvatar47.EyesProfile) return;
        if (!TrialAvatar47.IsVerifiedRig(_bodyPoseCommit) || !_lookAtController.BindHumanoidGaze(_animator))
            throw new InvalidDataException("The trial role could not bind humanoid gaze");
        _left47 = _animator.GetBoneTransform(HumanBodyBones.LeftEye);
        _right47 = _animator.GetBoneTransform(HumanBodyBones.RightEye);
        _leftRest47 = _left47.localRotation;
        _rightRest47 = _right47.localRotation;
        FxRuntime.Report("face47", "gaze-blink-bound");
    }

    // Observe the committed skin after MicroLife and gaze layers. Include no eye control or pose writes here.
    void SampleTrialGaze47()
    {
        if (!_left47 || !_right47 || _sampleFrame47 == Time.frameCount) return;
        _sampleFrame47 = Time.frameCount;
        float left = Quaternion.Angle(_leftRest47, _left47.localRotation);
        float right = Quaternion.Angle(_rightRest47, _right47.localRotation);
        float blink = _meshRenderer.GetBlendShapeWeight(0);
        _leftPeak47 = Mathf.Max(_leftPeak47, left);
        _rightPeak47 = Mathf.Max(_rightPeak47, right);
        _blinkPeak47 = Mathf.Max(_blinkPeak47, blink);
        if (Mathf.Min(left, right) > 1f) ++_bothMoved47;
        if (blink > 48f) ++_closedFrames47;
        if (++_eyeFrames47 % 300 == 0)
            Debug.Log($"[Avatar47] gaze frames={_eyeFrames47} bilateral={_bothMoved47} leftPeak={_leftPeak47:F2} " +
                $"rightPeak={_rightPeak47:F2} blinkPeak={_blinkPeak47:F2} over48={_closedFrames47} microIdle={_microLife?.OwnsIdle}");
    }

    void BindTrial47()
    {
        if (_avatar47Slots == null) return;
        if (!_animator || !_animator.isHuman || !_meshRenderer ||
            !_animator.GetBoneTransform(HumanBodyBones.LeftHand) ||
            !_animator.GetBoneTransform(HumanBodyBones.RightHand))
            throw new InvalidDataException("Missing instantiated trial humanoid or hands");
        // The base renderer already owns the main skin. Include the separate
        // wing materials in the same fade, lighting and disposal path.
        foreach (var skin in _modelRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skin == _meshRenderer) continue;
            foreach (var mat in skin.materials)
            {
                _runtimeMaterials.Add(mat);
                _baseMaterialAlphas.Add(mat.HasProperty("_AlphaScale") ? mat.GetFloat("_AlphaScale") : 1f);
                _baseOutlineWidths.Add(mat.HasProperty("_OutlineWidth") ? mat.GetFloat("_OutlineWidth") : 0f);
            }
        }
        bool eyes = FxRuntime.Profile == TrialAvatar47.EyesProfile;
        if (eyes && _meshRenderer.sharedMesh.GetBlendShapeIndex("まばたき") != 0)
            throw new InvalidDataException("Blink is not on the selected skin");
        _modelHeightMeters = _avatar47Slots.heightMeters;
        _characterAdaptation = new CharacterRigAdaptation
        {
            PackId = _avatar47Slots.packId, HeightMeters = _modelHeightMeters,
            HeightScaleRatio = _modelHeightMeters / CharacterRigAdaptation.BaselineReferenceHeightMeters,
            ExpressionBackend = eyes ? "blink-only" : "none"
        };
        TrialAvatar47.RecordBinding(_animator);
        FxRuntime.Current.Usage(TrialAvatar47.Port)();
        var version = eyes ? "v5" : "v4";
        var face = eyes ? "gaze-blink" : "unavailable";
        FxRuntime.Report("rig47", "dragon-" + version + "-bound");
        FxRuntime.Report("face47", face);
        Debug.Log($"[Avatar47] gpt_white_dragon {version} bound | humanoid=1 | blendShapes={_meshRenderer.sharedMesh.blendShapeCount} | expressions={face}");
    }
}


// v4 supplies independent upper-arm-attached sleeve strips, not the official
// linked garment, trim or collision specification. Register their *actual*
// segments with the existing fallback solver. It alone advances the cloth
// after BodyPoseCommit. None of the M19 readiness flags are changed.
public partial class FuXuanSpringBone
{
    Mesh trialMesh;
    int[] trialVertices;
    readonly List<Vector3> trialPoints = new List<Vector3>();
    // The imported strips are anchored to the upper arms. Following the
    // complete arm roll turns a metre of cloth through the torso. Retain the
    // authored drape in the actor's frame and let only part of the shoulder
    // swing carry it. The spring solver still owns the final bone rotations.
    sealed class TrialDrape
    {
        public ChainNode Node;
        public Quaternion Local, InBody;
        public Vector3 Anchor;
    }

    BodyPoseCommit trialOwner;
    readonly List<TrialDrape> trialDrapes = new List<TrialDrape>();
    float trialNext, trialStart = float.PositiveInfinity;
    int trialFrame = -1;
    TrialStats trialPhase;
    readonly TrialStats trialAll = new TrialStats("all"), trialBefore = new TrialStats("before"),
        trialTransfer = new TrialStats("transfer"), trialLive = new TrialStats("live");

    void PrepareTrialDrape(IPoseSource source)
    {
        if (!trialOwner || trialOwner.Source != source || !_modelRoot) return;
        foreach (var d in trialDrapes)
        {
            var root = d.Node.Bone;
            var authored = _modelRoot.rotation * d.InBody;
            var relative = root.parent.rotation * d.Local;
            var hanging = Quaternion.Slerp(authored, relative, .2f);
            var rod = hanging * d.Node.LocalAimAxis * d.Node.SegmentLength;
            // Carry only a fraction of the anchor displacement into the
            // distal length. Protect the opened side during a full turn.
            var offset = Vector3.ProjectOnPlane(_modelRoot.TransformPoint(d.Anchor) - root.position, Vector3.up);
            var aim = rod + Vector3.ClampMagnitude(offset * .45f, d.Node.SegmentLength * .18f);
            d.Node.RestLocalRot = Quaternion.Inverse(root.parent.rotation) *
                Quaternion.FromToRotation(rod, aim) * hanging;
        }
    }

    sealed class TrialStats
    {
        readonly string phase;
        float body = float.PositiveInfinity, arm = float.PositiveInfinity, floor = float.PositiveInfinity;
        float swing, hip = float.PositiveInfinity;
        int samples, bodyInside, armInside, floorInside;
        public TrialStats(string phase) { this.phase = phase; }

        public void Record(float b, float a, float f, float hips, float angle)
        {
            body = Mathf.Min(body, b);
            arm = Mathf.Min(arm, a);
            floor = Mathf.Min(floor, f);
            swing = Mathf.Max(swing, angle);
            hip = Mathf.Min(hip, hips);
            if (b < 0) ++bodyInside;
            if (a < 0) ++armInside;
            if (f < 0) ++floorInside;
            if (++samples == 1 || samples % 12 == 0) Report();
        }

        public void Report()
        {
            if (samples == 0) return;
            Debug.Log($"[Avatar47] basic sleeve samples={samples} phase={phase} maxSwingDeg={swing:F2} " +
                $"minBodyCapsuleMm={body*1000:F1} minArmHandCapsuleMm={arm*1000:F1} minFloorMm={floor*1000:F1} " +
                $"minHipMm={hip*1000:F1} bodyInside={bodyInside} armInside={armInside} floorInside={floorInside}");
        }
    }

    internal void BindTrialSleeves(BodyPoseCommit body, SkinnedMeshRenderer skin)
    {
        if (!TrialAvatar47.IsVerifiedRig(body) || body.gameObject != gameObject ||
            HasOfficialPhysicsSpec || _nodes.Count != 0 || _colliders.Count != 0 || _warmedUp ||
            !skin || !skin.transform.IsChildOf(_modelRoot))
            throw new InvalidDataException("Unexpected trial garment owner");

        var bones = skin.bones;
        Transform Joint(HumanBodyBones id) => body.Rig.GetBoneTransform(id);
        var hips = Joint(HumanBodyBones.Hips);
        float span = Vector3.Distance(Joint(HumanBodyBones.LeftUpperLeg).position,
                                     Joint(HumanBodyBones.RightUpperLeg).position);
        if (!(span > .04f && span < .4f)) throw new InvalidDataException("Invalid trial pelvis");

        // Endpoints follow their own bones. These are conservative interior
        // capsules, not a measurement of the complete dressed surface.
        void Guard(Transform a, Transform b, float radius, bool leg = false, bool arm = false)
        {
            _colliders.Add(new ColliderNode
            {
                Bone = a, LocalP1 = a.InverseTransformPoint(b.position), Radius = radius,
                IsBody = !leg && !arm, IsLeg = leg, IsLowerArm = arm, GroupBit = 1
            });
        }
        Guard(hips, Joint(HumanBodyBones.Chest), span * .55f);
        foreach (bool left in new[] { true, false })
        {
            var upper = Joint(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var wrist = Joint(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var elbow = Joint(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var finger = Joint(left ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal);
            var thigh = Joint(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
            var knee = Joint(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            var foot = Joint(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
            Guard(thigh, knee, span * .32f, leg: true);
            Guard(knee, foot, span * .21f, leg: true);
            Guard(elbow, wrist, Vector3.Distance(elbow.position, wrist.position) * .13f, arm: true);
            Guard(wrist, finger, Vector3.Distance(wrist.position, finger.position) * .13f, arm: true);
            string prefix = left ? "LeftSleeve" : "RightSleeve";
            var parent = upper;
            for (int i = 1; i <= 2; ++i)
            {
                var node = parent.Find(prefix + i);
                var tip = node ? node.Find(prefix + (i + 1)) : null;
                if (!tip || Array.IndexOf(bones, node) < 0 || Array.IndexOf(bones, tip) < 0)
                    throw new InvalidDataException("Missing skinned chain: " + prefix);
                float length = Vector3.Distance(node.position, tip.position);
                if (!(length > .01f && length < .6f)) throw new InvalidDataException("Bad sleeve segment");
                // Longer strips need a larger swing envelope than a short
                // ornament. Fit the guards and midpoint contacts on first solve.
                float bend = (i == 1 ? 10f : 9f) * Mathf.Deg2Rad;
                _nodes.Add(new ChainNode
                {
                    Bone = node, RestLocalRot = node.localRotation, SegmentLength = length,
                    LocalAimAxis = node.InverseTransformPoint(tip.position).normalized,
                    CurTipWorld = tip.position, Radius = span * .38f, ChainDepth = i,
                    Category = "sleeve", ProjectsMidpoint = true, Stiffness = .2f,
                    Drag = .68f, Gravity = 1.6f, MaxAngleRadians = bend, MinAimDot = Mathf.Cos(bend)
                });
                if (i == 1)
                    trialDrapes.Add(new TrialDrape
                    {
                        Node = _nodes[_nodes.Count - 1], Local = node.localRotation,
                        InBody = Quaternion.Inverse(_modelRoot.rotation) * node.rotation,
                        Anchor = _modelRoot.InverseTransformPoint(node.position)
                    });
                parent = node;
            }
        }

        int slot = Array.FindIndex(skin.sharedMaterials, mat => mat &&
            mat.name.Replace(" (Instance)", "") == "WD_Sleeve");
        if (slot < 0) throw new InvalidDataException("Missing trial sleeve material");
        trialMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
        skin.BakeMesh(trialMesh);
        trialVertices = trialMesh.GetTriangles(slot).Distinct().ToArray();
        if (trialVertices.Length == 0) throw new InvalidDataException("Missing trial sleeve geometry");
        trialOwner = body;
        body.PoseCommitted += PrepareTrialDrape;
        Debug.Log($"[Avatar47] sleeve=basic segments={_nodes.Count} guards={_colliders.Count} vertices={trialVertices.Length}");
    }

    internal bool TrialSleevesReady(BodyPoseCommit body) =>
        TrialAvatar47.IsVerifiedRig(body) && body.gameObject == gameObject && trialMesh && _warmedUp &&
        isActiveAndEnabled && _nodes.Count == 4 && _projectionOrder.Count == 4 &&
        _nodes.TrueForAll(n => n.Bone && n.Category == "sleeve" && n.Contacts?.Length > 0);

    internal void TrialPresented()
    {
        if (float.IsPositiveInfinity(trialStart)) trialStart = Time.unscaledTime;
    }

    // Read the previous committed skin and its matching guards before the
    // next physics tick. A burst of fixed steps cannot resample one image.
    internal void SampleTrialSleeves(SkinnedMeshRenderer skin, bool active)
    {
        if (!trialMesh || !_warmedUp || trialFrame == Time.frameCount) return;
        float now = Time.unscaledTime;
        var phase = !active ? trialBefore : now - trialStart < .35f ? trialTransfer : trialLive;
        if (phase != trialPhase)
        {
            trialPhase?.Report();
            trialPhase = phase;
        }
        else if (now < trialNext) return;
        trialFrame = Time.frameCount;
        trialNext = now + (phase == trialTransfer ? .05f : .25f);
        skin.BakeMesh(trialMesh);
        trialMesh.GetVertices(trialPoints);
        var world = skin.localToWorldMatrix;
        float floor = float.PositiveInfinity, arm = floor, body = floor, swing = 0;
        foreach (int index in trialVertices)
        {
            Vector3 p = world.MultiplyPoint3x4(trialPoints[index]);
            floor = Mathf.Min(floor, p.y - GroundHeight);
            foreach (var guard in _colliders)
            {
                float gap = DistancePointToSegment(p, guard.WorldP0, guard.WorldP1) - guard.Radius;
                if (guard.IsLowerArm) arm = Mathf.Min(arm, gap);
                else body = Mathf.Min(body, gap);
            }
        }
        foreach (var node in _nodes)
            swing = Mathf.Max(swing, Quaternion.Angle(node.RestLocalRot, node.Bone.localRotation));
        foreach (var d in trialDrapes)
            swing = Mathf.Max(swing, Quaternion.Angle(d.Local, d.Node.Bone.localRotation));
        float hips = trialOwner.Rig.GetBoneTransform(HumanBodyBones.Hips).position.y - GroundHeight;
        trialAll.Record(body, arm, floor, hips, swing);
        phase.Record(body, arm, floor, hips, swing);
    }

    internal void EndTrialSleeves()
    {
        if (trialOwner) trialOwner.PoseCommitted -= PrepareTrialDrape;
        trialOwner = null;
        foreach (var d in trialDrapes) d.Node.RestLocalRot = d.Local;
        trialDrapes.Clear();
        trialPhase?.Report();
        trialAll.Report();
        if (trialMesh) Destroy(trialMesh);
        trialMesh = null;
    }
}
#endif
