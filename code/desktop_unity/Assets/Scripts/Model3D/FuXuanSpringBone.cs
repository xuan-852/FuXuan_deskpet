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
public class FuXuanSpringBone : MonoBehaviour
{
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
        public bool IsHead;
        public bool IsBody;
        public bool IsLeg;
    }

    private class ChainNode
    {
        public Transform Bone;
        public Quaternion RestLocalRot;
        public Vector3 LocalAimAxis;
        public float SegmentLength;
        public Vector3 AnchorWorld;
        public Vector3 StepStartTipWorld;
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
        public string Category;
        public ColliderContact[] Contacts;
    }

    private struct ColliderContact
    {
        public ColliderNode Collider;
        public float Radius;
    }

    private struct CrossConstraint
    {
        public int NodeA;
        public int NodeB;
        public float RestDistance;
        public float Strength;
    }

    [Header("物理整体参数")]
    public float windStrength = 0.08f;
    public float inertiaScale = 0.48f;
    [Range(1, 3)] public int substeps = 2;
    [Range(1, 4)] public int solverIterations = 3;

    private readonly List<ColliderNode> _colliders = new List<ColliderNode>();
    private readonly List<ChainNode> _nodes = new List<ChainNode>();
    private readonly List<CrossConstraint> _crossConstraints = new List<CrossConstraint>();

    private Vector3 _externalScreenImpulse;
    private float _windClock;
    private Transform _modelRoot;
    private bool _warmedUp;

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

    public void Initialize(GameObject modelRoot)
    {
        _colliders.Clear();
        _nodes.Clear();
        _crossConstraints.Clear();
        _externalScreenImpulse = Vector3.zero;
        _windClock = 0f;
        HasOfficialPhysicsSpec = false;
        _warmedUp = false;

        _modelRoot = modelRoot != null ? modelRoot.transform : null;
        if (_modelRoot == null) return;

        var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
        var allTransforms = _modelRoot.GetComponentsInChildren<Transform>(true);
        foreach (Transform tr in allTransforms)
        {
            if (!byName.ContainsKey(tr.name))
                byName[tr.name] = tr;
        }
        GroundHeight = _modelRoot.position.y;

        FuXuanPhysicsSpec spec = LoadPhysicsSpec();
        if (spec != null && spec.bodies != null && spec.bodies.Length > 0)
        {
            InitializeFromOfficialSpec(spec, allTransforms, byName);
            HasOfficialPhysicsSpec = _nodes.Count > 0;
        }
        if (!HasOfficialPhysicsSpec)
        {
            _colliders.Clear();
            InitializeFromFallbackRules(allTransforms);
        }
    }

    private static FuXuanPhysicsSpec LoadPhysicsSpec()
    {
        TextAsset jsonAsset = Resources.Load<TextAsset>(PhysicsSpecResourceName);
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
                    IsBody = col.name == col.bone && (col.bone == "上半身" || col.bone == "上半身2"),
                    IsLeg = col.name == "左足" || col.name == "右足" || col.name == "左ひざ" || col.name == "右ひざ",
                });
            }
        }

        var specByBone = new Dictionary<string, DynamicBodySpec>(StringComparer.Ordinal);
        foreach (DynamicBodySpec b in spec.bodies)
        {
            if (b != null && !string.IsNullOrEmpty(b.bone) && !specByBone.ContainsKey(b.bone))
                specByBone[b.bone] = b;
        }

        // 前序遍历保证父级先于子级求解，并能顺带绑定对应子骨骼坐标
        var depthByBone = new Dictionary<Transform, int>();
        var tipControllerByChildBone = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (Transform tr in allTransforms)
        {
            if (tr.parent == null || tr.name.StartsWith("_", StringComparison.Ordinal)) continue;
            if (!specByBone.TryGetValue(tr.name, out DynamicBodySpec bSpec)) continue;

            Transform child = (!string.IsNullOrEmpty(bSpec.childBone) && byName.TryGetValue(bSpec.childBone, out var cTr))
                ? cTr
                : FindPrimaryChild(tr);
            if (child == null) continue;

            float segLen = Vector3.Distance(tr.position, child.position);
            if (segLen < 0.004f) continue;

            GetCategoryTuning(bSpec.category, bSpec.linearDamping, bSpec.limitAngleDeg,
                out float stiff, out float drag, out float grav, out float maxAngle);

            int depth = depthByBone.TryGetValue(tr.parent, out int parentDepth) ? parentDepth + 1 : 0;
            depthByBone[tr] = depth;
            if (bSpec.category == "twintail" || bSpec.category == "ribbon" || bSpec.category == "sleeve")
                maxAngle /= 1f + depth * 0.12f;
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
                Category = bSpec.category,
            });
            if (!tipControllerByChildBone.ContainsKey(child.name))
                tipControllerByChildBone[child.name] = nodeIdx;
        }

        // 将 MMD 横向约束（裙横/外袖横 boneA<->boneB）映射到对应驱动其末端位置的父级 ChainNode
        if (spec.crossLinks != null)
        {
            foreach (CrossLinkSpec link in spec.crossLinks)
            {
                if (link == null || link.restDist < 0.004f) continue;
                if (!tipControllerByChildBone.TryGetValue(link.boneA, out int nA)) continue;
                if (!tipControllerByChildBone.TryGetValue(link.boneB, out int nB)) continue;
                if (nA == nB) continue;

                float strength = link.name.Contains("裙横") ? 0.55f : 0.45f;
                _crossConstraints.Add(new CrossConstraint
                {
                    NodeA = nA,
                    NodeB = nB,
                    Strength = strength,
                });
            }
        }
    }

    private void InitializeFromFallbackRules(Transform[] allTransforms)
    {
        var depthByBone = new Dictionary<Transform, int>();
        foreach (Transform tr in allTransforms)
        {
            if (tr.parent == null || tr.childCount == 0 || tr.name.StartsWith("_", StringComparison.Ordinal)) continue;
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
                    if (!authored && !NeedsBodyGuard(node.Category, col)) continue;

                    float radius = authored ? col.Radius + node.Radius * 0.35f : col.Radius * 0.82f;
                    float clearance = DistancePointToSegment(node.CurTipWorld, col.WorldP0, col.WorldP1);
                    // Calibrate after the arms lower, preserving intentional overlaps in the dressed pose.
                    radius = Mathf.Min(radius, clearance * 0.97f);
                    if (radius > 0.001f)
                        contacts.Add(new ColliderContact { Collider = col, Radius = radius });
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
    }

    private static bool NeedsBodyGuard(string category, ColliderNode collider)
    {
        switch (category)
        {
            case "bangs": return collider.IsHead;
            case "hair":
            case "twintail": return collider.IsHead || collider.IsBody;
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

    public void Step(float rawDt)
    {
        if (_modelRoot == null || _nodes.Count == 0 || rawDt <= 0.0001f) return;

        if (!_warmedUp)
        {
            InitializeDressedPose();
            _warmedUp = true;
            _externalScreenImpulse = Vector3.zero;
            return;
        }

        float dt = Mathf.Min(rawDt, 0.05f);
        _windClock += dt * 1.45f;
        Vector3 breeze = _modelRoot.right * (Mathf.Sin(_windClock) * windStrength);
        Vector3 impulse = Vector3.ClampMagnitude(_externalScreenImpulse, 0.65f);
        _externalScreenImpulse = Vector3.zero;

        // Keep integration near 120 Hz at lower frame rates, with a bounded catch-up cost.
        int steps = Mathf.Max(Mathf.Clamp(substeps, 1, 3), Mathf.CeilToInt(dt * 120f - 0.001f));
        int iterations = Mathf.Clamp(solverIterations, 1, 4);
        float h = dt / steps;
        float floor = IsGrounded ? GroundHeight + 0.005f : float.NegativeInfinity;
        UpdateColliderEndpoints();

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

                Vector3 restDirection = bone.parent.rotation * node.RestLocalRot * node.LocalAimAxis;
                Vector3 restTip = anchor + restDirection * node.SegmentLength;
                Vector3 anchorDelta = anchor - node.AnchorWorld;
                node.AnchorWorld = anchor;
                if (anchorDelta.sqrMagnitude > 0.04f)
                {
                    node.CurTipWorld = restTip;
                    node.VelocityWorld = Vector3.zero;
                }
                else
                {
                    // Leave only a fraction of attachment motion as lag. Short segments
                    // need a proportionally smaller excursion to keep fine chains smooth.
                    Vector3 lag = Vector3.ClampMagnitude(anchorDelta * inertiaScale, node.SegmentLength * 0.09f);
                    node.CurTipWorld += anchorDelta - lag;
                }

                float lengthResponse = Mathf.Min(1f, node.SegmentLength / 0.09f);
                if (step == 0)
                    node.VelocityWorld += impulse * lengthResponse;
                float damping = Mathf.Exp(-(8f + 12f * node.Drag) * h);
                Vector3 force = (restTip - node.CurTipWorld) * (node.Stiffness * 185f)
                              + (Vector3.down * (node.Gravity * 3f) + breeze) * lengthResponse;
                node.VelocityWorld = node.VelocityWorld * damping + force * h;
                node.StepStartTipWorld = node.CurTipWorld;
                node.CurTipWorld += node.VelocityWorld * h;
            }

            for (int iteration = 0; iteration < iterations; iteration++)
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

                // Apply each parent's constrained rotation before projecting its children.
                // Carry attachment corrections into their history without adding velocity.
                foreach (ChainNode node in _nodes)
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

                    node.StepStartTipWorld += shift;
                    Vector3 tip = node.CurTipWorld + shift;
                    foreach (ColliderContact contact in node.Contacts)
                        tip = PushPointOutOfSegment(tip, contact.Collider.WorldP0, contact.Collider.WorldP1, contact.Radius);
                    tip.y = Mathf.Max(tip.y, floor);

                    Quaternion restRotation = bone.parent.rotation * node.RestLocalRot;
                    Vector3 restDirection = restRotation * node.LocalAimAxis;
                    Vector3 direction = tip - anchor;
                    direction = direction.sqrMagnitude > 1e-9f ? direction.normalized : restDirection;
                    if (Vector3.Dot(restDirection, direction) < node.MinAimDot)
                        direction = Vector3.RotateTowards(restDirection, direction, node.MaxAngleRadians, 0f);

                    node.CurTipWorld = anchor + direction * node.SegmentLength;
                    bone.rotation = Quaternion.FromToRotation(restDirection, direction) * restRotation;
                }
            }

            foreach (ChainNode node in _nodes)
            {
                if (!node.FollowsAnimatedPose)
                {
                    // Limit velocity reconstructed after contacts so a deep overlap cannot launch a strand.
                    node.VelocityWorld = Vector3.ClampMagnitude(
                        (node.CurTipWorld - node.StepStartTipWorld) / h, node.SegmentLength * 9f);
                }
            }
        }
    }

    private static Vector3 PushPointOutOfSegment(Vector3 p, Vector3 a, Vector3 b, float radius)
    {
        Vector3 ab = b - a;
        float lenSq = Vector3.Dot(ab, ab);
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
        float dampScale = Mathf.Clamp(0.54f + pmxLinearDamping * 0.14f, 0.56f, 0.76f);
        switch (category)
        {
            case "ribbon":
                // 15 节飘带：较高阻尼与适度重力使其柔和垂坠，不在甩动或行走时向上挑翘
                stiffness = 0.30f;
                drag = Mathf.Max(0.70f, dampScale);
                gravity = 0.45f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg * 0.65f : 5.5f, 3.8f, 6.5f);
                break;

            case "sleeve":
                // 宽袖（袖_0..16 / 袖环 / 内袖）：收紧末梢上翻并贴合体侧柔和垂落
                stiffness = 0.42f;
                drag = Mathf.Max(0.72f, dampScale);
                gravity = 0.34f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg * 0.55f : 4.5f, 3.2f, 5.5f);
                break;

            case "outer_sleeve":
                stiffness = 0.54f;
                drag = 0.68f;
                gravity = 0.10f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg : 7.0f, 4.5f, 10.0f);
                break;

            case "skirt":
                stiffness = 0.44f;
                drag = Mathf.Max(0.64f, dampScale);
                gravity = 0.22f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg * 0.35f : 7.0f, 4.5f, 12.0f);
                break;

            case "twintail":
                stiffness = 0.38f;
                drag = 0.60f;
                gravity = 0.24f;
                maxAngleDeg = 6.5f;
                break;

            case "bangs":
                stiffness = 0.62f;
                drag = 0.68f;
                gravity = 0.06f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg : 6.0f, 3.5f, 9.0f);
                break;

            case "hair":
                stiffness = 0.46f;
                drag = 0.62f;
                gravity = 0.14f;
                maxAngleDeg = 7.5f;
                break;

            case "ornament":
                stiffness = 0.38f;
                drag = 0.56f;
                gravity = 0.34f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg : 12.0f, 6.0f, 18.0f);
                break;

            default:
                stiffness = 0.44f;
                drag = dampScale;
                gravity = 0.18f;
                maxAngleDeg = Mathf.Clamp(pmxLimitDeg > 0.5f ? pmxLimitDeg * 0.5f : 8.0f, 4.0f, 14.0f);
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
