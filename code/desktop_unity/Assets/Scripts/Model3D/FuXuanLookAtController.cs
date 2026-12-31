using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3D 符玄分层延迟视线追踪（LookAt IK · 眼 → 头 → 胸）：
/// - 眼球（目.L / 目.R）最先响应（~0.055s），带极细微自然扫视微动；
/// - 颈与头部（首 40% + 頭 60%）滞后约 0.14s 柔和跟随，并伴随俏皮轻歪头；
/// - 上半身胸腔（上半身2 65% + 上半身 35%）滞后约 0.26s 轻微协同转向；
/// - 无鼠标注视时开启温柔的自主好奇扫视（偶尔轻瞥四周后自然看回用户）；
/// - 运行于 ExecutionOrder(12)，在基础/表演姿态（Order 5）之后、XPBD 头发裙摆物理（Order 20）之前叠加生效。
/// </summary>
[DefaultExecutionOrder(12)]
public class FuXuanLookAtController : MonoBehaviour, IPoseLayer
{
    private Transform _modelRoot;
    private Transform _spineBone;
    private Transform _chestBone;
    private Transform _neckBone;
    private Transform _headBone;
    private Transform _leftEyeBone;
    private Transform _rightEyeBone;

    private Quaternion _leftEyeRestLocal;
    private Quaternion _rightEyeRestLocal;
    private Vector3 _eyeUpInHead = Vector3.up, _eyeRightInHead = Vector3.right;

    // 角色解剖学基准方向（由 FuXuanProceduralMotion 校准注入）
    private Vector3 _localCharUp = Vector3.up;
    private Vector3 _localCharForward = Vector3.forward;

    private bool _hasExternalTarget;
    private Vector2 _externalTarget;
    private float _dampingWeight = 1f;

    // 自主好奇视线（无外部目标时启用）
    public bool enableAmbientCuriosity = true;
    private float _clock;
    private float _nextAmbientSwitchAt = 2.5f;
    private Vector2 _ambientTarget;
    private float _saccadeTimer;
    private Vector2 _saccadeOffset;

    // 三级延迟响应状态
    private Vector2 _eyeCurrent;
    private Vector2 _headDelayedInput;
    private Vector2 _headCurrent;
    private Vector2 _chestDelayedInput;
    private Vector2 _chestCurrent;

    public Vector2 CurrentEyeAnglesDeg { get; private set; }
    public Vector2 CurrentHeadAnglesDeg { get; private set; }
    public Vector2 CurrentChestAnglesDeg { get; private set; }
    public bool HasExternalTarget => _hasExternalTarget;
    public int Order => 12;
    private readonly Dictionary<Transform, Quaternion> _pendingRotations = new Dictionary<Transform, Quaternion>();
    private readonly Dictionary<Transform, Quaternion> _pendingDeltas = new Dictionary<Transform, Quaternion>();

    private bool _microLifeEyes;
    private Vector2 _microLifeEyeOffset;
    private Transform _microLifeLeftEye;
    private Transform _microLifeRightEye;
    private Quaternion _microLifeLeftRest;
    private Quaternion _microLifeRightRest;

    private bool _benchmarkEyeOwned;
    private bool _benchmarkSuppressBody;
    private Vector2 _benchmarkEyeDeg;
    private float _benchmarkWeight;

    public bool BenchmarkEyeOwned => _benchmarkEyeOwned;

    public void SetBenchmarkEyeOverride(bool owned, Vector2 degrees, bool suppressBody = true, float weight = 1f)
    {
        _benchmarkEyeOwned = owned;
        _benchmarkSuppressBody = owned && suppressBody;
        _benchmarkEyeDeg = owned ? degrees : Vector2.zero;
        _benchmarkWeight = owned ? Mathf.Clamp01(weight) : 0f;
    }

    internal void BindMicroLifeEyes(Transform leftEye, Transform rightEye)
    {
        _microLifeLeftEye = leftEye;
        _microLifeRightEye = rightEye;
        _microLifeLeftRest = leftEye.localRotation;
        _microLifeRightRest = rightEye.localRotation;
    }

    internal void SetMicroLifeEyeOffset(bool owned, Vector2 degrees)
    {
        _microLifeEyes = owned;
        _microLifeEyeOffset = degrees;
    }

    public void Initialize(GameObject modelRoot, FuXuanProceduralMotion proceduralMotion)
    {
        _modelRoot = modelRoot != null ? modelRoot.transform : null;
        if (_modelRoot == null) return;

        if (proceduralMotion != null)
        {
            _localCharUp = proceduralMotion.LocalCharacterUp;
            _localCharForward = proceduralMotion.LocalCharacterForward;
        }

        _eyeUpInHead = Vector3.up;
        _eyeRightInHead = Vector3.right;
        _spineBone = FindRecursive(_modelRoot, "上半身");
        _chestBone = FindRecursive(_modelRoot, "上半身2");
        _neckBone = FindRecursive(_modelRoot, "首");
        _headBone = FindRecursive(_modelRoot, "頭");
        _leftEyeBone = FindRecursive(_modelRoot, "目.L");
        _rightEyeBone = FindRecursive(_modelRoot, "目.R");

        if (_leftEyeBone != null) _leftEyeRestLocal = _leftEyeBone.localRotation;
        if (_rightEyeBone != null) _rightEyeRestLocal = _rightEyeBone.localRotation;

        _clock = 0f;
        _nextAmbientSwitchAt = 3.0f;
        _ambientTarget = Vector2.zero;
        _eyeCurrent = Vector2.zero;
        _headDelayedInput = Vector2.zero;
        _headCurrent = Vector2.zero;
        _chestDelayedInput = Vector2.zero;
        _chestCurrent = Vector2.zero;
    }

    // Explicit role adapter. The existing named rig keeps its original axes.
    // A humanoid FBX can use arbitrary joint names and arbitrary local axes.
    public bool BindHumanoidGaze(Animator rig)
    {
        if (!rig || rig.transform != _modelRoot || !rig.isHuman) return false;
        var head = rig.GetBoneTransform(HumanBodyBones.Head);
        var left = rig.GetBoneTransform(HumanBodyBones.LeftEye);
        var right = rig.GetBoneTransform(HumanBodyBones.RightEye);
        if (!head || !left || !right || left == right ||
            !left.IsChildOf(head) || !right.IsChildOf(head)) return false;
        Vector3 up = _modelRoot.TransformDirection(_localCharUp).normalized;
        Vector3 lateral = Vector3.Cross(up, _modelRoot.TransformDirection(_localCharForward)).normalized;
        if (up.sqrMagnitude < .9f || lateral.sqrMagnitude < .9f) return false;
        _spineBone = rig.GetBoneTransform(HumanBodyBones.Spine);
        _chestBone = rig.GetBoneTransform(HumanBodyBones.Chest);
        _neckBone = rig.GetBoneTransform(HumanBodyBones.Neck);
        _headBone = head;
        _leftEyeBone = left;
        _rightEyeBone = right;
        _leftEyeRestLocal = left.localRotation;
        _rightEyeRestLocal = right.localRotation;
        _eyeUpInHead = head.InverseTransformDirection(up);
        _eyeRightInHead = head.InverseTransformDirection(lateral);
        return true;
    }

    private bool _screenObservation;
    private bool _screenHeadTracks;
#if UNITY_EDITOR || FX_DAILY
    private float _nearElevation, _nearFollow;
    private int _r32Frame = -1;
    private Vector2 _r32Eye, _r32Head;

    // A small residual for this owner's current target only. Keep both the
    // pose layer and the angles reported to M22 on the same corrected values.
    internal void SetR32Assist(Vector2 eye, Vector2 head)
    {
        _r32Frame = Time.frameCount;
        _r32Eye = eye;
        _r32Head = head;
    }

    // A close target below the eyeline can exceed the normal screen gaze
    // cone. Only extend the head component, preserving eye and torso limits.
    internal void SetNearElevation(float downDegrees)
    {
        _nearElevation = Mathf.Clamp(downDegrees - 19.2f, 0, 10f);
    }
#endif
    private Vector2 _idleEyeOffset, _idleEyeCurrent, _travelLook;

    internal void SetIdleEyeOffset(Vector2 degrees) => _idleEyeOffset = degrees;
    internal void SetTravelLook(Vector2 normalizedTarget) => _travelLook = normalizedTarget;

    internal void SetScreenObservation(Vector2? target, bool headTracks)
    {
#if UNITY_EDITOR || FX_DAILY
        _nearElevation = 0;
#endif
        if (!target.HasValue && !_screenObservation) return;
        _screenObservation = target.HasValue;
        _screenHeadTracks = headTracks;
        SetGazeTarget(target?.x, target?.y);
    }

    public void SetGazeTarget(float? targetX, float? targetY)
    {
#if UNITY_EDITOR || FX_DAILY
        _r32Frame = -1;
#endif
        if (targetX.HasValue || targetY.HasValue)
        {
            _hasExternalTarget = true;
            _externalTarget = new Vector2(
                Mathf.Clamp(targetX ?? 0f, -1f, 1f),
                Mathf.Clamp(targetY ?? 0f, -1f, 1f)
            );
        }
        else
        {
            _hasExternalTarget = false;
            _externalTarget = Vector2.zero;
        }
    }

    /// <summary>
    /// 设置视线追踪的全局权重（待机=1.0，行走=0.45，全身舞蹈/拖拽=0.22）。
    /// </summary>
    public void SetDampingWeight(float weight)
    {
        _dampingWeight = Mathf.Clamp01(weight);
    }

    private void LateUpdate()
    {
        Step(Time.deltaTime);
    }

    public void Step(float rawDt)
    {
        if (_modelRoot == null || _headBone == null) return;
        _pendingRotations.Clear();
        _pendingDeltas.Clear();

        float dt = Mathf.Clamp(rawDt > 0f ? rawDt : 0.016f, 0.001f, 0.05f);
        _clock += dt;

        Vector2 target = _microLifeEyes
            ? (_hasExternalTarget ? _externalTarget : Vector2.zero)
            : EvaluateDesiredTarget(dt);
        if (!_hasExternalTarget && _travelLook != Vector2.zero) target = _travelLook;
        Vector2 desired = target * _dampingWeight;
        Vector2 legacySaccade = _microLifeEyes || _screenObservation ? Vector2.zero : _saccadeOffset;

        Vector2 eyeTarget = desired + legacySaccade * _dampingWeight;
        Vector2 headTarget = _screenObservation && !_screenHeadTracks ? Vector2.zero : desired;
#if UNITY_EDITOR || FX_DAILY
        // Feed the existing lag filters. Losing this target immediately
        // invalidates its measurement without snapping the neck to neutral.
        if (_r32Frame == Time.frameCount && _screenObservation && _hasExternalTarget && !_benchmarkEyeOwned)
        {
            float weight = _dampingWeight * Mathf.Clamp01(2f * _externalTarget.magnitude);
            eyeTarget.x = Mathf.Clamp(eyeTarget.x + _r32Eye.x * weight / 11f, -1, 1);
            eyeTarget.y = Mathf.Clamp(eyeTarget.y + _r32Eye.y * weight / 7.5f, -1, 1);
            if (_screenHeadTracks)
            {
                headTarget.x += _r32Head.x * weight / 13.5f;
                headTarget.y += _r32Head.y * weight / 8.5f;
            }
        }
#endif
        // Stage 1: 眼球最先到位（时间常数 ~0.055s）
        float eyeAlpha = 1f - Mathf.Exp(-18.5f * dt);
        _eyeCurrent = Vector2.Lerp(_eyeCurrent, eyeTarget, eyeAlpha);
        Vector2 idleEyeTarget = _hasExternalTarget || _screenObservation ? Vector2.zero : _idleEyeOffset;
        _idleEyeCurrent = Vector2.Lerp(_idleEyeCurrent, idleEyeTarget, eyeAlpha);

        // Stage 2: 头部二阶延迟跟随（滞后 ~0.14s）
        float headLagAlpha = 1f - Mathf.Exp(-9.5f * dt);
        _headDelayedInput = Vector2.Lerp(_headDelayedInput, headTarget, headLagAlpha);
        float headFollowAlpha = 1f - Mathf.Exp(-7.2f * dt);
        _headCurrent = Vector2.Lerp(_headCurrent, _headDelayedInput, headFollowAlpha);

        // Stage 3: 胸腔最缓跟随（滞后 ~0.26s）
        float chestLagAlpha = 1f - Mathf.Exp(-5.5f * dt);
        _chestDelayedInput = Vector2.Lerp(_chestDelayedInput, _headDelayedInput, chestLagAlpha);
        float chestFollowAlpha = 1f - Mathf.Exp(-4.2f * dt);
        _chestCurrent = Vector2.Lerp(_chestCurrent, _chestDelayedInput, chestFollowAlpha);

        // 屏幕坐标约定：targetX > 0 表示目标在角色右侧（屏幕右），targetY > 0 表示目标偏下
        float eyeYaw = _eyeCurrent.x * 11.0f + _idleEyeCurrent.x * _dampingWeight;
        float eyePitch = _eyeCurrent.y * 7.5f + _idleEyeCurrent.y * _dampingWeight;
        float headYaw = _headCurrent.x * 13.5f;
        float headPitch = _headCurrent.y * 8.5f;
#if UNITY_EDITOR || FX_DAILY
        float extra = _screenObservation && _screenHeadTracks && !_benchmarkEyeOwned ? _nearElevation : 0;
        _nearFollow = Mathf.Lerp(_nearFollow, extra, headFollowAlpha);
        headPitch += Mathf.Max(0, _headCurrent.y) * _nearFollow;
#endif
        float headRoll = -_headCurrent.x * 3.4f; // 看向侧边时自然微歪头
        float chestYaw = _chestCurrent.x * 6.2f;
        float chestPitch = _chestCurrent.y * 3.2f;

        if (_microLifeEyes)
        {
            eyeYaw += _microLifeEyeOffset.x * _dampingWeight;
            eyePitch += _microLifeEyeOffset.y * _dampingWeight;
        }
        if (_benchmarkEyeOwned)
        {
            eyeYaw = Mathf.Lerp(eyeYaw, _benchmarkEyeDeg.x, _benchmarkWeight);
            eyePitch = Mathf.Lerp(eyePitch, _benchmarkEyeDeg.y, _benchmarkWeight);
            if (_benchmarkSuppressBody)
            {
                float ordinaryWeight = 1f - _benchmarkWeight;
                headYaw *= ordinaryWeight;
                headPitch *= ordinaryWeight;
                headRoll *= ordinaryWeight;
                chestYaw *= ordinaryWeight;
                chestPitch *= ordinaryWeight;
            }
        }
        CurrentEyeAnglesDeg = new Vector2(eyeYaw, eyePitch);
        CurrentHeadAnglesDeg = new Vector2(headYaw, headPitch);
        CurrentChestAnglesDeg = new Vector2(chestYaw, chestPitch);

        Vector3 charUp = _modelRoot.TransformDirection(_localCharUp).normalized;
        Vector3 charFwd = _modelRoot.TransformDirection(_localCharForward).normalized;
        Vector3 pitchAxis = Vector3.Cross(charUp, charFwd).normalized;
        if (pitchAxis.sqrMagnitude < 1e-4f) pitchAxis = _modelRoot.right;

        // 叠加到基础姿态之上（不覆盖走路/表情动作，由胸→颈→头→眼逐层传播）
        AdditiveRotation(_spineBone, charUp, chestYaw * 0.35f, pitchAxis, chestPitch * 0.35f, charFwd, 0f);
        AdditiveRotation(_chestBone, charUp, chestYaw * 0.65f, pitchAxis, chestPitch * 0.65f, charFwd, 0f);
        AdditiveRotation(_neckBone, charUp, headYaw * 0.40f, pitchAxis, headPitch * 0.40f, charFwd, headRoll * 0.35f);
        AdditiveRotation(_headBone, charUp, headYaw * 0.60f, pitchAxis, headPitch * 0.60f, charFwd, headRoll * 0.65f);

        // 眼球相对 RestLocal 旋转（避免每帧累积，始终贴合最新头部朝向）
        bool useMicroLifeRefs = _microLifeEyes;
        PoseEyeFromRest(useMicroLifeRefs ? _microLifeLeftEye : _leftEyeBone,
            useMicroLifeRefs ? _microLifeLeftRest : _leftEyeRestLocal, eyeYaw, eyePitch);
        PoseEyeFromRest(useMicroLifeRefs ? _microLifeRightEye : _rightEyeBone,
            useMicroLifeRefs ? _microLifeRightRest : _rightEyeRestLocal, eyeYaw, eyePitch);
    }

    public void ApplyPose(PoseFrame frame)
    {
        if (frame == null) return;
        foreach (KeyValuePair<Transform, Quaternion> rotation in _pendingRotations)
            frame.SetRotation(rotation.Key, rotation.Value);
        foreach (KeyValuePair<Transform, Quaternion> delta in _pendingDeltas)
        {
            if (frame.TryGetHumanBodyBone(delta.Key, out HumanBodyBones bone))
                frame.AdditiveRotation(bone, delta.Value);
        }
    }

    private Vector2 EvaluateDesiredTarget(float dt)
    {
        // 微扫视（每 1.6~3.2s 轻跳一次极小幅度，让瞳孔有真实生命感）
        _saccadeTimer -= dt;
        if (_saccadeTimer <= 0f)
        {
            _saccadeTimer = UnityEngine.Random.Range(1.5f, 3.1f);
            _saccadeOffset = new Vector2(
                UnityEngine.Random.Range(-0.045f, 0.045f),
                UnityEngine.Random.Range(-0.03f, 0.03f)
            );
        }

        if (_hasExternalTarget)
            return _externalTarget;

        if (!enableAmbientCuriosity)
            return Vector2.zero;

        if (_clock >= _nextAmbientSwitchAt)
        {
            // 65% 概率回到温柔注视用户，35% 概率好奇轻瞥四周
            if (_ambientTarget.sqrMagnitude > 0.04f || UnityEngine.Random.value < 0.55f)
            {
                _ambientTarget = Vector2.zero;
                _nextAmbientSwitchAt = _clock + UnityEngine.Random.Range(2.8f, 5.4f);
            }
            else
            {
                _ambientTarget = new Vector2(
                    UnityEngine.Random.Range(-0.55f, 0.55f),
                    UnityEngine.Random.Range(-0.28f, 0.18f)
                );
                _nextAmbientSwitchAt = _clock + UnityEngine.Random.Range(1.3f, 2.5f);
            }
        }

        return _ambientTarget;
    }

    private void AdditiveRotation(
        Transform bone,
        Vector3 worldYawAxis, float yawDeg,
        Vector3 worldPitchAxis, float pitchDeg,
        Vector3 worldRollAxis, float rollDeg)
    {
        if (bone == null || bone.parent == null) return;
        if (Mathf.Abs(yawDeg) < 0.005f && Mathf.Abs(pitchDeg) < 0.005f && Mathf.Abs(rollDeg) < 0.005f)
            return;

        Transform p = bone.parent;
        Quaternion delta = Quaternion.identity;
        if (Mathf.Abs(rollDeg) > 0.005f)
            delta = Quaternion.AngleAxis(rollDeg, p.InverseTransformDirection(worldRollAxis)) * delta;
        if (Mathf.Abs(pitchDeg) > 0.005f)
            delta = Quaternion.AngleAxis(pitchDeg, p.InverseTransformDirection(worldPitchAxis)) * delta;
        if (Mathf.Abs(yawDeg) > 0.005f)
            delta = Quaternion.AngleAxis(yawDeg, p.InverseTransformDirection(worldYawAxis)) * delta;

        Quaternion baseline = _pendingDeltas.TryGetValue(bone, out Quaternion pending)
            ? pending : Quaternion.identity;
        _pendingDeltas[bone] = delta * baseline;
    }

    private void PoseEyeFromRest(Transform eye, Quaternion restLocal, float yawDeg, float pitchDeg)
    {
        if (eye == null || eye.parent == null || _headBone == null) return;
        Vector3 localUp = eye.parent.InverseTransformDirection(_headBone.TransformDirection(_eyeUpInHead));
        Vector3 localRight = eye.parent.InverseTransformDirection(_headBone.TransformDirection(_eyeRightInHead));
        _pendingRotations[eye] = Quaternion.AngleAxis(yawDeg, localUp)
                               * Quaternion.AngleAxis(pitchDeg, localRight)
                               * restLocal;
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
