using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3D 符玄基础骨骼姿态与运动驱动：
/// - 在 Initialize 时根据模型实际骨骼几何（肩/眼方向）推导角色解剖学前向与左右向量，
///   使用 Cross(boneRestVec, desiredDir) + AngleAxis 进行轴向无关的旋转，完全免疫 FBX 局部轴差异；
/// - 修正 MMD 默认宽张 A-Pose 为自然垂臂待机呼吸姿态；
/// - 驱动真实权重腿骨（足D/ひざD/足首D/足先EX）实现贴底不滑步轻盈行走、滞空摆腿、落地缓冲与撞墙回弹。
/// </summary>
public class FuXuanProceduralMotion : MonoBehaviour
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
    private readonly Dictionary<string, BoneBinding> _bones = new Dictionary<string, BoneBinding>();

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

    // 供 Model3DRenderer 同步模型上下微幅起伏（>= 0 保证鞋子不穿进任务栏）
    public float CurrentVerticalBounceMeters { get; private set; }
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

    public void Initialize(GameObject modelRoot)
    {
        _bones.Clear();
        _modelRoot = modelRoot != null ? modelRoot.transform : null;
        if (_modelRoot == null) return;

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

        CalibrateCharacterAxes();
        if (_styledHairRoot != _modelRoot)
        {
            ApplyDesktopAnimeProportions();
            ApplyDesktopHairPose();
            _styledHairRoot = _modelRoot;
        }
    }

    // 对齐 Live2D 符玄桌宠的 5 头身桌面比例：自然肩胯与胸前星盘、圆润头身比并适度收短腿长（保持腿部线条匀称修长感）
    private void ApplyDesktopAnimeProportions()
    {
        if (_bones.TryGetValue("下半身", out var hips) && hips.Transform != null)
            hips.Transform.localScale = new Vector3(1.12f, 0.96f, 1.10f);
        if (_bones.TryGetValue("足D.L", out var legL) && legL.Transform != null)
            legL.Transform.localScale = new Vector3(0.89f, 0.91f, 0.91f);
        if (_bones.TryGetValue("足D.R", out var legR) && legR.Transform != null)
            legR.Transform.localScale = new Vector3(0.89f, 0.91f, 0.91f);
        if (_bones.TryGetValue("足首D.L", out var footL) && footL.Transform != null)
            footL.Transform.localScale = new Vector3(1.00f, 1.09f, 1.00f);
        if (_bones.TryGetValue("足首D.R", out var footR) && footR.Transform != null)
            footR.Transform.localScale = new Vector3(1.00f, 1.09f, 1.00f);

        if (_bones.TryGetValue("上半身", out var spine) && spine.Transform != null)
            spine.Transform.localScale = new Vector3(1.11f, 0.96f, 1.08f);
        if (_bones.TryGetValue("上半身2", out var chest) && chest.Transform != null)
            chest.Transform.localScale = new Vector3(1.03f, 0.98f, 1.03f);
        if (_bones.TryGetValue("胸星盤1", out var chestGem) && chestGem.Transform != null)
            chestGem.Transform.localScale = new Vector3(1.20f, 1.22f, 1.15f);
        if (_bones.TryGetValue("首", out var neck) && neck.Transform != null)
            neck.Transform.localScale = new Vector3(0.92f, 0.92f, 0.92f);
        if (_bones.TryGetValue("頭", out var head) && head.Transform != null)
            head.Transform.localScale = new Vector3(1.13f, 1.29f, 1.15f);
        if (_bones.TryGetValue("目先.L", out var irisL) && irisL.Transform != null)
            irisL.Transform.localScale = new Vector3(1.07f, 1.16f, 1.0f);
        if (_bones.TryGetValue("目先.R", out var irisR) && irisR.Transform != null)
            irisR.Transform.localScale = new Vector3(1.07f, 1.16f, 1.0f);
    }

    public void ApplyVisualProfile(FuXuanVisualProfile profile)
    {
        if (profile == null) return;
        _armIdleSpreadOffsetDeg = profile.armIdleSpreadOffsetDeg;
        if (_bones.TryGetValue("足D.L", out var legL) && legL.Transform != null)
            legL.Transform.localScale = new Vector3(0.89f, profile.legHeightScale, 0.91f);
        if (_bones.TryGetValue("足D.R", out var legR) && legR.Transform != null)
            legR.Transform.localScale = new Vector3(0.89f, profile.legHeightScale, 0.91f);
        if (_bones.TryGetValue("頭", out var head) && head.Transform != null)
            head.Transform.localScale = new Vector3(profile.headScaleX, profile.headScaleY, profile.headScaleZ);
    }

    // 柔和整理前刘海，并将双马尾、侧发与后摆燕尾裙片舒展成接近 Live2D 立绘的柔和宽展廓形（在 SpringBone 绑定前执行）
    private void ApplyDesktopHairPose()
    {
        Vector3 lift = _modelRoot.TransformVector(_localCharUp * 0.0005f);
        foreach (string name in FringeRoots)
        {
            Transform fringe = FindRecursive(_modelRoot, name);
            if (fringe != null && fringe.parent != null)
                fringe.localPosition += fringe.parent.InverseTransformVector(lift);
        }

        Vector3 spreadAxis = _modelRoot.TransformDirection(Vector3.Cross(-_localCharUp, _localCharLeft));
        SpreadHairRoot("馬尾_0_1.L", spreadAxis, 9f);
        SpreadHairRoot("馬尾_0_1.R", -spreadAxis, 9f);
        SpreadHairRoot("側長髮_0_1.L", spreadAxis, 2f);
        SpreadHairRoot("側長髮_0_1.R", -spreadAxis, 2f);

        // 轻度舒展后摆紫色长燕尾裙片（避免僵硬大三角，呈现自然外扩燕尾）
        SpreadHairRoot("裙_0_6", spreadAxis, 5f);
        SpreadHairRoot("裙_0_7", spreadAxis, 8f);
        SpreadHairRoot("裙_0_8", spreadAxis, 8f);
        SpreadHairRoot("裙_0_9", spreadAxis, 5f);

        SpreadHairRoot("裙_0_14", -spreadAxis, 5f);
        SpreadHairRoot("裙_0_13", -spreadAxis, 8f);
        SpreadHairRoot("裙_0_12", -spreadAxis, 8f);
        SpreadHairRoot("裙_0_11", -spreadAxis, 5f);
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

    private void LateUpdate()
    {
        Step(Time.deltaTime);
    }

    public void Step(float rawDt)
    {
        if (_modelRoot == null || _bones.Count == 0) return;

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

        // 统一将角色校准向量变到当前世界方向
        Vector3 charFwd = _modelRoot.TransformDirection(_localCharForward).normalized;
        Vector3 charUp = _modelRoot.TransformDirection(_localCharUp).normalized;
        Vector3 armDownL = _modelRoot.TransformDirection(_localLeftArmLowerAxis).normalized;
        Vector3 armDownR = _modelRoot.TransformDirection(_localRightArmLowerAxis).normalized;

        // 解剖学标准角速度轴（使用 Cross 绝对消除左右手定则歧义）：
        // - legFwdAxis: +theta 使腿从 Down 向 charFwd（前）抬起
        Vector3 legFwdAxis = Vector3.Cross(Vector3.down, charFwd).normalized;
        if (legFwdAxis.sqrMagnitude < 1e-4f) legFwdAxis = _modelRoot.right;
        // - kneeBackAxis: +theta 使小腿从 Down 向 -charFwd（后）弯曲
        Vector3 kneeBackAxis = -legFwdAxis;
        // - leanFwdAxis: +theta 使上身从 Up 向 charFwd（前）倾
        Vector3 leanFwdAxis = Vector3.Cross(charUp, charFwd).normalized;
        if (leanFwdAxis.sqrMagnitude < 1e-4f) leanFwdAxis = legFwdAxis;

        float breath = Mathf.Sin(_idlePhase);
        float slowHeadSway = Mathf.Sin(_idlePhase * 0.55f);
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
        float doubleStride = Mathf.Abs(strideSin); // 每步 2 次轻微起伏，始终 >= 0 防穿地

        // 双腿前后摆幅与膝盖微曲（确保摆脚时抬膝、撑地时稳直）
        float legSwingDeg = 22f * _walkBlend * strideSin;
        float leftKneeBend = _walkBlend * Mathf.Max(0f, -strideCos) * 28f + landSquash * 16f;
        float rightKneeBend = _walkBlend * Mathf.Max(0f, strideCos) * 28f + landSquash * 16f;

        float airKickL = _airBlend * (Mathf.Sin(_idlePhase * 2.8f) * 14f - dragPitch * 0.55f);
        float airKickR = _airBlend * (Mathf.Sin(_idlePhase * 2.8f + Mathf.PI) * 14f - dragPitch * 0.55f);
        float airKnee = _airBlend * (22f + Mathf.Abs(dragRoll) * 0.6f);

        // 脚踝补偿保持鞋底近水平贴底，蹬地时微垫脚
        float leftAnkleDeg = (-legSwingDeg * 0.45f - leftKneeBend * 0.35f) * (1f - _airBlend) - _airBlend * 14f;
        float rightAnkleDeg = (legSwingDeg * 0.45f - rightKneeBend * 0.35f) * (1f - _airBlend) - _airBlend * 14f;

        // 躯干与头部姿态（待机抬头直视前上方，含柔和少女微摆重心）
        float hipYaw = _walkBlend * strideSin * 5.5f + slowHeadSway * 2.2f * (1f - _walkBlend) + 2.5f * idleBlend;
        float hipPitch = _walkBlend * 3.5f + landSquash * 6.5f - _wallHitPulse * 8f + dragPitch;
        float chestPitch = breath * 1.4f * (1f - _walkBlend * 0.5f) - clickWave * 3.5f - dragPitch * 0.35f;
        float headYaw = -hipYaw * 0.4f + _turnAngleTilt * 0.25f + slowHeadSway * 2.5f * idleBlend;
        float headPitch = 0.6f * idleBlend - breath * 0.9f + clickWave * 5.5f + _wallHitPulse * _wallHitSign * 6f - dragPitch * 0.45f;
        float headRoll = (1f - _walkBlend) * Mathf.Sin(_idlePhase * 0.38f) * 3.2f + clickWave * 6f - dragRoll * 0.45f;

        // 上肢：待机维持约 20° 柔和 A 字立绘轮廓（支持视觉配置热调臂展微偏）
        float armLowerBase = (31.5f - _armIdleSpreadOffsetDeg) + 2.5f * idleBlend;
        float armSwing = 16f * _walkBlend * strideSin;
        float airArmLift = _airBlend * (16f + Mathf.Abs(dragRoll) * 0.35f);
        float armBreath = breath * 1.4f * (1f - _walkBlend);
        float lowerDegL = armLowerBase - armBreath - airArmLift;
        float lowerDegR = armLowerBase - armBreath - airArmLift;

        // 1. 躯干与头部
        ApplyAxisRotations("腰", leanFwdAxis, hipPitch, charUp, hipYaw, charFwd, _turnAngleTilt * 0.18f + dragRoll * 0.65f);
        ApplyAxisRotations("下半身", leanFwdAxis, landSquash * 3.5f, charUp, -hipYaw * 0.3f, charFwd, dragRoll * 0.25f);
        ApplyAxisRotations("上半身", leanFwdAxis, breath * 0.8f - clickWave * 2f, charUp, 0f, charFwd, dragRoll * 0.25f);
        ApplyAxisRotations("上半身2", leanFwdAxis, chestPitch, charUp, -hipYaw * 0.35f, charFwd, dragRoll * 0.20f);
        ApplyAxisRotations("首", leanFwdAxis, headPitch * 0.4f, charUp, headYaw * 0.45f, charFwd, headRoll * 0.4f);
        ApplyAxisRotations("頭", leanFwdAxis, headPitch * 0.6f, charUp, headYaw * 0.55f, charFwd, headRoll * 0.6f);

        // 2. 双臂（对齐 Live2D 立绘优雅 A 字外展弧度，露肩花边袖与腰线充分展示）
        ApplyAxisRotations("肩.L", armDownL, -armBreath * 0.4f - airArmLift * 0.2f, charUp, 0f, charFwd, 0f);
        ApplyAxisRotations("肩.R", armDownR, -armBreath * 0.4f - airArmLift * 0.2f, charUp, 0f, charFwd, 0f);

        ApplyAxisRotations("腕.L", armDownL, lowerDegL, legFwdAxis, armSwing + 5f, charUp, 0f);
        ApplyAxisRotations("腕.R", armDownR, lowerDegR, legFwdAxis, -armSwing + 5f, charUp, 0f);

        // 背后袖摆（袖_0_1）与仙女飘带（袖飄帶_0_1）肩角补偿，随立绘自然舒展
        Vector3 leftSpreadAxis = Vector3.Cross(-charUp, _modelRoot.TransformDirection(_localCharLeft));
        float sleeveSpread = 8f * idleBlend;
        float ribbonSpread = 10f * idleBlend;
        ApplyAxisRotations("袖_0_1.L", armDownL, -lowerDegL * 0.88f, legFwdAxis, 10f - _walkBlend * 4f, leftSpreadAxis, sleeveSpread);
        ApplyAxisRotations("袖_0_1.R", armDownR, -lowerDegR * 0.88f, legFwdAxis, 10f - _walkBlend * 4f, -leftSpreadAxis, sleeveSpread);
        ApplyAxisRotations("袖飄帶_0_1.L", armDownL, -lowerDegL * 0.94f, legFwdAxis, 14f - _walkBlend * 5f, leftSpreadAxis, ribbonSpread);
        ApplyAxisRotations("袖飄帶_0_1.R", armDownR, -lowerDegR * 0.94f, legFwdAxis, 14f - _walkBlend * 5f, -leftSpreadAxis, ribbonSpread);

        // 手肘轻柔微曲，手腕自然落在裙摆两侧外缘
        ApplyAxisRotations("ひじ.L", legFwdAxis, 10f + Mathf.Max(0f, -armSwing) * 0.35f + clickWave * 10f + _airBlend * 8f, armDownL, 1f, charUp, 0f);
        ApplyAxisRotations("ひじ.R", legFwdAxis, 10f + Mathf.Max(0f, armSwing) * 0.35f + clickWave * 10f + _airBlend * 8f, armDownR, 1f, charUp, 0f);

        // 手指柔顺微弯
        foreach (string f in new[] { "人指１.L", "中指１.L", "薬指１.L", "小指１.L" })
            ApplyAxisRotations(f, armDownL, 14f, charUp, 0f, charFwd, 0f);
        foreach (string f in new[] { "人指１.R", "中指１.R", "薬指１.R", "小指１.R" })
            ApplyAxisRotations(f, armDownR, 14f, charUp, 0f, charFwd, 0f);

        // 3. 真实蒙皮腿骨链（legFwdAxis +deg = 腿前摆；kneeBackAxis +deg = 膝盖后弯）
        ApplyAxisRotations("足D.L", legFwdAxis, legSwingDeg + airKickL, armDownL, -2f, charFwd, dragLegTrail * 0.45f);
        ApplyAxisRotations("足D.R", legFwdAxis, -legSwingDeg + airKickR, armDownR, -2f, charFwd, dragLegTrail * 0.45f);

        ApplyAxisRotations("ひざD.L", kneeBackAxis, leftKneeBend + airKnee, charUp, 0f, charFwd, 0f);
        ApplyAxisRotations("ひざD.R", kneeBackAxis, rightKneeBend + airKnee, charUp, 0f, charFwd, 0f);

        ApplyAxisRotations("足首D.L", kneeBackAxis, leftAnkleDeg, charUp, 0f, charFwd, 0f);
        ApplyAxisRotations("足首D.R", kneeBackAxis, rightAnkleDeg, charUp, 0f, charFwd, 0f);

        // 垂直起伏（行走微抬 + 落地轻微缓冲），>= 0 确保脚底始终贴住或高于任务栏
        CurrentVerticalBounceMeters = Mathf.Max(0f, _walkBlend * doubleStride * 0.026f - landSquash * 0.008f);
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

        b.Transform.localRotation = delta * b.RestLocalRotation;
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
