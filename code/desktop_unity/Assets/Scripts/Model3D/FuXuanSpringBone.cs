using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3D 符玄次级骨骼物理求解器：
/// - 从 Resources/FuXuan_Physics.json 加载官方 .pmx authored 物理图谱（52 运动学碰撞体 + ~440 动态刚体链 + 横向布料约束 + 碰撞掩码）；
/// - 按 .pmx collision_group_mask 执行精确 Capsule/Sphere 推离，防止长发/双马尾/裙摆/飘带穿模；
/// - 执行裙摆与外袖横向结构约束（裙横/外袖横），确保裙片顺滑联动不撕裂；
/// - 若公有克隆缺失本地物理 JSON，自动平滑回退到静态规则扫描模式，保证编辑模式与跨环境安全。
/// </summary>
[DefaultExecutionOrder(20)]
public partial class FuXuanSpringBone : MonoBehaviour
{
    // Linked panels already receive a world-space lateral correction on every
    // iteration. Relax only their inherited shift, keeping anchor lag and forces.
    private const float LinkedParentShare = .95f;
    private const string PhysicsSpecResourceName = "FuXuan_Physics";

    [Serializable]
    private class Vec3Spec { public float x, y, z; }

    [Serializable]
    private class ColliderSpec
    {
        public string name;
        public string bone;
        public int group;
        public int shape;
        public float radius;
        public Vec3Spec p0;
        public Vec3Spec p1;
    }

    [Serializable]
    private class DynamicBodySpec
    {
        public string name;
        public string bone;
        public string parentBone;
        public string childBone;
        public string category;
        public int group;
        public int mask;
        public float radius;
        public float mass;
        public float linearDamping;
        public float angularDamping;
        public float limitAngleDeg;
        public float springRot;
#if UNITY_EDITOR || FX_DAILY
        public Vec3Spec center;
#endif
    }

    [Serializable]
    private class CrossLinkSpec
    {
        public string name;
        public string boneA;
        public string boneB;
        public float restDist;
        public float limitAngleDeg;
    }

    [Serializable]
    private class FuXuanPhysicsSpec
    {
        public ColliderSpec[] colliders;
        public DynamicBodySpec[] bodies;
        public CrossLinkSpec[] crossLinks;
    }

    private class ColliderNode
    {
        public Transform Bone;
        public int GroupBit;
        public float Radius;
        public Vector3 LocalP0;
        public Vector3 LocalP1;
        public Vector3 WorldP0;
        public Vector3 WorldP1;
        public Vector3 Axis, Min, Max;
        public float LengthSquared;

        public void PrepareSegment()
        {
            Axis = WorldP1 - WorldP0;
            LengthSquared = Vector3.Dot(Axis, Axis);
            // Match the endpoint actually reconstructed by a + (b - a) * t,
            // including its last-bit rounding. All clamped t lie inside.
            Vector3 end = WorldP0 + Axis;
            Min = Vector3.Min(WorldP0, end);
            Max = Vector3.Max(WorldP0, end);
        }
        public bool IsHead;
        public bool IsBody;
        public bool IsLeg;
        public bool IsUpperArm;
        public bool IsLowerArm;
    }

    private class ChainNode
    {
        public Transform Bone;
        public Quaternion RestLocalRot;
        public Vector3 LocalAimAxis;
        public float SegmentLength;
        public Vector3 AnchorWorld;
        public Vector3 CurTipWorld;
        public Vector3 VelocityWorld;
        public float Stiffness;
        public float Drag;
        public float Gravity;
        public float MaxAngleRadians;
        public float MinAimDot;
        public float Radius;
        public int CollisionMask;
        public bool FollowsAnimatedPose;
        public bool ProjectsMidpoint;
        public bool AtCollar;
        public int ChainDepth;
#if UNITY_EDITOR || FX_DAILY
        public DrapeFrame Material;
        public SleevePanel Panel;
        public HangingTrim Hanging;
#endif
        public Transform Pelvis;
        public Vector3 RearNormal;
        public Vector3 RearRestTip;
        public bool HasCrossLink;
        public string Category;
        public ColliderContact[] Contacts;
        // Invariants for a single Step only. The parent's rotation is live.
        public Transform FrameParent;
        public float FrameDrape, FrameAim, FrameDot, FrameSpeed, FrameDamping;
        public float FrameStiffness, FrameGravity;
    }

    private struct ColliderContact
    {
        public ColliderNode Collider;
        public float Radius;
        public float MidpointRadius;
    }

    private struct CrossConstraint
    {
        public int NodeA;
        public int NodeB;
        public float RestDistance;
        public float Strength;
    }

    [Header("物理整体参数")]
    public float windStrength = FuXuan3DDefaults.SpringWindStrength;
    // Optional world-space flow from the active scene. Unset preserves the
    // existing desktop simulation. Never serialize a trial's weather.
    public Vector3? WorldBreeze { get; set; }
    public float inertiaScale = FuXuan3DDefaults.SpringInertiaScale;
    [Range(1, 3)] public int substeps = FuXuan3DDefaults.SpringSubsteps;
    [Range(1, 4)] public int solverIterations = FuXuan3DDefaults.SpringSolverIterations;

    private readonly List<ColliderNode> _colliders = new List<ColliderNode>();
    private readonly List<ChainNode> _projectionOrder = new List<ChainNode>();
    private readonly List<ChainNode> _nodes = new List<ChainNode>();
    private readonly List<ChainNode> _skirtSegments = new List<ChainNode>();
    private struct PanelRange
    {
        public float LowY, HighY, LowX, HighX, Radius;
    }
    private PanelRange[] _panelRanges = Array.Empty<PanelRange>();
    private readonly List<CrossConstraint> _crossConstraints = new List<CrossConstraint>();

    private Vector3 _externalScreenImpulse;
    private float _windClock;
    private float _walkWeight;
    private float _seatTransferWeight;
    private Transform _modelRoot;
    private Transform _chestGuardBone;
    private Vector3 _chestLocalBack;
    private bool _hasChestBackGuard;
    public FuXuanPet.Core.M4.MotionBrainProfile TurnTuning { private get; set; }
    private float _previousTurnYaw;
    private float _turnWeight;
    private bool TuneTail(ChainNode node) => _turnWeight > 0 && node.ChainDepth >= TurnTuning.tailDepth &&
        (node.Category == "ribbon" || node.Category == "twintail" || node.Category == "hair");
    private bool _warmedUp;
    private enum TailInput { Live, LoadingInAir, Landing }
    private TailInput _tailInput;
    private float _tailWarmupTime;

    public float ImportedMotionWeight { get; set; }
    public bool IsWalking { private get; set; }
    internal bool TransfersSeatSupport { get; set; }
    internal bool M0SkirtGuard { get; set; }
    internal System.Action<string> M0ClothMeasurement { get; set; }
    public bool IsGrounded { get; set; } = true;
    public float GroundHeight { get; set; }
    public bool HasOfficialPhysicsSpec { get; private set; }
    public int ColliderCount => _colliders.Count;
    public int DynamicNodeCount => _nodes.Count;
    public int CrossLinkCount => _crossConstraints.Count;

    private static readonly (string prefix, string category, float stiffness, float drag, float gravity, float maxAngle)[] FallbackRules =
    {
        ("馬尾_", "twintail", 0.40f, 0.62f, 0.16f, 6.0f),
        ("側長髮", "hair", 0.45f, 0.62f, 0.12f, 7.0f),
        ("劉海", "bangs", 0.62f, 0.68f, 0.05f, 5.5f),
        ("碎髮", "bangs", 0.60f, 0.68f, 0.05f, 5.5f),
        ("髮簪穗", "ornament", 0.36f, 0.56f, 0.34f, 15.0f),
        ("髮穗", "ornament", 0.36f, 0.56f, 0.34f, 15.0f),
        ("髪髻", "hair", 0.52f, 0.64f, 0.06f, 8.0f),
        ("髮髻", "hair", 0.52f, 0.64f, 0.06f, 8.0f),
        ("側髪", "hair", 0.48f, 0.62f, 0.10f, 8.0f),
        ("耳墜", "ornament", 0.38f, 0.56f, 0.30f, 14.0f),
        ("胸星盤", "ornament", 0.46f, 0.60f, 0.22f, 12.0f),
        ("領後星盤", "ornament", 0.46f, 0.62f, 0.18f, 10.0f),
        ("裙掛飾條", "ornament", 0.42f, 0.60f, 0.24f, 12.0f),
        ("裙飾穗", "ornament", 0.40f, 0.58f, 0.28f, 12.0f),
        ("裙_", "skirt", 0.44f, 0.65f, 0.18f, 7.5f),
        ("袖飄帶_", "ribbon", 0.30f, 0.64f, 0.28f, 7.0f),
        ("外袖_", "outer_sleeve", 0.55f, 0.68f, 0.08f, 7.0f),
        ("袖環_", "sleeve", 0.52f, 0.68f, 0.10f, 6.0f),
        ("袖_", "sleeve", 0.34f, 0.66f, 0.24f, 6.5f),
        ("內袖", "sleeve", 0.52f, 0.68f, 0.08f, 8.0f),
    };

    internal int ChainNodeCount => _nodes.Count;
    internal int ContactCount => _colliders.Count;
    internal int PanelCount => _skirtSegments.Count;
    CharacterBodyAssets sourceAssets;

    public void Initialize(GameObject modelRoot)
    {
#if UNITY_EDITOR || FX_DAILY
        CloseSleeves();
#endif
        _colliders.Clear();
        _nodes.Clear();
        _skirtSegments.Clear();
        _projectionOrder.Clear();
        _crossConstraints.Clear();
        _externalScreenImpulse = Vector3.zero;
        _windClock = _walkWeight = 0f;
        HasOfficialPhysicsSpec = false;
        collar = null;
        raisedCloth = null;
        raisedRig = null;
        _warmedUp = false;

        _modelRoot = modelRoot != null ? modelRoot.transform : null;
        _chestGuardBone = null;
        _chestLocalBack = Vector3.zero;
        _hasChestBackGuard = false;
        if (_modelRoot == null) return;

        var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
        var allTransforms = _modelRoot.GetComponentsInChildren<Transform>(true);
        foreach (Transform tr in allTransforms)
        {
            if (!byName.ContainsKey(tr.name))
                byName[tr.name] = tr;
        }
        if (!byName.TryGetValue("上半身2", out _chestGuardBone))
            byName.TryGetValue("上半身", out _chestGuardBone);
        GroundHeight = _modelRoot.position.y;

        sourceAssets = modelRoot.GetComponent<CompanionBody>()?.Assets ?? CharacterBodyAssets.Default;
        FuXuanPhysicsSpec spec = LoadPhysicsSpec(sourceAssets.Physics);
        if (spec != null && spec.bodies != null && spec.bodies.Length > 0)
        {
            InitializeFromOfficialSpec(spec, allTransforms, byName);
            HasOfficialPhysicsSpec = _nodes.Count > 0;
        }
        if (!HasOfficialPhysicsSpec)
        {
            if (sourceAssets.Prepared)
                throw new InvalidOperationException("Prepared physics is missing or has no matching bones.");
            _colliders.Clear();
            InitializeFromFallbackRules(allTransforms);
        }
    }

    private static FuXuanPhysicsSpec LoadPhysicsSpec(TextAsset supplied)
    {
        TextAsset jsonAsset = supplied ? supplied : Resources.Load<TextAsset>(PhysicsSpecResourceName);
#if UNITY_EDITOR
        if (jsonAsset == null)
            jsonAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Models/FuxuanOfficial/Resources/FuXuan_Physics.json");
#endif
        if (jsonAsset == null || string.IsNullOrEmpty(jsonAsset.text))
            return null;

        try
        {
            return JsonUtility.FromJson<FuXuanPhysicsSpec>(jsonAsset.text);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[FuXuanSpringBone] 物理规格解析失败，回退规则模式: {ex.Message}");
            return null;
        }
    }

    private void InitializeFromOfficialSpec(
        FuXuanPhysicsSpec spec,
        Transform[] allTransforms,
        Dictionary<string, Transform> byName)
    {
        if (spec.colliders != null)
        {
            foreach (ColliderSpec col in spec.colliders)
            {
                if (col == null || string.IsNullOrEmpty(col.bone) || col.p0 == null || col.p1 == null) continue;
                if (!byName.TryGetValue(col.bone, out Transform colBone) || colBone == null) continue;

                Vector3 worldP0 = _modelRoot.TransformPoint(new Vector3(col.p0.x, col.p0.y, col.p0.z));
                Vector3 worldP1 = _modelRoot.TransformPoint(new Vector3(col.p1.x, col.p1.y, col.p1.z));
                int groupIdx = Mathf.Clamp(col.group, 0, 15);
                _colliders.Add(new ColliderNode
                {
                    Bone = colBone,
                    GroupBit = 1 << groupIdx,
                    Radius = Mathf.Clamp(col.radius, 0.006f, 0.16f),
                    LocalP0 = colBone.InverseTransformPoint(worldP0),
                    LocalP1 = colBone.InverseTransformPoint(worldP1),
                    WorldP0 = worldP0,
                    WorldP1 = worldP1,
                    // The primary capsules provide a conservative body guard for the desktop
                    // solver, which doesn't simulate the PMX dynamic-to-dynamic contact pairs.
                    IsHead = col.name == col.bone && (col.bone == "頭" || col.bone == "首"),
                    IsBody = col.bone == "上半身" || col.bone == "上半身2" || col.bone == "M-上半身2"
                          || col.bone == "下半身" || col.bone == "M-下半身",
                    IsLeg = (sourceAssets.Prepared && (col.bone == "足D.L" || col.bone == "足D.R" ||
                            col.bone == "ひざD.L" || col.bone == "ひざD.R")) ||
                            col.name == "左足" || col.name == "右足" || col.name == "左ひざ" || col.name == "右ひざ",
                    IsUpperArm = col.bone == "腕.L" || col.bone == "腕.R",
                    IsLowerArm = col.bone == "ひじ.L" || col.bone == "ひじ.R" ||
                                 col.bone == "手首.L" || col.bone == "手首.R",
                });
            }
        }

        var specByBone = new Dictionary<string, DynamicBodySpec>(StringComparer.Ordinal);
        foreach (DynamicBodySpec b in spec.bodies)
        {
            if (b != null && !string.IsNullOrEmpty(b.bone) && !specByBone.ContainsKey(b.bone))
                specByBone[b.bone] = b;
        }
#if UNITY_EDITOR || FX_DAILY
        BindSleeveTrim(specByBone, byName);
#endif

        // 前序遍历保证父级先于子级求解，并能顺带绑定对应子骨骼坐标
        var depthByBone = new Dictionary<Transform, int>();
        var tipControllerByChildBone = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (Transform tr in allTransforms)
        {
            if (tr.parent == null || tr.name == "胸星盤1" || tr.name.StartsWith("_", StringComparison.Ordinal)) continue;
            if (!specByBone.TryGetValue(tr.name, out DynamicBodySpec bSpec)) continue;

            Transform child = (!string.IsNullOrEmpty(bSpec.childBone) && byName.TryGetValue(bSpec.childBone, out var cTr))
                ? cTr
                : FindPrimaryChild(tr);
            if (child == null) continue;

            float segLen = Vector3.Distance(tr.position, child.position);
            if (segLen < 0.004f) continue;

            GetCategoryTuning(bSpec.category, bSpec.linearDamping, bSpec.limitAngleDeg,
                out float stiff, out float drag, out float grav, out float maxAngle);

            // 胸前星盘/领后星盘紧贴胸领，避免强重力拉入胸口网格
            bool isChestBrooch = tr.name.StartsWith("胸星盤", StringComparison.Ordinal)
                              || tr.name.StartsWith("領後星盤", StringComparison.Ordinal);
            string effectiveCategory = isChestBrooch ? "brooch" : bSpec.category;
            if (isChestBrooch)
            {
                bool isBroochRoot = tr.name.EndsWith("1", StringComparison.Ordinal);
                stiff = isBroochRoot ? 0.90f : 0.58f;
                drag = 0.72f;
                grav = isBroochRoot ? 0.45f : 1.40f;
                maxAngle = isBroochRoot ? 4.0f : 8.0f;
            }

            int depth = depthByBone.TryGetValue(tr.parent, out int parentDepth) ? parentDepth + 1 : 0;
            depthByBone[tr] = depth;
            // 贴近真实 MMD Bullet 物理（官方 PMX springRot=0、质量 7~12）：
            // 根节保持发冠/肩袖立体廓形，中末梢逐级降低回弹刚度并放宽锥角，使发丝/飘带/裙摆在地球重力下垂坠有分量、不发飘
            if (effectiveCategory == "twintail" || effectiveCategory == "hair" || effectiveCategory == "ribbon"
                || effectiveCategory == "sleeve" || effectiveCategory == "skirt")
            {
                bool isCloth = effectiveCategory == "skirt" || effectiveCategory == "ribbon" || effectiveCategory == "sleeve";
                float maxCap = isCloth ? 23.0f : 24.0f;
                float depthScale = depth == 0 ? 0.85f : Mathf.Min(isCloth ? 1.60f : 1.70f, 1f + depth * (isCloth ? 0.06f : 0.065f));
                maxAngle = Mathf.Clamp(maxAngle * depthScale, 5.0f, maxCap);
                stiff /= 1f + depth * (isCloth ? 0.16f : 0.18f);
            }
            int nodeIdx = _nodes.Count;
            _nodes.Add(new ChainNode
            {
                Bone = tr,
                RestLocalRot = tr.localRotation,
                LocalAimAxis = tr.InverseTransformPoint(child.position).normalized,
                SegmentLength = segLen,
                CurTipWorld = child.position,
                Stiffness = stiff,
                Drag = drag,
                Gravity = grav,
                MaxAngleRadians = maxAngle * Mathf.Deg2Rad,
                MinAimDot = Mathf.Cos(maxAngle * Mathf.Deg2Rad),
                Radius = Mathf.Clamp(bSpec.radius, 0.006f, 0.055f),
                // PMX sets a bit to disable contact with that group.
                CollisionMask = ~bSpec.mask & 0xffff,
                FollowsAnimatedPose = IsAnimatedSleeveRoot(tr.name),
                ChainDepth = depth,
                ProjectsMidpoint = effectiveCategory == "skirt" || effectiveCategory == "hair" ||
                    effectiveCategory == "twintail" || effectiveCategory == "bangs",
                Category = effectiveCategory,
            });
            if (effectiveCategory == "skirt") _skirtSegments.Add(_nodes[nodeIdx]);
            if (!tipControllerByChildBone.ContainsKey(child.name))
                tipControllerByChildBone[child.name] = nodeIdx;
        }

        // 将 MMD 横向约束（裙横/外袖横 boneA<->boneB）映射到对应驱动其末端位置的父级 ChainNode
        FitRearPanels(byName);
        if (spec.crossLinks != null)
        {
            foreach (CrossLinkSpec link in spec.crossLinks)
            {
                if (link == null || link.restDist < 0.004f) continue;
                if (!tipControllerByChildBone.TryGetValue(link.boneA, out int nA)) continue;
                if (!tipControllerByChildBone.TryGetValue(link.boneB, out int nB)) continue;
                if (nA == nB) continue;

                // 强横向织物约束（裙横/外袖横），确保高速侧步与转体时燕尾裙与宽袖作为整片丝绸联动，不撕裂成锯齿条
                float strength = link.name.Contains("裙横") ? 0.78f : 0.68f;
                _nodes[nA].HasCrossLink = _nodes[nB].HasCrossLink = true;
                _crossConstraints.Add(new CrossConstraint
                {
                    NodeA = nA,
                    NodeB = nB,
                    Strength = strength,
                });
            }
        }
    }

    // The authored rear yoke wraps a contour missed by the coarse hip
    // capsules. Calibrate a unilateral stop for each fitted edge in pelvis
    // space. Allow slack and outward motion; leave the free hem unconstrained.
    private void FitRearPanels(Dictionary<string, Transform> byName)
    {
        if (!byName.TryGetValue("下半身", out var hip) ||
            !byName.TryGetValue("裙_0_0", out var front) ||
            !byName.TryGetValue("裙_0_10", out var rear)) return;
        Vector3 normal = (rear.position - front.position).normalized;
        if (normal.sqrMagnitude < .9f) return;
        foreach (var node in _skirtSegments)
        {
            if (!node.Bone.IsChildOf(hip)) continue;
            var key = node.Bone.name.Split('_');
            if (key.Length != 3 || key[0] != "裙" || !int.TryParse(key[2], out int panel) ||
                node.ChainDepth >= FuXuanProceduralMotion.FittedSkirtRows(panel)) continue;
            var tip = node.Bone.position + node.Bone.TransformDirection(node.LocalAimAxis) * node.SegmentLength;
            node.Pelvis = hip;
            node.RearNormal = hip.InverseTransformDirection(normal);
            node.RearRestTip = hip.InverseTransformPoint(tip);
        }
    }

    private static Vector3 KeepOutsidePelvis(ChainNode node, Vector3 anchor, Vector3 direction)
    {
        Vector3 normal = node.Pelvis.TransformDirection(node.RearNormal);
        Vector3 rest = node.Pelvis.TransformPoint(node.RearRestTip);
        float limit = Vector3.Dot(rest - anchor, normal) / node.SegmentLength - .12f;
        float actual = Vector3.Dot(direction, normal);
        if (actual >= limit) return direction;
        if (limit >= 1f) return normal;
        Vector3 tangent = direction - actual * normal;
        if (tangent.sqrMagnitude < 1e-8f)
            tangent = Vector3.ProjectOnPlane(rest - anchor, normal);
        if (tangent.sqrMagnitude < 1e-8f) return normal;
        return tangent.normalized * Mathf.Sqrt(1f - limit * limit) + normal * limit;
    }

    private void InitializeFromFallbackRules(Transform[] allTransforms)
    {
        var depthByBone = new Dictionary<Transform, int>();
        foreach (Transform tr in allTransforms)
        {
            if (tr.parent == null || tr.childCount == 0 || tr.name == "胸星盤1" ||
                tr.name.StartsWith("_", StringComparison.Ordinal)) continue;
            if (!TryMatchFallbackRule(tr.name, out string category, out float stiff, out float drag, out float grav, out float maxAngle))
                continue;

            Transform child = FindPrimaryChild(tr);
            if (child == null) continue;
            float segLen = Vector3.Distance(tr.position, child.position);
            if (segLen < 0.004f) continue;

            int depth = depthByBone.TryGetValue(tr.parent, out int parentDepth) ? parentDepth + 1 : 0;
            depthByBone[tr] = depth;
            if (category == "twintail" || category == "ribbon" || category == "sleeve")
                maxAngle /= 1f + depth * 0.12f;
            _nodes.Add(new ChainNode
            {
                Bone = tr,
                RestLocalRot = tr.localRotation,
                LocalAimAxis = tr.InverseTransformPoint(child.position).normalized,
                SegmentLength = segLen,
                CurTipWorld = child.position,
                Stiffness = stiff,
                Drag = drag,
                Gravity = grav,
                MaxAngleRadians = maxAngle * Mathf.Deg2Rad,
                MinAimDot = Mathf.Cos(maxAngle * Mathf.Deg2Rad),
                Radius = 0.014f,
                CollisionMask = 0,
                FollowsAnimatedPose = IsAnimatedSleeveRoot(tr.name),
                Category = category,
            });
        }
    }

    private static bool IsAnimatedSleeveRoot(string name)
    {
        return name == "袖飄帶_0_1.L" || name == "袖飄帶_0_1.R" || name == "袖_0_1.L" || name == "袖_0_1.R";
    }

    private void UpdateColliderEndpoints()
    {
        foreach (ColliderNode col in _colliders)
        {
            col.WorldP0 = col.Bone.TransformPoint(col.LocalP0);
            col.WorldP1 = col.Bone.TransformPoint(col.LocalP1);
            col.PrepareSegment();
        }
    }

    private void InitializeDressedPose()
    {
        UpdateColliderEndpoints();
        var contacts = new List<ColliderContact>();
        foreach (ChainNode node in _nodes)
        {
            node.AnchorWorld = node.Bone.position;
            node.VelocityWorld = Vector3.zero;
            node.CurTipWorld = node.AnchorWorld + node.Bone.TransformDirection(node.LocalAimAxis) * node.SegmentLength;
            contacts.Clear();
            if (!node.FollowsAnimatedPose)
            {
                foreach (ColliderNode col in _colliders)
                {
                    bool authored = (node.CollisionMask & col.GroupBit) != 0;
                    bool sleeveSurface = node.Category == "sleeve" && (col.IsBody || col.IsLowerArm || col.IsLeg);
                    if (!authored && !sleeveSurface && !NeedsBodyGuard(node.Category, col)) continue;

                    // A sleeve segment has an authored cross section. Separate the
                    // surfaces of both shapes, constrained by the dressed clearance below.
                    float radius = sleeveSurface
                        ? col.Radius + node.Radius
                        : authored
                        ? col.Radius + node.Radius * (node.Category == "skirt" ? 0.65f : 0.35f)
                        : (node.Category == "twintail" && (col.IsBody || col.IsUpperArm || col.IsLeg)
                            ? col.Radius + node.Radius * 0.45f
                            : col.Radius * (node.Category == "skirt" && col.IsLeg ? 1.02f : (node.Category == "skirt" ? 0.94f : 0.82f)));
                    float midpointRadius = 0f;
                    if (node.ProjectsMidpoint)
                    {
                        Vector3 midpoint = (node.AnchorWorld + node.CurTipWorld) * .5f;
                        midpointRadius = Mathf.Min(radius, DistancePointToSegment(midpoint, col.WorldP0, col.WorldP1) * .97f);
                    }
                    float clearance = DistancePointToSegment(node.CurTipWorld, col.WorldP0, col.WorldP1);
                    // Calibrate after the arms lower, preserving intentional overlaps in the dressed pose.
                    radius = Mathf.Min(radius, clearance * .97f);
                    if (radius > .001f || midpointRadius > .001f)
                        contacts.Add(new ColliderContact { Collider = col, Radius = radius, MidpointRadius = midpointRadius });
                }
            }
            node.Contacts = contacts.ToArray();
        }

        for (int i = 0; i < _crossConstraints.Count; i++)
        {
            CrossConstraint link = _crossConstraints[i];
            link.RestDistance = Vector3.Distance(_nodes[link.NodeA].CurTipWorld, _nodes[link.NodeB].CurTipWorld);
            _crossConstraints[i] = link;
        }

        // Sleeve separation reads the moving skirt. Visit those independent
        // panel chains first, retaining parent order and the original link indices.
        _projectionOrder.Clear();
        if (_skirtSegments.Count == 0)
            _projectionOrder.AddRange(_nodes);
        else
        {
            _projectionOrder.AddRange(_skirtSegments);
            foreach (var node in _nodes)
                if (node.Category != "skirt") _projectionOrder.Add(node);
        }
        CalibrateChestBackGuard();
    }

    private void CalibrateChestBackGuard()
    {
        _hasChestBackGuard = false;
        if (_chestGuardBone == null || _modelRoot == null) return;
        Vector3 up = _modelRoot.up;
        Vector3 accum = Vector3.zero;
        int samples = 0;
        foreach (ChainNode node in _nodes)
        {
            if (node.Category != "twintail" || node.ChainDepth < 2) continue;
            Vector3 horiz = Vector3.ProjectOnPlane(node.CurTipWorld - _chestGuardBone.position, up);
            if (horiz.sqrMagnitude > 1e-6f)
            {
                accum += horiz.normalized;
                samples++;
            }
        }
        if (samples > 0 && accum.sqrMagnitude > 1e-6f)
        {
            _chestLocalBack = _chestGuardBone.InverseTransformDirection(accum.normalized).normalized;
            _hasChestBackGuard = true;
        }
    }

    private static bool NeedsBodyGuard(string category, ColliderNode collider)
    {
        switch (category)
        {
            case "bangs": return collider.IsHead;
            case "hair": return collider.IsHead || collider.IsBody || collider.IsUpperArm;
            case "twintail": return collider.IsHead || collider.IsBody || collider.IsUpperArm || collider.IsLeg;
            case "skirt": return collider.IsLeg;
            case "ribbon":
            case "sleeve":
            case "outer_sleeve": return collider.IsBody;
            default: return false;
        }
    }

    public void AddExternalImpulse(Vector3 velocityChange)
    {
        _externalScreenImpulse += velocityChange * inertiaScale;
    }

    private void OnDisable()
    {
#if UNITY_EDITOR || FX_DAILY
        CloseSleeves();
#endif
        if (!_warmedUp) return;
        foreach (ChainNode node in _nodes)
        {
            if (!node.FollowsAnimatedPose && node.Bone != null)
                node.Bone.localRotation = node.RestLocalRot;
        }
        _warmedUp = false;
        _externalScreenImpulse = Vector3.zero;
    }

    private void LateUpdate()
    {
        Step(Time.deltaTime);
    }

    // A model spawned in midair has no previous inertial frame. Follow the
    // moving attachment through first support and the screen filter's decay.
    // Bound both phases so a drag or continuous input cannot latch this mode.
    private bool WarmStartingTwintails(float dt, Vector3 impulse)
    {
        if (_tailInput == TailInput.Live) return false;
        _tailWarmupTime += dt;
        if (_tailInput == TailInput.LoadingInAir)
        {
            if (IsGrounded)
            {
                _tailInput = TailInput.Landing;
                _tailWarmupTime = 0f;
            }
            else if (_tailWarmupTime >= 4f)
                _tailInput = TailInput.Live;
        }
        else if (!IsGrounded || IsWalking || impulse.sqrMagnitude < 1e-6f || _tailWarmupTime >= .5f)
            _tailInput = TailInput.Live;
        return _tailInput != TailInput.Live;
    }

    public void Step(float rawDt)
    {
        if (_modelRoot == null || _nodes.Count == 0 || rawDt <= 0.0001f) return;

        if (!_warmedUp)
        {
            InitializeDressedPose();
            _tailInput = IsGrounded ? TailInput.Live : TailInput.LoadingInAir;
            _tailWarmupTime = 0f;
            _warmedUp = true;
            _externalScreenImpulse = Vector3.zero;
#if UNITY_EDITOR || FX_DAILY
            InitializeDrape();
#endif
            return;
        }

        float dt = Mathf.Min(rawDt, 0.05f);
        _walkWeight = Mathf.MoveTowards(_walkWeight, IsWalking ? 1f : 0f, dt * (IsWalking ? 5f : 2.7f));
        _seatTransferWeight = Mathf.MoveTowards(_seatTransferWeight, TransfersSeatSupport ? 1f : 0f,
            dt * (TransfersSeatSupport ? 7.5f : 2f));
        float yaw = _modelRoot.eulerAngles.y;
#if UNITY_EDITOR || FX_DAILY
        if (_drape) PrepareDrape(dt, yaw);
        _leftPalm?.Read(); _rightPalm?.Read();
        var sleeveLimit = _solveSleeves ? new M19SleeveMath.BendLimit(rawDt) : default;
#endif
        _turnWeight = TurnTuning == null ? 0 : Mathf.InverseLerp(TurnTuning.fastTurnStart, TurnTuning.fastTurnFull,
            Mathf.Abs(Mathf.DeltaAngle(_previousTurnYaw, yaw)) / rawDt);
        _previousTurnYaw = yaw;
        _windClock += dt * 1.45f;
        float imported = Mathf.Clamp01(ImportedMotionWeight);
        bool useRichAnimePhysics = HasOfficialPhysicsSpec;
        float follow = useRichAnimePhysics ? Mathf.Lerp(1f, 0.88f, imported) : Mathf.Lerp(1f, 0.36f, imported);
        float maxAimScale = useRichAnimePhysics ? Mathf.Lerp(1f, 1.12f, imported) : Mathf.Lerp(1f, 0.48f, imported);
        float breezeWave = Mathf.Sin(_windClock) + 0.35f * Mathf.Sin(_windClock * 2.15f + 0.8f);
        float breezeScale = useRichAnimePhysics ? (1f - 0.82f * imported) : 1f;
        Vector3 breeze = WorldBreeze.HasValue
            ? Vector3.ClampMagnitude(WorldBreeze.Value, 1f) * (windStrength * follow * breezeScale)
            : _modelRoot.right * (breezeWave * windStrength * follow * breezeScale);
        Vector3 impulse = Vector3.ClampMagnitude(_externalScreenImpulse, 0.65f) * follow;
        bool warmStartingTails = WarmStartingTwintails(dt, impulse);
        _externalScreenImpulse = Vector3.zero;

        // Keep integration near 120 Hz at lower frame rates, with a bounded catch-up cost.
        int steps = Mathf.Max(Mathf.Clamp(substeps, 1, 3), Mathf.CeilToInt(dt * 120f - 0.001f));
        int iterations = Mathf.Clamp(solverIterations, 1, 4);
        float h = dt / steps;
        float floor = IsGrounded ? GroundHeight + 0.005f : float.NegativeInfinity;
        UpdateColliderEndpoints();
        collar?.Read(dt);

        for (int step = 0; step < steps; step++)
        {
            foreach (ChainNode node in _nodes)
            {
                Transform bone = node.Bone;
                Vector3 anchor = bone.position;
                if (node.FollowsAnimatedPose)
                {
                    node.AnchorWorld = anchor;
                    node.CurTipWorld = anchor + bone.TransformDirection(node.LocalAimAxis) * node.SegmentLength;
                    continue;
                }

                bool isFlowingCloth = node.Category == "skirt" || node.Category == "ribbon"
                                   || node.Category == "sleeve" || node.Category == "outer_sleeve";
                if (step == 0)
                {
                    node.FrameParent = bone.parent;
                    node.FrameDrape = useRichAnimePhysics
                        ? GravityDrape(node.Category, imported, _walkWeight, node.ChainDepth, _seatTransferWeight) : -1f;
                    float aim = node.MaxAngleRadians * maxAimScale;
                    float speed = useRichAnimePhysics
                        ? (isFlowingCloth ? Mathf.Lerp(11f, 13f, imported) : Mathf.Lerp(9.5f, 11.5f, imported))
                        : Mathf.Lerp(9f, 5f, imported);
                    if (TuneTail(node))
                    {
                        aim = Mathf.Lerp(aim, Mathf.Min(aim, TurnTuning.tailMaxSwing * Mathf.Deg2Rad), _turnWeight);
                        speed = Mathf.Lerp(speed, Mathf.Min(speed, TurnTuning.tailAngularSpeed), _turnWeight);
                    }
                    node.FrameAim = aim;
                    node.FrameDot = (imported > 0f || useRichAnimePhysics) ? Mathf.Cos(aim) : node.MinAimDot;
                    node.FrameSpeed = node.SegmentLength * speed;
                }
                Vector3 rawRestDirection = node.FrameParent.rotation * node.RestLocalRot * node.LocalAimAxis;
                Vector3 restDirection = DrapeDirection(rawRestDirection, node.FrameDrape);
                Vector3 restTip = anchor + restDirection * node.SegmentLength;
#if UNITY_EDITOR || FX_DAILY
                if (_drape && node.Material != null)
                    restTip = anchor + DrapeAxis(node, restDirection) * node.SegmentLength;
#endif
                Vector3 anchorDelta = anchor - node.AnchorWorld;
#if UNITY_EDITOR || FX_DAILY
                Vector3 previousRod = node.CurTipWorld - node.AnchorWorld;
#endif
                node.AnchorWorld = anchor;
                bool followAnchor = warmStartingTails && node.Category == "twintail";
                if (anchorDelta.sqrMagnitude > 0.04f)
                {
                    node.CurTipWorld = restTip;
                    node.VelocityWorld = Vector3.zero;
                }
                else if (followAnchor)
                    node.CurTipWorld += anchorDelta;
                else
                {
                    // 发丝稳重弹跳，裙摆/宽袖/飘带保留整片流畅离心滞后（收束过激横向飞甩，兼顾动感与织物连续性）
                    float lagRatio;
                    float inertiaWeight;
                    if (!useRichAnimePhysics)
                    {
                        lagRatio = 0.09f;
                        inertiaWeight = inertiaScale * follow;
                    }
                    else if (isFlowingCloth)
                    {
                        lagRatio = node.Category == "ribbon" ? 0.28f : (node.Category == "skirt" ? 0.28f : 0.23f);
                        inertiaWeight = Mathf.Lerp(0.66f, 0.75f, imported);
                        inertiaWeight *= Mathf.Lerp(1f, .56f, _seatTransferWeight * (1f - imported));
                    }
                    else if (node.Category == "ornament")
                    {
                        lagRatio = 0.30f;
                        inertiaWeight = 0.80f;
                    }
                    else if (node.Category == "bangs" || node.Category == "brooch")
                    {
                        lagRatio = 0.06f;
                        inertiaWeight = 0.32f;
                    }
                    else
                    {
                        lagRatio = 0.22f;
                        inertiaWeight = Mathf.Lerp(0.56f, 0.66f, imported);
                    }
                    Vector3 lag = Vector3.ClampMagnitude(anchorDelta * inertiaWeight, node.SegmentLength * lagRatio);
#if UNITY_EDITOR || FX_DAILY
                    if (_drape && node.Material != null)
                        lag = RelativeLag(node, previousRod, lag, step);
#endif
                    node.CurTipWorld += anchorDelta - lag;
                }

                float lengthResponse = Mathf.Min(1f, node.SegmentLength / 0.09f);
                if (step == 0 && !followAnchor)
                    node.VelocityWorld += impulse * lengthResponse;

                if (step == 0 && useRichAnimePhysics)
                {
                    // 布料采用连贯柔顺丝绸阻尼（~9.5–12/s），移除上扬浮力，避免 06–10s 急停/侧步时裙片撕裂或袖摆横翘
                    float dampRate = isFlowingCloth
                        ? (5.6f + 8.5f * node.Drag + 1.8f * imported)
                        : (node.Category == "ornament" ? (4.8f + 7.5f * node.Drag) : (7.8f + 9.2f * node.Drag + 2.2f * imported));
                    if (TuneTail(node)) dampRate += TurnTuning.tailDrag * _turnWeight;
                    node.FrameDamping = Mathf.Exp(-dampRate * h);
                    float stiffScale = isFlowingCloth
                        ? Mathf.Lerp(1f, 0.62f, imported)
                        : (node.Category == "twintail" ? Mathf.Lerp(1f, 0.65f, imported) : 1f);
                    bool longHair = node.Category == "hair" || node.Category == "twintail";
                    float gravityScale = isFlowingCloth || longHair
                        ? Mathf.Lerp(.04f + .13f * _walkWeight, 1.45f, imported) : 1f;
#if UNITY_EDITOR || FX_DAILY
                    // The loose streamers can otherwise inherit a raised
                    // arm's cone long after the wide panel has fallen. Keep
                    // the attachment and the collar at the authored stiffness.
                    if (_drape && node.Category=="ribbon" && node.ChainDepth>0)
                        gravityScale = Mathf.Max(gravityScale,Mathf.SmoothStep(.10f,.28f,node.ChainDepth/6f));
#endif
                    node.FrameStiffness = node.Stiffness * stiffScale * 78f;
                    node.FrameGravity = node.Gravity * gravityScale;
                }
                else if (step == 0)
                {
                    node.FrameDamping = Mathf.Exp(-(8f + 12f * node.Drag + 16f * imported) * h);
                    node.FrameStiffness = node.Stiffness * 185f;
                    node.FrameGravity = node.Gravity * 3.0f;
                }
                Vector3 restoring = (restTip - node.CurTipWorld) * node.FrameStiffness;
                Vector3 force = useRichAnimePhysics
                    ? restoring + Vector3.down * node.FrameGravity + breeze * lengthResponse
                    : restoring + (Vector3.down * node.FrameGravity + breeze) * lengthResponse;
                node.VelocityWorld = node.VelocityWorld * node.FrameDamping + force * h;
                node.CurTipWorld += node.VelocityWorld * h;
            }

            for (int iteration = 0; iteration < iterations; iteration++)
            {
                // 双遍横向织物投影，保证裙摆与外袖在快速步态下维持整片丝绸连贯轮廓
                for (int cPass = 0; cPass < 2; cPass++)
                {
                    foreach (CrossConstraint link in _crossConstraints)
                    {
                        ChainNode a = _nodes[link.NodeA];
                        ChainNode b = _nodes[link.NodeB];
                        Vector3 delta = b.CurTipWorld - a.CurTipWorld;
                        float distance = delta.magnitude;
                        if (distance < 1e-5f || link.RestDistance < 1e-5f) continue;
                        Vector3 correction = delta * ((distance - link.RestDistance) / distance * link.Strength);
                        if (!a.FollowsAnimatedPose) a.CurTipWorld += correction * (b.FollowsAnimatedPose ? 1f : 0.5f);
                        if (!b.FollowsAnimatedPose) b.CurTipWorld -= correction * (a.FollowsAnimatedPose ? 1f : 0.5f);
                    }
                }

                // All skirt strands project before the first sleeve. Cache
                // their extents only until the next cross-link pass.
                bool skirtReady = false;
                // Apply each parent's constrained rotation before projecting its children.
#if UNITY_EDITOR || FX_DAILY
                bool trimReady = false;
#endif
                foreach (ChainNode node in _projectionOrder)
                {
                    Transform bone = node.Bone;
                    Vector3 anchor = bone.position;
                    Vector3 shift = anchor - node.AnchorWorld;
                    node.AnchorWorld = anchor;
                    if (node.FollowsAnimatedPose)
                    {
                        node.CurTipWorld = anchor + bone.TransformDirection(node.LocalAimAxis) * node.SegmentLength;
                        continue;
                    }

                    Vector3 tip = node.CurTipWorld + (node.HasCrossLink ? shift * LinkedParentShare : shift);
                    if (!node.ProjectsMidpoint)
                        foreach (ColliderContact contact in node.Contacts)
                            tip = PushPointOutOfCollider(tip, contact.Collider, contact.Radius);
                    tip.y = Mathf.Max(tip.y, floor);

                    Quaternion parentRotation = node.FrameParent.rotation;
                    Quaternion restRotation = parentRotation * node.RestLocalRot;
                    Vector3 rawRestDirection = restRotation * node.LocalAimAxis;
                    Vector3 coneCenter = DrapeDirection(rawRestDirection, node.FrameDrape);
#if UNITY_EDITOR || FX_DAILY
                    if (_drape && node.Material != null) coneCenter = DrapeAxis(node, coneCenter);
#endif
                    Vector3 direction = tip - anchor;
                    direction = direction.sqrMagnitude > 1e-9f ? direction.normalized : coneCenter;
                    float maxAim = node.FrameAim;
                    float minDot = node.FrameDot;
                    if (Vector3.Dot(coneCenter, direction) < minDot)
                        direction = Vector3.RotateTowards(coneCenter, direction, maxAim, 0f);

                    if (node.Category == "sleeve")
                    {
                        if (!skirtReady) { PrepareSkirtRanges(); skirtReady = true; }
                        Vector3 offset = direction * node.SegmentLength;
                        Vector3 delta = SeparateFromSkirt(anchor + offset, node.Radius);
                        if (delta.sqrMagnitude > 0f && (offset + delta).sqrMagnitude > 1e-9f)
                        {
                            direction = (offset + delta).normalized;
                            if (Vector3.Dot(coneCenter, direction) < minDot)
                                direction = Vector3.RotateTowards(coneCenter, direction, maxAim, 0f);
                        }

                        // A skirt correction or the rest cone can push the cuff back
                        // through the arm. Only let a remaining contact bend this
                        // segment further, by at most one local joint excursion.
                        Vector3 separated = direction;
                        foreach (ColliderContact contact in node.Contacts)
                            separated = ProjectChainContact(anchor, separated, node.SegmentLength, contact, contact.Radius);
                        if (!direction.Equals(separated))
                            direction = Vector3.RotateTowards(direction, separated, maxAim, 0f);
                    }

#if UNITY_EDITOR || FX_DAILY
                    if ((_leftPalm!=null || _rightPalm!=null) && node.Category=="skirt")
                        direction=PressSkirt(node,anchor,direction,coneCenter,maxAim);
#endif
                    if (node.ProjectsMidpoint)
                    {
                        foreach (ColliderContact contact in node.Contacts)
                        {
                            direction = ProjectChainContact(anchor, direction, node.SegmentLength * .5f, contact, contact.MidpointRadius);
                            direction = ProjectChainContact(anchor, direction, node.SegmentLength, contact, contact.Radius);
                        }
                    }
#if UNITY_EDITOR || FX_DAILY
                    if (_solveSleeves && node.Hanging != null)
                    {
                        var trim = node.Hanging;
                        direction = ClearHangingTrim(trim, anchor, AimRotation(rawRestDirection, direction) * restRotation,
                            direction, coneCenter, maxAim);
                        direction = sleeveLimit.Project(parentRotation * trim.Last, direction, parentRotation * trim.Swing);
                    }
                    if (_solveSleeves && node.Panel != null)
                    {
                        if (!trimReady) { UpdateSleeveTrim(); trimReady = true; }
                        direction = SeparateSleeve(node, anchor, direction, coneCenter, maxAim);
                        var panel = node.Panel;
                        direction = sleeveLimit.Project(parentRotation * panel.Aim, direction, parentRotation * panel.Sweep);
                    }
#endif
                    if (node.AtCollar)
                        direction = collar.Project(node, anchor, direction, coneCenter);
                    if (node.Pelvis != null)
                        direction = KeepOutsidePelvis(node, anchor, direction);
                    if (_hasChestBackGuard && _chestGuardBone != null && node.Category == "twintail")
                    {
                        direction = ProjectTwintailBehindChest(anchor, direction, node.SegmentLength);
                    }
                    if (M0SkirtGuard && node.Category == "skirt")
                    {
                        if (direction.y > 0f)
                        {
                            Vector3 horizontal = Vector3.ProjectOnPlane(direction, Vector3.up);
                            direction = horizontal.sqrMagnitude > 1e-8f ? horizontal.normalized : Vector3.down;
                        }
                    }
                    node.CurTipWorld = anchor + direction * node.SegmentLength;
                    bone.rotation = AimRotation(rawRestDirection, direction) * restRotation;
                }
            }

            foreach (ChainNode node in _nodes)
            {
                if (!node.FollowsAnimatedPose)
                {
                    // Position projection enforces length, fabric links and non-penetration.
                    // Turning its displacement into velocity injects an extra impulse every
                    // substep. Keep the integrated velocity tangent to the corrected rod.
                    Vector3 rod = node.CurTipWorld - node.AnchorWorld;
                    Vector3 swing = Vector3.ProjectOnPlane(node.VelocityWorld, rod);
                    node.VelocityWorld = Vector3.ClampMagnitude(swing, node.FrameSpeed);
                }
            }
        }
        ReportM0Cloth();
#if UNITY_EDITOR || FX_DAILY
        if (_sleevePanels.Count > 0) ObserveSleeveMotion(rawDt);
#endif
    }

    // Both axes are unit vectors. Preserve small swings near parallel instead
    // of rounding them to identity at each joint down a long chain.
    private static Quaternion AimRotation(Vector3 from, Vector3 to)
    {
        float w = 1f + Vector3.Dot(from, to);
        if (w < .0001f) return Quaternion.FromToRotation(from, to);
        Vector3 axis = Vector3.Cross(from, to);
        return new Quaternion(axis.x, axis.y, axis.z, w).normalized;
    }

    private void ReportM0Cloth()
    {
        if (!M0SkirtGuard || M0ClothMeasurement == null)
            return;
        float maxUp = -1f;
        float maxLegPenetration = 0f;
        int legPairs = 0;
        foreach (ChainNode node in _nodes)
        {
            if (node.Category != "skirt" || node.FollowsAnimatedPose) continue;
            Vector3 anchor = node.Bone.position;
            Vector3 tip = node.CurTipWorld;
            maxUp = Mathf.Max(maxUp, (tip - anchor).normalized.y);
            foreach (ColliderContact contact in node.Contacts)
            {
                if (!contact.Collider.IsLeg) continue;
                legPairs++;
                maxLegPenetration = Mathf.Max(maxLegPenetration,
                    Vector3.Distance(tip, PushPointOutOfSegment(tip, contact.Collider.WorldP0, contact.Collider.WorldP1, contact.Radius)));
            }
        }
        M0ClothMeasurement(new Newtonsoft.Json.Linq.JObject { ["time"] = Time.realtimeSinceStartupAsDouble,
            ["maxSkirtUpDot"] = maxUp, ["legPairs"] = legPairs, ["maxLegTipPenetrationM"] = maxLegPenetration }
            .ToString(Newtonsoft.Json.Formatting.None));
    }

    private static float GravityDrape(string category, float imported, float walkWeight,
        int depth, float seatTransfer)
    {
        float depthFactor = Mathf.Clamp01(depth / 4.5f);
        float drape;
        switch (category)
        {
            case "ribbon":
                drape = Mathf.Lerp(Mathf.Lerp(0.00f, 0.62f, imported), Mathf.Lerp(0.04f, 0.82f, imported), depthFactor);
                break;
            case "sleeve":
                drape = Mathf.Lerp(Mathf.Lerp(0.00f, 0.54f, imported), Mathf.Lerp(0.04f, 0.76f, imported), depthFactor);
                break;
            case "twintail":
                drape = Mathf.Lerp(Mathf.Lerp(0.00f, 0.44f, imported), Mathf.Lerp(0.03f, 0.84f, imported), depthFactor);
                break;
            case "hair":
                drape = Mathf.Lerp(Mathf.Lerp(0.02f, 0.34f, imported), Mathf.Lerp(0.08f, 0.74f, imported), depthFactor);
                break;
            case "skirt":
                drape = Mathf.Lerp(Mathf.Lerp(0.00f, 0.14f, imported), Mathf.Lerp(0.03f, 0.34f, imported), depthFactor);
                break;
            case "ornament":
                drape = Mathf.Lerp(0.32f, 0.72f, depthFactor);
                break;
            case "outer_sleeve":
                drape = Mathf.Lerp(0.04f, 0.28f, imported);
                break;
            default:
                return -1f;
        }
        float walkDrape = category == "ribbon" || category == "outer_sleeve" || category == "sleeve"
            ? 0.11f : (category == "twintail" || category == "hair" ? 0.07f : 0f);
        drape += walkDrape * walkWeight * (1f - imported) * depthFactor;
        if (category == "ribbon" || category == "outer_sleeve" || category == "sleeve")
            drape += .24f * seatTransfer * (1f - imported) * depthFactor;
        return drape;
    }

    private static Vector3 DrapeDirection(Vector3 axis, float drape) =>
        drape < 0f ? axis : Vector3.Slerp(axis, Vector3.down, drape).normalized;

    private Vector3 ProjectTwintailBehindChest(Vector3 anchor, Vector3 direction, float length)
    {
        Vector3 up = _modelRoot.up;
        Vector3 chestBack = Vector3.ProjectOnPlane(_chestGuardBone.TransformDirection(_chestLocalBack), up);
        if (chestBack.sqrMagnitude < 1e-6f) return direction;
        chestBack.Normalize();

        Vector3 tip = anchor + direction * length;
        Vector3 fromChest = tip - _chestGuardBone.position;
        float vertical = Vector3.Dot(fromChest, up);
        float backCoord = Vector3.Dot(fromChest, chestBack);
        Vector3 lateral = fromChest - chestBack * backCoord - up * vertical;
        float lateralDist = lateral.magnitude;
        const float torsoHalfSpan = 0.17f;
        float edge = Mathf.Max(lateralDist - torsoHalfSpan, Mathf.Max(vertical - .24f, -.58f - vertical));
        float minBackClearance = Mathf.Lerp(.055f, .025f, lateralDist / torsoHalfSpan);
        // At the edges of the torso a hard on/off test can displace the
        // hair by an entire link. Keep full protection over the chest and
        // release continuously over one link outside that footprint.
        if (backCoord >= minBackClearance || edge >= length || length <= 0f) return direction;
        float push = (minBackClearance - backCoord) * Mathf.SmoothStep(1f, 0f, edge / length);
        Vector3 corrected = (tip + chestBack * push) - anchor;
        return corrected.sqrMagnitude > 1e-9f ? corrected.normalized : direction;
    }

    private static Vector3 ProjectChainContact(Vector3 anchor, Vector3 direction, float length, ColliderContact contact, float radius)
    {
        if (radius <= 0.001f) return direction;
        Vector3 point = anchor + direction * length;
        Vector3 pushed = PushPointOutOfCollider(point, contact.Collider, radius);
        // Keep an exact miss as a no-op instead of re-normalizing for every collider.
        if (pushed.Equals(point)) return direction;
        Vector3 corrected = pushed - anchor;
        return corrected.sqrMagnitude > 1e-9f ? corrected.normalized : direction;
    }

    private void PrepareSkirtRanges()
    {
        if (_panelRanges.Length != _skirtSegments.Count)
            _panelRanges = new PanelRange[_skirtSegments.Count];
        for (int i = 0; i < _panelRanges.Length; i++)
        {
            ChainNode panel = _skirtSegments[i];
            Vector3 a = panel.AnchorWorld, b = panel.CurTipWorld;
            _panelRanges[i] = new PanelRange
            {
                LowY = Mathf.Min(a.y, b.y), HighY = Mathf.Max(a.y, b.y),
                LowX = Mathf.Min(a.x, b.x), HighX = Mathf.Max(a.x, b.x),
                Radius = panel.Radius
            };
        }
    }

    // A stand-alone query has no projection pass to prepare its ranges.
    private Vector3 SkirtSeparation(Vector3 tip, float radius)
    {
        PrepareSkirtRanges();
        return SeparateFromSkirt(tip, radius);
    }

    // Adjacent skirt capsules overlap. Blend the active contacts by squared
    // penetration so neighboring panels cannot toggle the correction direction
    // on a tie. Duplicating an isolated capsule does not double the push.
    private Vector3 SeparateFromSkirt(Vector3 tip, float radius)
    {
        Vector3 offsets = Vector3.zero;
        float total = 0f;
        for (int i = 0; i < _panelRanges.Length; i++)
        {
            // Thin fabric panels have width along the garment. Keep each centre
            // outside the other's envelope without stacking both as solid rods.
            ref PanelRange range = ref _panelRanges[i];
            float clearance = Mathf.Max(radius, range.Radius);
            if (tip.y < range.LowY - clearance || tip.y > range.HighY + clearance ||
                tip.x < range.LowX - clearance || tip.x > range.HighX + clearance) continue;
            var panel = _skirtSegments[i];
            Vector3 delta = PushPointOutOfSegment(tip, panel.AnchorWorld, panel.CurTipWorld, clearance) - tip;
            float sq = delta.sqrMagnitude;
            offsets += delta * sq;
            total += sq;
        }
        return total > 0f ? offsets / total : Vector3.zero;
    }

    private static Vector3 PushPointOutOfCollider(Vector3 p, ColliderNode c, float radius)
    {
        // Any one coordinate separated by at least the radius proves a miss.
        // Compare differences, not expanded world coordinates, to avoid losing
        // precision at an offset stage origin. Keep the exact projection order.
        if (p.y - c.Max.y >= radius || c.Min.y - p.y >= radius ||
            p.x - c.Max.x >= radius || c.Min.x - p.x >= radius ||
            p.z - c.Max.z >= radius || c.Min.z - p.z >= radius) return p;
        return ProjectPoint(p, c.WorldP0, c.Axis, c.LengthSquared, radius);
    }

    private static Vector3 PushPointOutOfSegment(Vector3 p, Vector3 a, Vector3 b, float radius)
    {
        Vector3 ab = b - a;
        float lenSq = Vector3.Dot(ab, ab);
        return ProjectPoint(p, a, ab, lenSq, radius);
    }

    private static Vector3 ProjectPoint(Vector3 p, Vector3 a, Vector3 ab, float lenSq, float radius)
    {
        float t = lenSq > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq) : 0f;
        Vector3 closest = a + ab * t;
        Vector3 diff = p - closest;
        float distSq = Vector3.Dot(diff, diff);
        if (distSq < radius * radius)
        {
            float dist = Mathf.Sqrt(distSq);
            Vector3 normal = dist > 1e-5f ? (diff / dist) : Vector3.up;
            return closest + normal * radius;
        }
        return p;
    }

    private static float DistancePointToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float lenSq = Vector3.Dot(ab, ab);
        float t = lenSq > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }

    private static void GetCategoryTuning(
        string category,
        float pmxLinearDamping,
        float pmxLimitDeg,
        out float stiffness,
        out float drag,
        out float gravity,
        out float maxAngleDeg)
    {
        float dampScale = Mathf.Clamp(0.40f + pmxLinearDamping * 0.16f, 0.42f, 0.62f);
        switch (category)
        {
            case "ribbon":
                // 14 节仙女飘带：连贯丝绸质感，柔顺拖尾且不横甩翘直
                stiffness = 0.14f;
                drag = 0.52f;
                gravity = 7.2f;
                maxAngleDeg = 13.5f;
                break;

            case "sleeve":
                // 宽袖垂摆：自然随动与丝绸分量并重，放臂急停不翘直不折弯
                stiffness = 0.20f;
                drag = 0.56f;
                gravity = 7.6f;
                maxAngleDeg = 11.5f;
                break;

            case "outer_sleeve":
                stiffness = 0.40f;
                drag = 0.58f;
                gravity = 4.6f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg : 10.5f, 7.5f, 13.0f);
                break;

            case "skirt":
                // 燕尾裙摆：搭配强裙横约束作为整片丝绸整体荡开与回落，杜绝锯齿撕裂
                stiffness = 0.22f;
                drag = 0.48f;
                gravity = 6.8f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg * 0.45f : 13.5f, 11.0f, 15.0f);
                break;

            case "twintail":
                // 17 节双马尾：保持地球重力稳重坠感（杜绝歪头侧飘），同时保留随节拍律动弹跳
                stiffness = 0.20f;
                drag = 0.56f;
                gravity = 7.4f;
                maxAngleDeg = 13.5f;
                break;

            case "bangs":
                stiffness = 0.86f;
                drag = 0.78f;
                gravity = 1.4f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg : 5.5f, 3.5f, 7.5f);
                break;

            case "hair":
                stiffness = 0.26f;
                drag = 0.58f;
                gravity = 6.4f;
                maxAngleDeg = 11.5f;
                break;

            case "ornament":
                stiffness = 0.16f;
                drag = 0.36f;
                gravity = 7.8f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg : 20.0f, 12.0f, 24.0f);
                break;

            default:
                stiffness = 0.32f;
                drag = dampScale;
                gravity = 5.8f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg * 0.55f : 12.0f, 7.0f, 16.0f);
                break;
        }
    }

    private static Transform FindPrimaryChild(Transform parent)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform c = parent.GetChild(i);
            if (!c.name.StartsWith("_", StringComparison.Ordinal))
                return c;
        }
        return null;
    }

    private static bool TryMatchFallbackRule(string name, out string category, out float stiff, out float drag, out float grav, out float maxAngle)
    {
        foreach (var rule in FallbackRules)
        {
            if (name.Contains(rule.prefix))
            {
                category = rule.category;
                stiff = rule.stiffness;
                drag = rule.drag;
                grav = rule.gravity;
                maxAngle = rule.maxAngle;
                return true;
            }
        }
        category = null;
        stiff = drag = grav = maxAngle = 0f;
        return false;
    }
}
