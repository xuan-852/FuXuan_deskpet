#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    static readonly bool R32ActingEnabled =
        System.Environment.GetEnvironmentVariable("FX_R32_ACTING") != "0";
    R32Acting _r32Acting;
    Transform _r32Left, _r32Right, _r32Head;
    Vector3 _r32LeftAxis, _r32RightAxis, _r32Point;
    int _r32Blink = -1, _r32AimFrame = -1;

    // As in H23Attention, calibrate against the imported rest pose, before
    // locomotion owns the rig. An eyeball bone need not face local +Z.
    void BindR32Acting()
    {
        ResetR32Acting();
        _r32Blink = -1;
        if (!R32ActingEnabled || _bodyPoseCommit == null || _animator == null || !_animator.isHuman ||
            _meshRenderer == null || _meshRenderer.sharedMesh == null) return;
        _r32Left = _animator.GetBoneTransform(H.LeftEye);
        _r32Right = _animator.GetBoneTransform(H.RightEye);
        _r32Head = _animator.GetBoneTransform(H.Head);
        if (!_r32Left || !_r32Right || !_r32Head) return;
        Vector3 front = _bodyPoseCommit.transform.rotation * _proceduralMotion.LocalCharacterForward;
        _r32LeftAxis = Quaternion.Inverse(_r32Left.rotation) * front;
        _r42HeadAxis = Quaternion.Inverse(_r32Head.rotation) * front;
        _r32RightAxis = Quaternion.Inverse(_r32Right.rotation) * front;
        _r32Blink = _meshRenderer.sharedMesh.GetBlendShapeIndex("まばたき");
    }

    void ResetR32Acting()
    {
        _r32Acting = default;
        _r32Point = default;
        _r32AimFrame = -1;
    }

    bool R32CanAttend => R32ActingEnabled && R32DailyActive && _r32Blink >= 0 &&
        _r32Left && _r32Right && _r32Head && _meshRenderer && _lifeEnabled && M17Active &&
        !_m18Cancel && !_m18Flow && !_m17Call && !_lifeQuiet && !_desktopGrab &&
        !M17Walking && _m17Sense != null && !_m17Sense.IsSuppressed && !_m17Sense.IsAway && !SoulBridgeEnabled &&
        _pet != null && !_pet.isDragging && !_pet.isPaused && _lookAtController != null &&
        _expressionController != null && _expressionController.ActiveExpression == "neutral" &&
        !DailyUserActive && !DialogueActive && !ScreenOwnsPose && !_motion.HasPhysicalControl &&
        !_bodyPoseCommit.PresentingSeed && !_lookAtController.BenchmarkEyeOwned &&
        _screenAttention.CurrentControl.Authority == ControlAuthority.Autonomous &&
        _m22Focus == _m18Plan.Look && R32Acting.Accepts(_m18Plan);

    // The original M18 point is passed before any 2D saturation. Never ask
    // for another sensor sample or create a target while the owner is idle.
    void AimR32Acting(Vector3 toward)
    {
        if (_m22AimFrame != Time.frameCount || !R32CanAttend)
        {
            ResetR32Acting();
            return;
        }
        _r32Point = _r32Head.position + toward;
        _r32AimFrame = Time.frameCount;
        if (_r32Acting.Fresh(Time.frameCount, _m22AimEpoch, _m18Plan, Time.unscaledDeltaTime))
            _lookAtController.SetR32Assist(_r32Acting.Eye, _r32Acting.Head);
    }

    // Only called by ObserveM18 after BodyPoseCommit has accepted this
    // locomotion pose. MicroLife blinks are visible on the mesh at this point.
    void ObserveR32Acting(long epoch)
    {
        if (_r32AimFrame != Time.frameCount || !R32CanAttend)
        {
            ResetR32Acting();
            return;
        }
        Vector3 ray = (_r32Left.rotation * _r32LeftAxis + _r32Right.rotation * _r32RightAxis).normalized;
        Vector3 origin = .5f * (_r32Left.position + _r32Right.position);
        float response = Mathf.Max(_welcomed, Mathf.Max(_lifeExpression.Offer, _lifeExpression.Priority));
        _r32Acting.Observe(Time.frameCount, epoch, _m18Plan, ray, (_r32Point - origin).normalized,
            _meshRenderer.GetBlendShapeWeight(_r32Blink), _lifeExpression.Smile, response,
            _expressionController.GetBlendShapeCurrentWeight("口角上げ"), Time.unscaledDeltaTime);
        _r32Point = default;
    }

    // Modify the existing daily composer's inputs. It retains ownership of
    // all morph writes, blink, speech and immediate user reactions.
    void ComposeR32Acting(float[] w)
    {
        if (!R32CanAttend || !_r32Acting.Fresh(Time.frameCount, _screenAttention.CurrentControl.Epoch,
            _m18Plan, Time.unscaledDeltaTime)) return;
        var f = _lifeExpression;
        float room = (1 - f.Startle) * (1 - f.Priority) * (1 - f.Concern) * (1 - f.Tired) *
            (1 - _reserved) * (1 - _welcomed) * (1 - Mathf.InverseLerp(12, 55, w[19]));
        float lift = _r32Acting.Lift * room;
        w[1] = Mathf.Max(w[1], 36 * lift);
        w[3] = Mathf.Max(w[3], 41 * lift);
        w[5] *= 1 - .44f * lift;
        w[17] *= 1 - .35f * lift;
        float upper = _r32Acting.UpperEase * room;
        float mouth = _r32Acting.MouthEase * room;
        w[6] *= 1 - upper;
        w[12] *= 1 - upper;
        w[18] *= 1 - upper;
        w[7] -= Mathf.Min(Mathf.Max(0, w[7] - 24), 58 * mouth);
        w[10] *= 1 - mouth;
        w[15] *= 1 - mouth;
    }
}
#endif
