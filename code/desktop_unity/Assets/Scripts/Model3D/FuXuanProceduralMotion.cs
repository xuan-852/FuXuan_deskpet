using System.Collections.Generic;
using System;
using UnityEngine;
using static FuXuan3DDefaults;

/// <summary>
/// 3D 符玄基础骨骼姿态与运动驱动：
/// - 在 Initialize 时根据模型实际骨骼几何（肩/眼方向）推导角色解剖学前向与左右向量，
///   使用 Cross(fromDir, toDir) + AngleAxis 进行轴向无关的旋转，完全免疫 FBX 局部轴差异；
/// - 修正 MMD 默认宽张 A-Pose 为自然垂臂待机呼吸姿态；
/// - 驱动真实权重腿骨（足D/ひざD/足首D/足先EX）实现贴底不滑步轻盈行走、滞空摆腿、落地缓冲与撞墙回弹；
/// - Phase B：与 FuXuanMotionDirector（内置 11 套动漫表演 + 外部 VMD/FBX Humanoid Animator Clip）平滑融合。
/// </summary>
[DefaultExecutionOrder(5)]
public class FuXuanProceduralMotion : MonoBehaviour, IPoseSource
{
    public enum MotionMode
    {
        Idle,
        Walk,
        DragOrAirborne
    }

    private struct BoneBinding
    {
        public Transform Transform;
        public Quaternion RestLocalRotation;
    }

    private Transform _modelRoot;
    private Transform _styledHairRoot;
    private FuXuanMotionDirector _motionDirector;
    private readonly Dictionary<string, BoneBinding> _bones = new Dictionary<string, BoneBinding>();
    private readonly Dictionary<string, Transform> _allTransforms = new Dictionary<string, Transform>(System.StringComparer.Ordinal);
    private readonly Dictionary<string, Quaternion> _allRestRotations = new Dictionary<string, Quaternion>(System.StringComparer.Ordinal);
    private readonly Dictionary<Transform, HumanBodyBones> _humanBones = new Dictionary<Transform, HumanBodyBones>();
    private readonly Dictionary<HumanBodyBones, Quaternion> _pendingPose = new Dictionary<HumanBodyBones, Quaternion>();
    private bool _usePoseCommit;
    private bool _directClipWasActive;
    private static readonly string[] SleeveAnchors =
    {
        "袖_0_1.L", "袖_0_1.R", "袖飄帶_0_1.L", "袖飄帶_0_1.R"
    };
    private readonly Quaternion[] _sleeveInChestSpace = new Quaternion[SleeveAnchors.Length];

    // 模型根局部坐标系下测得的角色基准方向（在 Initialize 时校准，避免 FBX 轴差异）
    private Vector3 _localCharForward = Vector3.forward;
    private Vector3 _localCharLeft = Vector3.left;
    private Vector3 _localCharUp = Vector3.up;
    private Vector3 _localLeftArmLowerAxis = Vector3.forward;
    private Vector3 _localRightArmLowerAxis = -Vector3.forward;

    private float _walkBlend;
    private float _airBlend;
    private float _armIdleSpreadOffsetDeg;
    private float _walkPhase;
    private float _idlePhase;
    private float _landPulse;
    private float _clickPulse;
    private float _wallHitPulse;
    private float _wallHitSign = 1f;
    private float _turnAngleTilt;
    private Vector2 _smoothVelocityPx;
    private Vector2 _dragSwingSpring;
    private Vector2 _dragSwingVel;

    // 供 Model3DRenderer 同步模型上下微幅起伏与舞蹈局部水平步幅
    public float CurrentVerticalBounceMeters { get; private set; }
    public Vector3 CurrentRootLocalOffsetMeters { get; private set; }
    public MotionMode CurrentMode { get; private set; } = MotionMode.Idle;

    private static readonly string[] TrackedBones =
    {
        "腰", "下半身", "上半身", "上半身2", "胸星盤1", "首", "頭", "目.L", "目.R", "目先.L", "目先.R",
        "肩.L", "腕.L", "ひじ.L", "手首.L", "袖.L", "袖_0_1.L", "袖飄帶_0_1.L",
        "肩.R", "腕.R", "ひじ.R", "手首.R", "袖.R", "袖_0_1.R", "袖飄帶_0_1.R",
        "足D.L", "ひざD.L", "足首D.L", "足先EX.L",
        "足D.R", "ひざD.R", "足首D.R", "足先EX.R",
        "人指１.L", "中指１.L", "薬指１.L", "小指１.L",
        "人指１.R", "中指１.R", "薬指１.R", "小指１.R"
    };

    private static readonly string[] FringeRoots =
    {
        "劉海三1.L", "劉海二1.L", "劉海一1.L",
        "劉海三1.R", "劉海二1.R", "劉海一1.R"
    };

    public Vector3 LocalCharacterForward => _localCharForward;
    public Vector3 LocalCharacterUp => _localCharUp;
    public Vector3 LocalCharacterLeft => _localCharLeft;

    public void SetMotionDirector(FuXuanMotionDirector director)
    {
        _motionDirector = director;
    }

    public void Initialize(GameObject modelRoot)
    {
        _bones.Clear();
        _allTransforms.Clear();
        _allRestRotations.Clear();
        _humanBones.Clear();
        _pendingPose.Clear();
        _directClipWasActive = false;
        _modelRoot = modelRoot != null ? modelRoot.transform : null;
        if (_modelRoot == null) return;
        _usePoseCommit = _modelRoot.GetComponent<BodyPoseCommit>() != null;

        foreach (Transform tr in _modelRoot.GetComponentsInChildren<Transform>(true))
        {
            if (!_allTransforms.ContainsKey(tr.name))
            {
                _allTransforms[tr.name] = tr;
                _allRestRotations[tr.name] = tr.localRotation;
            }
        }

        foreach (string name in TrackedBones)
        {
            Transform tr = FindRecursive(_modelRoot, name);
            if (tr != null)
            {
                _bones[name] = new BoneBinding
                {
                    Transform = tr,
                    RestLocalRotation = tr.localRotation
                };
            }
        }

        Animator animator = _modelRoot.GetComponentInChildren<Animator>(true);
        if (animator != null && animator.isHuman)
        {
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                HumanBodyBones bone = (HumanBodyBones)i;
                if (bone == HumanBodyBones.Jaw || bone == HumanBodyBones.LeftEye || bone == HumanBodyBones.RightEye)
                    continue;
                Transform transform = animator.GetBoneTransform(bone);
                if (transform != null) _humanBones[transform] = bone;
            }
        }

        CalibrateCharacterAxes();
        if (_styledHairRoot != _modelRoot)
        {
            ApplyDesktopAnimeProportions();
            ApplyDesktopHairPose();
            _styledHairRoot = _modelRoot;
        }
    }

    // 保持官方崩铁符玄原模匀称头身比与无剪切肢体比例（躯干/双腿严格 1.0 等比，杜绝抬臂拉长变形；头部仅做微幅等比 1.05 增强桌面清晰度）
    private void ApplyDesktopAnimeProportions()
    {
        if (_bones.TryGetValue("下半身", out var hips) && hips.Transform != null)
            hips.Transform.localScale = Vector3.one;
        if (_bones.TryGetValue("足D.L", out var legL) && legL.Transform != null)
            legL.Transform.localScale = Vector3.one;
        if (_bones.TryGetValue("足D.R", out var legR) && legR.Transform != null)
            legR.Transform.localScale = Vector3.one;
        if (_bones.TryGetValue("足首D.L", out var footL) && footL.Transform != null)
            footL.Transform.localScale = Vector3.one;
        if (_bones.TryGetValue("足首D.R", out var footR) && footR.Transform != null)
            footR.Transform.localScale = Vector3.one;

        if (_bones.TryGetValue("上半身", out var spine) && spine.Transform != null)
            spine.Transform.localScale = Vector3.one;
        if (_bones.TryGetValue("上半身2", out var chest) && chest.Transform != null)
            chest.Transform.localScale = Vector3.one;
        if (_bones.TryGetValue("胸星盤1", out var chestGem) && chestGem.Transform != null)
            chestGem.Transform.localScale = new Vector3(ChestGemScale, ChestGemScale, ChestGemScale);
        if (_bones.TryGetValue("首", out var neck) && neck.Transform != null)
            neck.Transform.localScale = Vector3.one;
        if (_bones.TryGetValue("頭", out var head) && head.Transform != null)
            head.Transform.localScale = new Vector3(HeadScale, HeadScale, HeadScale);
        if (_bones.TryGetValue("目先.L", out var irisL) && irisL.Transform != null)
            irisL.Transform.localScale = new Vector3(IrisScaleX, IrisScaleY, 1.0f);
        if (_bones.TryGetValue("目先.R", out var irisR) && irisR.Transform != null)
            irisR.Transform.localScale = new Vector3(IrisScaleX, IrisScaleY, 1.0f);
    }

    public void ApplyVisualProfile(FuXuanVisualProfile profile)
    {
        if (profile == null) return;
        _armIdleSpreadOffsetDeg = profile.armIdleSpreadOffsetDeg;
        if (_bones.TryGetValue("足D.L", out var legL) && legL.Transform != null)
            legL.Transform.localScale = new Vector3(1.0f, profile.legHeightScale, 1.0f);
        if (_bones.TryGetValue("足D.R", out var legR) && legR.Transform != null)
            legR.Transform.localScale = new Vector3(1.0f, profile.legHeightScale, 1.0f);
        if (_bones.TryGetValue("頭", out var head) && head.Transform != null)
            head.Transform.localScale = new Vector3(profile.headScaleX, profile.headScaleY, profile.headScaleZ);
    }

    // 柔和整理前刘海，并轻度舒展双马尾、侧发与后摆燕尾裙片（保留自然垂坠余量交由 SpringBone 物理驱动）
    private void ApplyDesktopHairPose()
    {
        Vector3 lift = _modelRoot.TransformVector(_localCharUp * FringeLiftMeters);
        foreach (string name in FringeRoots)
        {
            Transform fringe = FindRecursive(_modelRoot, name);
            if (fringe != null && fringe.parent != null)
                fringe.localPosition += fringe.parent.InverseTransformVector(lift);
        }

        Vector3 spreadAxis = _modelRoot.TransformDirection(Vector3.Cross(-_localCharUp, _localCharLeft));
        SpreadHairRoot("馬尾_0_1.L", spreadAxis, TwintailSpreadDeg);
        SpreadHairRoot("馬尾_0_1.R", -spreadAxis, TwintailSpreadDeg);
        SpreadHairRoot("側長髮_0_1.L", spreadAxis, SideHairSpreadDeg);
        SpreadHairRoot("側長髮_0_1.R", -spreadAxis, SideHairSpreadDeg);

        // 保留后摆紫色燕尾裙的柔和 A 字立体裙廓，避免贴腿塌瘪，便于舞蹈转体与踢腿时像芙宁娜燕尾一样自然荡开
        SpreadHairRoot("裙_0_6", spreadAxis, OuterSkirtSpreadDeg);
        SpreadHairRoot("裙_0_7", spreadAxis, InnerSkirtSpreadDeg);
        SpreadHairRoot("裙_0_8", spreadAxis, InnerSkirtSpreadDeg);
        SpreadHairRoot("裙_0_9", spreadAxis, OuterSkirtSpreadDeg);

        SpreadHairRoot("裙_0_14", -spreadAxis, OuterSkirtSpreadDeg);
        SpreadHairRoot("裙_0_13", -spreadAxis, InnerSkirtSpreadDeg);
        SpreadHairRoot("裙_0_12", -spreadAxis, InnerSkirtSpreadDeg);
        SpreadHairRoot("裙_0_11", -spreadAxis, OuterSkirtSpreadDeg);
    }

    private void SpreadHairRoot(string name, Vector3 axis, float degrees)
    {
        Transform hair = FindRecursive(_modelRoot, name);
        if (hair != null && hair.parent != null)
            hair.localRotation = Quaternion.AngleAxis(degrees, hair.parent.InverseTransformDirection(axis))
                * hair.localRotation;
    }

    private void CalibrateCharacterAxes()
    {
        _localCharUp = Vector3.up;

        // 1. 通过左右肩连线获取真实角色“左向”
        if (_bones.TryGetValue("腕.L", out var armL) && _bones.TryGetValue("腕.R", out var armR))
        {
            Vector3 diff = _modelRoot.InverseTransformPoint(armL.Transform.position)
                         - _modelRoot.InverseTransformPoint(armR.Transform.position);
            diff.y = 0f;
            if (diff.sqrMagnitude > 1e-5f)
                _localCharLeft = diff.normalized;
        }

        // 2. 通过双眼中心相对头骨的位置判断角色正前方，防止单侧眼偏心导致斜转
        if (_bones.TryGetValue("頭", out var head) && _bones.TryGetValue("目.L", out var eyeL))
        {
            Vector3 headPos = _modelRoot.InverseTransformPoint(head.Transform.position);
            Vector3 eyePos = _bones.TryGetValue("目.R", out var eyeR)
                ? 0.5f * (_modelRoot.InverseTransformPoint(eyeL.Transform.position) + _modelRoot.InverseTransformPoint(eyeR.Transform.position))
                : _modelRoot.InverseTransformPoint(eyeL.Transform.position);
            Vector3 fwd = eyePos - headPos;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 1e-5f)
                _localCharForward = fwd.normalized;
        }

        // 正交化（保证 CharLeft 与 CharForward 严格垂直）
        _localCharForward = Vector3.ProjectOnPlane(_localCharForward, _localCharUp).normalized;
        if (_localCharForward.sqrMagnitude < 1e-4f) _localCharForward = Vector3.forward;
        _localCharLeft = Vector3.ProjectOnPlane(_localCharLeft, _localCharForward).normalized;
        if (_localCharLeft.sqrMagnitude < 1e-4f) _localCharLeft = Vector3.left;

        // 3. 计算双臂“向下垂落”精确旋转轴：AngleAxis(+deg, Cross(restDir, down)) 必定往 down 靠拢
        if (_bones.TryGetValue("腕.L", out var bArmL) && _bones.TryGetValue("ひじ.L", out var bElbowL))
        {
            Vector3 restDirL = (_modelRoot.InverseTransformPoint(bElbowL.Transform.position)
                              - _modelRoot.InverseTransformPoint(bArmL.Transform.position)).normalized;
            Vector3 axis = Vector3.Cross(restDirL, Vector3.down);
            if (axis.sqrMagnitude > 1e-5f) _localLeftArmLowerAxis = axis.normalized;
        }
        if (_bones.TryGetValue("腕.R", out var bArmR) && _bones.TryGetValue("ひじ.R", out var bElbowR))
        {
            Vector3 restDirR = (_modelRoot.InverseTransformPoint(bElbowR.Transform.position)
                              - _modelRoot.InverseTransformPoint(bArmR.Transform.position)).normalized;
            Vector3 axis = Vector3.Cross(restDirR, Vector3.down);
            if (axis.sqrMagnitude > 1e-5f) _localRightArmLowerAxis = axis.normalized;
        }
    }

    public void UpdateState(bool isWalking, bool onGround, bool isDragging, float turnTiltDeg)
    {
        _turnAngleTilt = Mathf.Lerp(_turnAngleTilt, turnTiltDeg, Time.deltaTime * 10f);
        if (isDragging || !onGround)
            CurrentMode = MotionMode.DragOrAirborne;
        else if (isWalking)
            CurrentMode = MotionMode.Walk;
        else
            CurrentMode = MotionMode.Idle;
    }

    public void SetMotionKinematics(Vector2 screenVelPx, bool onGround, bool isDragging, float rawDt = -1f)
    {
        float dt = Mathf.Max(0.001f, rawDt > 0f ? rawDt : Time.deltaTime);
        _smoothVelocityPx = Vector2.Lerp(_smoothVelocityPx, screenVelPx, dt * 12f);
        if (isDragging || !onGround)
        {
            Vector2 targetSwing = new Vector2(
                Mathf.Clamp(_smoothVelocityPx.x * 1.15f, -18f, 18f),
                Mathf.Clamp(_smoothVelocityPx.y * 0.85f, -12f, 12f)
            );
            _dragSwingVel += (targetSwing - _dragSwingSpring) * (110f * dt);
            _dragSwingVel *= Mathf.Exp(-10f * dt);
            _dragSwingSpring += _dragSwingVel * dt;
        }
        else
        {
            _dragSwingVel *= Mathf.Exp(-14f * dt);
            _dragSwingSpring = Vector2.Lerp(_dragSwingSpring, Vector2.zero, dt * 10f);
        }
    }

    public void ApplyDragDelta(Vector2 deltaPx)
    {
        _dragSwingVel.x += Mathf.Clamp(deltaPx.x * 3.8f, -160f, 160f);
        _dragSwingVel.y += Mathf.Clamp(deltaPx.y * 2.6f, -120f, 120f);
    }

    public void TriggerLand() { _landPulse = 1f; }
    public void TriggerClick() { _clickPulse = 1f; }
    public void TriggerWallHit(int direction) { _wallHitPulse = 1f; _wallHitSign = direction >= 0 ? 1f : -1f; }

    internal bool MicroLifeIdleInUpdate { private get; set; }
    internal bool HasMicroLifeBodyMotion => CurrentMode != MotionMode.Idle ||
        _walkBlend > 0.02f || _airBlend > 0.02f || _landPulse > 0f;
    private int _microLifePoseFrame = -1;

    private void Update()
    {
        if (!MicroLifeIdleInUpdate || HasMicroLifeBodyMotion) return;
        Step(Time.deltaTime);
        _microLifePoseFrame = Time.frameCount;
    }

    private void LateUpdate()
    {
        if (_microLifePoseFrame != Time.frameCount) Step(Time.deltaTime);
    }

    public void Step(float rawDt)
    {
        if (_modelRoot == null || _bones.Count == 0) return;
        _pendingPose.Clear();

        float dt = Mathf.Clamp(rawDt > 0f ? rawDt : 0.016f, 0.001f, 0.05f);
        _idlePhase += dt * 1.9f;

        float targetWalk = CurrentMode == MotionMode.Walk ? 1f : 0f;
        float targetAir = CurrentMode == MotionMode.DragOrAirborne ? 1f : 0f;
        _walkBlend = Mathf.MoveTowards(_walkBlend, targetWalk, dt * 6.5f);
        _airBlend = Mathf.MoveTowards(_airBlend, targetAir, dt * 7.5f);

        if (_walkBlend > 0.01f)
            _walkPhase += dt * 7.4f;

        _landPulse = Mathf.MoveTowards(_landPulse, 0f, dt * 4.5f);
        _clickPulse = Mathf.MoveTowards(_clickPulse, 0f, dt * 3.0f);
        _wallHitPulse = Mathf.MoveTowards(_wallHitPulse, 0f, dt * 4.2f);

        bool isMoving = CurrentMode != MotionMode.Idle;
        _motionDirector?.Step(rawDt, !isMoving && _walkBlend < 0.05f && _airBlend < 0.05f, isMoving);

        // 统一将角色校准向量变到当前世界方向
        Vector3 charFwd = _modelRoot.TransformDirection(_localCharForward).normalized;
        Vector3 charUp = _modelRoot.TransformDirection(_localCharUp).normalized;
        Vector3 charLeft = _modelRoot.TransformDirection(_localCharLeft).normalized;
        Vector3 armDownL = _modelRoot.TransformDirection(_localLeftArmLowerAxis).normalized;
        Vector3 armDownR = _modelRoot.TransformDirection(_localRightArmLowerAxis).normalized;

        // 解剖学标准角速度轴（Cross(from, to) 绝对消除左右手定则歧义）：
        Vector3 legFwdAxis = Vector3.Cross(Vector3.down, charFwd).normalized;
        if (legFwdAxis.sqrMagnitude < 1e-4f) legFwdAxis = _modelRoot.right;
        Vector3 kneeBackAxis = -legFwdAxis;
        Vector3 leanFwdAxis = Vector3.Cross(charUp, charFwd).normalized;
        if (leanFwdAxis.sqrMagnitude < 1e-4f) leanFwdAxis = legFwdAxis;
        Vector3 tiltLeftAxis = Vector3.Cross(charUp, charLeft).normalized;
        if (tiltLeftAxis.sqrMagnitude < 1e-4f) tiltLeftAxis = charFwd;
        Vector3 turnLeftAxis = Vector3.Cross(charFwd, charLeft).normalized;
        if (turnLeftAxis.sqrMagnitude < 1e-4f) turnLeftAxis = charUp;
        Vector3 armAcrossL = Vector3.Cross(charLeft, charFwd).normalized;
        if (armAcrossL.sqrMagnitude < 1e-4f) armAcrossL = charUp;
        Vector3 armAcrossR = -armAcrossL;

        float breath = MicroLifeIdleInUpdate ? 0f : Mathf.Sin(_idlePhase);
        float slowHeadSway = MicroLifeIdleInUpdate ? 0f : Mathf.Sin(_idlePhase * 0.55f);
        float idleBlend = (1f - _walkBlend) * (1f - _airBlend);
        float clickWave = Mathf.Sin(_clickPulse * Mathf.PI);
        float landSquash = Mathf.Sin(_landPulse * Mathf.PI);

        // 拖拽悬空时的重心钟摆与拖尾惯性（向鼠标拖拽反方向微微甩摆，落地自然回弹）
        float dragRoll = _airBlend * Mathf.Clamp(-_dragSwingSpring.x, -18f, 18f);
        float dragPitch = _airBlend * Mathf.Clamp(_dragSwingSpring.y, -12f, 12f);
        float dragLegTrail = _airBlend * Mathf.Clamp(-_dragSwingSpring.x * 1.15f, -24f, 24f);

        // —— 行走相位 ——
        float strideSin = Mathf.Sin(_walkPhase);
        float strideCos = Mathf.Cos(_walkPhase);
        float doubleStride = Mathf.Abs(strideSin);

        float legSwingDeg = 22f * _walkBlend * strideSin;
        float leftKneeBend = _walkBlend * Mathf.Max(0f, -strideCos) * 28f + landSquash * 16f;
        float rightKneeBend = _walkBlend * Mathf.Max(0f, strideCos) * 28f + landSquash * 16f;

        float airKickL = _airBlend * (Mathf.Sin(_idlePhase * 2.8f) * 14f - dragPitch * 0.55f);
        float airKickR = _airBlend * (Mathf.Sin(_idlePhase * 2.8f + Mathf.PI) * 14f - dragPitch * 0.55f);
        float airKnee = _airBlend * (22f + Mathf.Abs(dragRoll) * 0.6f);

        float leftAnkleDeg = (-legSwingDeg * 0.45f - leftKneeBend * 0.35f) * (1f - _airBlend) - _airBlend * 14f;
        float rightAnkleDeg = (legSwingDeg * 0.45f - rightKneeBend * 0.35f) * (1f - _airBlend) - _airBlend * 14f;

        // 躯干与头部姿态
        float hipYaw = _walkBlend * strideSin * 5.5f + slowHeadSway * 2.2f * (1f - _walkBlend) + 2.5f * idleBlend;
        float hipPitch = _walkBlend * 3.5f + landSquash * 6.5f - _wallHitPulse * 8f + dragPitch;
        float chestPitch = breath * 1.4f * (1f - _walkBlend * 0.5f) - clickWave * 3.5f - dragPitch * 0.35f;
        float headYaw = -hipYaw * 0.4f + _turnAngleTilt * 0.25f + slowHeadSway * 2.5f * idleBlend;
        float headPitch = 0.6f * idleBlend - breath * 0.9f + clickWave * 5.5f + _wallHitPulse * _wallHitSign * 6f - dragPitch * 0.45f;
        float headRoll = (1f - _walkBlend) * (MicroLifeIdleInUpdate ? 0f : Mathf.Sin(_idlePhase * 0.38f) * 3.2f) + clickWave * 6f - dragRoll * 0.45f;

        // 上肢基础待机轮廓
        float armLowerBase = (BaseArmLowerDeg - _armIdleSpreadOffsetDeg) + IdleArmLowerDeg * idleBlend;
        float armSwing = 16f * _walkBlend * strideSin;
        float airArmLift = _airBlend * (16f + Mathf.Abs(dragRoll) * 0.35f);
        float armBreath = breath * 1.4f * (1f - _walkBlend);
        float lowerDegL = armLowerBase - armBreath - airArmLift;
        float lowerDegR = armLowerBase - armBreath - airArmLift;
        float armFwdL = armSwing + BaseArmForwardDeg;
        float armFwdR = -armSwing + BaseArmForwardDeg;
        float armAcrossDegL = 0f;
        float armAcrossDegR = 0f;
        float elbowFwdL = BaseElbowForwardDeg + Mathf.Max(0f, -armSwing) * 0.35f + clickWave * 10f + _airBlend * 8f;
        float elbowFwdR = BaseElbowForwardDeg + Mathf.Max(0f, armSwing) * 0.35f + clickWave * 10f + _airBlend * 8f;
        float elbowAcrossL = 0f;
        float elbowAcrossR = 0f;
        float wristYawL = 0f, wristPitchL = 0f;
        float wristYawR = 0f, wristPitchR = 0f;

        // —— 融合 FuXuanMotionDirector 内置动漫表演状态 ——
        var act = _motionDirector != null ? _motionDirector.CurrentPose : default;
        float actW = act.Weight * idleBlend;
        float actFullW = act.UpperBodyOnly ? 0f : actW;

        float spinePitch = breath * 0.8f - clickWave * 2f;
        float spineYaw = 0f;
        float spineRoll = dragRoll * 0.25f;
        float chestYaw = -hipYaw * 0.35f;
        float chestRoll = dragRoll * 0.20f;
        float hipRoll = _turnAngleTilt * 0.18f + dragRoll * 0.65f;
        float neckPitch = headPitch * 0.4f;
        float neckYaw = headYaw * 0.45f;
        float neckRoll = headRoll * 0.4f;
        float skullPitch = headPitch * 0.6f;
        float skullYaw = headYaw * 0.55f;
        float skullRoll = headRoll * 0.6f;

        if (actW > 0.002f)
        {
            hipPitch = Mathf.Lerp(hipPitch, act.HipsDeg.x, actW);
            hipYaw = Mathf.Lerp(hipYaw, act.HipsDeg.y, actW);
            hipRoll = Mathf.Lerp(hipRoll, act.HipsDeg.z, actW);

            spinePitch += act.SpineDeg.x * actW;
            spineYaw += act.SpineDeg.y * actW;
            spineRoll += act.SpineDeg.z * actW;

            chestPitch = Mathf.Lerp(chestPitch, act.ChestDeg.x, actW);
            chestYaw = Mathf.Lerp(chestYaw, act.ChestDeg.y, actW);
            chestRoll = Mathf.Lerp(chestRoll, act.ChestDeg.z, actW);

            neckPitch = Mathf.Lerp(neckPitch, act.NeckDeg.x, actW);
            neckYaw = Mathf.Lerp(neckYaw, act.NeckDeg.y, actW);
            neckRoll = Mathf.Lerp(neckRoll, act.NeckDeg.z, actW);

            skullPitch = Mathf.Lerp(skullPitch, act.HeadDeg.x, actW);
            skullYaw = Mathf.Lerp(skullYaw, act.HeadDeg.y, actW);
            skullRoll = Mathf.Lerp(skullRoll, act.HeadDeg.z, actW);

            if (act.OverrideArms)
            {
                lowerDegL = Mathf.Lerp(lowerDegL, act.LeftUpperArmDeg.x, actW);
                armFwdL = Mathf.Lerp(armFwdL, act.LeftUpperArmDeg.y, actW);
                armAcrossDegL = Mathf.Lerp(0f, act.LeftUpperArmDeg.z, actW);

                lowerDegR = Mathf.Lerp(lowerDegR, act.RightUpperArmDeg.x, actW);
                armFwdR = Mathf.Lerp(armFwdR, act.RightUpperArmDeg.y, actW);
                armAcrossDegR = Mathf.Lerp(0f, act.RightUpperArmDeg.z, actW);

                elbowFwdL = Mathf.Lerp(elbowFwdL, act.LeftElbowDeg.x, actW);
                elbowAcrossL = Mathf.Lerp(0f, act.LeftElbowDeg.y, actW);
                elbowFwdR = Mathf.Lerp(elbowFwdR, act.RightElbowDeg.x, actW);
                elbowAcrossR = Mathf.Lerp(0f, act.RightElbowDeg.y, actW);

                wristPitchL = act.LeftWristDeg.x * actW;
                wristYawL = act.LeftWristDeg.y * actW;
                wristPitchR = act.RightWristDeg.x * actW;
                wristYawR = act.RightWristDeg.y * actW;
            }
        }

        // 1. 躯干与头部
        ApplyAxisRotations("腰", leanFwdAxis, hipPitch, turnLeftAxis, hipYaw, tiltLeftAxis, hipRoll);
        ApplyAxisRotations("下半身", leanFwdAxis, landSquash * 3.5f, turnLeftAxis, -hipYaw * 0.3f, tiltLeftAxis, dragRoll * 0.25f);
        ApplyAxisRotations("上半身", leanFwdAxis, spinePitch, turnLeftAxis, spineYaw, tiltLeftAxis, spineRoll);
        ApplyAxisRotations("上半身2", leanFwdAxis, chestPitch, turnLeftAxis, chestYaw, tiltLeftAxis, chestRoll);
        ApplyAxisRotations("首", leanFwdAxis, neckPitch, turnLeftAxis, neckYaw, tiltLeftAxis, neckRoll);
        ApplyAxisRotations("頭", leanFwdAxis, skullPitch, turnLeftAxis, skullYaw, tiltLeftAxis, skullRoll);

        // 2. 双臂
        float shoulderLiftL = Mathf.Max(0f, -lowerDegL) * 0.22f;
        float shoulderLiftR = Mathf.Max(0f, -lowerDegR) * 0.22f;
        ApplyAxisRotations("肩.L", armDownL, -armBreath * 0.4f - airArmLift * 0.2f - shoulderLiftL, charUp, 0f, charFwd, 0f);
        ApplyAxisRotations("肩.R", armDownR, -armBreath * 0.4f - airArmLift * 0.2f - shoulderLiftR, charUp, 0f, charFwd, 0f);

        ApplyAxisRotations("腕.L", armDownL, lowerDegL, legFwdAxis, armFwdL, armAcrossL, armAcrossDegL);
        ApplyAxisRotations("腕.R", armDownR, lowerDegR, legFwdAxis, armFwdR, armAcrossR, armAcrossDegR);

        // 背后袖摆（袖_0_1）与仙女飘带（袖飄帶_0_1）肩角补偿
        Vector3 leftSpreadAxis = Vector3.Cross(-charUp, charLeft);
        float sleeveSpread = 8f * idleBlend;
        float ribbonSpread = 10f * idleBlend;
        float sleeveCompL = Mathf.Clamp(lowerDegL, -18f, 38f);
        float sleeveCompR = Mathf.Clamp(lowerDegR, -18f, 38f);
        ApplyAxisRotations("袖_0_1.L", armDownL, -sleeveCompL * 0.88f, legFwdAxis, (10f - _walkBlend * 4f), leftSpreadAxis, sleeveSpread);
        ApplyAxisRotations("袖_0_1.R", armDownR, -sleeveCompR * 0.88f, legFwdAxis, (10f - _walkBlend * 4f), -leftSpreadAxis, sleeveSpread);
        ApplyAxisRotations("袖飄帶_0_1.L", armDownL, -sleeveCompL * 0.94f, legFwdAxis, (14f - _walkBlend * 5f), leftSpreadAxis, ribbonSpread);
        ApplyAxisRotations("袖飄帶_0_1.R", armDownR, -sleeveCompR * 0.94f, legFwdAxis, (14f - _walkBlend * 5f), -leftSpreadAxis, ribbonSpread);

        // 手肘与手腕（elbowAcross 改用 ±tiltLeftAxis = Cross(±charLeft, charUp)，
        // 让抬臂时的前臂精确向头顶/下巴/胸前自然收折，绝不外撇）
        Vector3 elbowInwardL = -tiltLeftAxis;
        Vector3 elbowInwardR = tiltLeftAxis;
        ApplyAxisRotations("ひじ.L", legFwdAxis, elbowFwdL, elbowInwardL, elbowAcrossL, armDownL, 1f);
        ApplyAxisRotations("ひじ.R", legFwdAxis, elbowFwdR, elbowInwardR, elbowAcrossR, armDownR, 1f);
        ApplyAxisRotations("手首.L", legFwdAxis, wristPitchL, elbowInwardL, wristYawL, charUp, 0f);
        ApplyAxisRotations("手首.R", legFwdAxis, wristPitchR, elbowInwardR, wristYawR, charUp, 0f);

        // 手指柔顺微弯
        foreach (string f in new[] { "人指１.L", "中指１.L", "薬指１.L", "小指１.L" })
            ApplyAxisRotations(f, armDownL, 14f, charUp, 0f, charFwd, 0f);
        foreach (string f in new[] { "人指１.R", "中指１.R", "薬指１.R", "小指１.R" })
            ApplyAxisRotations(f, armDownR, 14f, charUp, 0f, charFwd, 0f);

        // 3. 真实蒙皮腿骨链
        float thighFwdL = legSwingDeg + airKickL;
        float thighFwdR = -legSwingDeg + airKickR;
        float thighOutL = -2f;
        float thighOutR = -2f;
        float thighRollL = dragLegTrail * 0.45f;
        float thighRollR = dragLegTrail * 0.45f;
        float kneeL = leftKneeBend + airKnee;
        float kneeR = rightKneeBend + airKnee;
        float ankleL = leftAnkleDeg;
        float ankleR = rightAnkleDeg;

        if (actFullW > 0.002f && act.OverrideLegs)
        {
            thighFwdL = Mathf.Lerp(thighFwdL, act.LeftThighDeg.x, actFullW);
            thighOutL = Mathf.Lerp(thighOutL, act.LeftThighDeg.y, actFullW);
            thighRollL = Mathf.Lerp(thighRollL, act.LeftThighDeg.z, actFullW);

            thighFwdR = Mathf.Lerp(thighFwdR, act.RightThighDeg.x, actFullW);
            thighOutR = Mathf.Lerp(thighOutR, act.RightThighDeg.y, actFullW);
            thighRollR = Mathf.Lerp(thighRollR, act.RightThighDeg.z, actFullW);

            kneeL = Mathf.Lerp(kneeL, act.LeftKneeDeg, actFullW);
            kneeR = Mathf.Lerp(kneeR, act.RightKneeDeg, actFullW);
            ankleL = Mathf.Lerp(ankleL, act.LeftAnkleDeg, actFullW);
            ankleR = Mathf.Lerp(ankleR, act.RightAnkleDeg, actFullW);
        }

        ApplyAxisRotations("足D.L", legFwdAxis, thighFwdL, armDownL, thighOutL, charFwd, thighRollL);
        ApplyAxisRotations("足D.R", legFwdAxis, thighFwdR, armDownR, thighOutR, charFwd, thighRollR);
        ApplyAxisRotations("ひざD.L", kneeBackAxis, kneeL, charUp, 0f, charFwd, 0f);
        ApplyAxisRotations("ひざD.R", kneeBackAxis, kneeR, charUp, 0f, charFwd, 0f);
        ApplyAxisRotations("足首D.L", kneeBackAxis, ankleL, charUp, 0f, charFwd, 0f);
        ApplyAxisRotations("足首D.R", kneeBackAxis, ankleR, charUp, 0f, charFwd, 0f);

        Vector3 directRootOffset = ApplyImportedMotion();

        // 垂直起伏与舞蹈贴地根位移（走路/落地保持 >= 0 防穿地；坐姿/舞蹈保留精准位移）
        float baseBounce = Mathf.Max(0f, _walkBlend * doubleStride * 0.026f - landSquash * 0.008f);
        float actionOffset = actW > 0.002f ? act.VerticalOffsetM * actW : 0f;
        CurrentVerticalBounceMeters = baseBounce + actionOffset + directRootOffset.y;
        CurrentRootLocalOffsetMeters = new Vector3(directRootOffset.x, 0f, directRootOffset.z);
    }

    private Vector3 ApplyImportedMotion()
    {
        float directW = _motionDirector != null ? _motionDirector.DirectClipWeight : 0f;
        float extW = _motionDirector != null ? _motionDirector.ExternalAnimatorWeight : 0f;
        float weight = Mathf.Max(directW, extW);
        Vector3 rootOffset = Vector3.zero;

        if (weight <= 0.001f)
        {
            if (_directClipWasActive)
            {
                _directClipWasActive = false;
                foreach (var kv in _allTransforms)
                {
                    if (!_bones.ContainsKey(kv.Key) && _allRestRotations.TryGetValue(kv.Key, out Quaternion restQ))
                    {
                        if (kv.Key.Contains("捩") || kv.Key.StartsWith("肩P") || kv.Key.StartsWith("肩C") || kv.Key.Contains("指"))
                        {
                            if (_usePoseCommit && _humanBones.TryGetValue(kv.Value, out HumanBodyBones bodyBone))
                                _pendingPose[bodyBone] = restQ;
                            else kv.Value.localRotation = restQ;
                        }
                    }
                }
                _motionDirector?.ApplyDirectMorphsIfActive(null);
            }
            return Vector3.zero;
        }

        bool hasChest = _bones.TryGetValue("上半身2", out var chest);
        if (hasChest)
        {
            // Keep the sleeve silhouette hanging relative to the chest when a dance lifts either arm.
            Quaternion inverseChest = Quaternion.Inverse(chest.Transform.rotation);
            for (int i = 0; i < SleeveAnchors.Length; i++)
            {
                if (_bones.TryGetValue(SleeveAnchors[i], out var sleeve))
                    _sleeveInChestSpace[i] = inverseChest * sleeve.Transform.rotation;
            }
        }

        if (directW > 0.001f && _motionDirector.ActiveDirectClip != null)
        {
            _directClipWasActive = true;
            foreach (string bName in _motionDirector.ActiveDirectClip.BoneNames)
            {
                if (!_bones.ContainsKey(bName) && _allTransforms.TryGetValue(bName, out Transform tr) &&
                    _allRestRotations.TryGetValue(bName, out Quaternion restQ))
                {
                    if (_usePoseCommit && _humanBones.TryGetValue(tr, out HumanBodyBones bodyBone))
                        _pendingPose[bodyBone] = restQ;
                    else tr.localRotation = restQ;
                }
            }
            _motionDirector.ActiveDirectClip.SampleAndBlend(
                _motionDirector.ActiveDirectClipTime,
                directW,
                _allTransforms,
                out rootOffset,
                out float[] morphFrame,
                (bone, rotation) =>
                {
                    if (_usePoseCommit && _humanBones.TryGetValue(bone, out HumanBodyBones bodyBone))
                        _pendingPose[bodyBone] = rotation;
                    else bone.localRotation = rotation;
                });
            _motionDirector.ApplyDirectMorphsIfActive(morphFrame);
        }
        else if (extW > 0.001f)
        {
            if (!_usePoseCommit) _motionDirector.ApplyExternalPose();
        }

        if (hasChest)
        {
            Vector3 charLeftWorld = _modelRoot.TransformDirection(_localCharLeft).normalized;
            for (int i = 0; i < SleeveAnchors.Length; i++)
            {
                if (_bones.TryGetValue(SleeveAnchors[i], out var sleeve))
                {
                    Quaternion drape = chest.Transform.rotation * _sleeveInChestSpace[i];
                    // 舞蹈大幅侧倾胸腔或高抬臂时，让袖摆与长飘带根部顺着重力柔和垂落，消除侧向斜飞僵直感
                    if (sleeve.Transform.childCount > 0)
                    {
                        Transform child = sleeve.Transform.GetChild(0);
                        Vector3 localAxis = sleeve.Transform.InverseTransformPoint(child.position);
                        if (localAxis.sqrMagnitude > 1e-6f)
                        {
                            Vector3 currentAim = (drape * localAxis.normalized).normalized;
                            bool isLeft = SleeveAnchors[i].EndsWith(".L", System.StringComparison.Ordinal);
                            bool isRibbon = SleeveAnchors[i].StartsWith("袖飄帶", System.StringComparison.Ordinal);
                            Vector3 outward = (isLeft ? charLeftWorld : -charLeftWorld) * (isRibbon ? 0.15f : 0.10f);
                            Vector3 gravityTarget = (Vector3.down + outward).normalized;
                            float alignW = isRibbon ? 0.58f : 0.48f;
                            Vector3 blendedAim = Vector3.Slerp(currentAim, gravityTarget, alignW).normalized;
                            drape = Quaternion.FromToRotation(currentAim, blendedAim) * drape;
                        }
                    }
                    sleeve.Transform.rotation = Quaternion.Slerp(sleeve.Transform.rotation, drape, weight);
                }
            }
        }

        return rootOffset;
    }

    private void ApplyAxisRotations(
        string boneName,
        Vector3 worldAxis1, float angleDeg1,
        Vector3 worldAxis2, float angleDeg2,
        Vector3 worldAxis3, float angleDeg3)
    {
        if (!_bones.TryGetValue(boneName, out var b) || b.Transform == null || b.Transform.parent == null)
            return;

        Transform p = b.Transform.parent;
        Quaternion delta = Quaternion.identity;
        if (Mathf.Abs(angleDeg3) > 0.001f && worldAxis3.sqrMagnitude > 1e-5f)
            delta = Quaternion.AngleAxis(angleDeg3, p.InverseTransformDirection(worldAxis3)) * delta;
        if (Mathf.Abs(angleDeg2) > 0.001f && worldAxis2.sqrMagnitude > 1e-5f)
            delta = Quaternion.AngleAxis(angleDeg2, p.InverseTransformDirection(worldAxis2)) * delta;
        if (Mathf.Abs(angleDeg1) > 0.001f && worldAxis1.sqrMagnitude > 1e-5f)
            delta = Quaternion.AngleAxis(angleDeg1, p.InverseTransformDirection(worldAxis1)) * delta;

        Quaternion rotation = delta * b.RestLocalRotation;
        if (_humanBones.TryGetValue(b.Transform, out HumanBodyBones id))
        {
            _pendingPose[id] = rotation;
            if (!_usePoseCommit) b.Transform.localRotation = rotation;
        }
        else b.Transform.localRotation = rotation;
    }

    public void WritePose(PoseFrame frame)
    {
        foreach (KeyValuePair<HumanBodyBones, Quaternion> pose in _pendingPose)
            frame.SetRotation(pose.Key, pose.Value);
        if (_usePoseCommit && _motionDirector != null && _motionDirector.ExternalAnimatorWeight > 0.001f &&
            _motionDirector.DirectClipWeight <= 0.001f)
            _motionDirector.ApplyExternalPose(frame);
    }

    private static Transform FindRecursive(Transform root, string targetName)
    {
        if (root == null) return null;
        if (root.name == targetName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var found = FindRecursive(root.GetChild(i), targetName);
            if (found != null) return found;
        }
        return null;
    }
}
