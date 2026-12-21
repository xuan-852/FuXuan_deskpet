using UnityEngine;

namespace FuXuanPet.Core.M1
{
    [DefaultExecutionOrder(8)]
    public sealed class MicroLifeLayer : MonoBehaviour, IPoseLayer
    {
        private MicroLifeProfile _profile;
        private MicroLifeSignals _signals;
        private FuXuanExpressionController _expression;
        private FuXuanLookAtController _lookAt;
        private Transform _root;
        private Vector3 _localForward;
        private Vector3 _localUp;
        private int _blinkIndex;
        private bool _isolatedFromProbe;
        private MicroLifeOccupancy _occupancy;
        private bool _initialised;
        private bool _report;
        private MicroLifeOccupancy _lastReported;
        private int _lastDoubleBlink;
        private float _poseBreath, _poseArmBreath, _poseSway;
        public int Order => 8;

        public bool OwnsIdle => _initialised && !_isolatedFromProbe && _profile.enabledByDefault;

        public void Initialize(MicroLifeProfile profile, CharacterRigProfile rigProfile, Animator animator,
            SkinnedMeshRenderer skin, FuXuanExpressionController expression, FuXuanLookAtController lookAt,
            Vector3 localForward, Vector3 localUp)
        {
            _profile = profile;
            _root = transform;
            _expression = expression;
            _lookAt = lookAt;
            _localForward = localForward;
            _localUp = localUp;
            Transform leftEye = rigProfile.ResolveBone(animator, HumanBodyBones.LeftEye);
            Transform rightEye = rigProfile.ResolveBone(animator, HumanBodyBones.RightEye);
            _blinkIndex = rigProfile.ResolveMorph(skin, RigMorph.Blink);
            _initialised = animator != null && animator.GetBoneTransform(HumanBodyBones.Spine) != null &&
                _blinkIndex >= 0 && leftEye != null && rightEye != null;
            if (!_initialised) return;
            _lookAt.BindMicroLifeEyes(leftEye, rightEye);
            ResetSignals(null, false);
        }

        public bool ResetSignals(int? seed, bool report)
        {
            if (!_initialised) return false;
            _signals = new MicroLifeSignals(_profile, seed);
            _report = report;
            _lastDoubleBlink = 0;
            _lastReported = MicroLifeOccupancy.Free;
            if (_report) Debug.Log($"[M1.3] seed={_signals.Seed} blinkIndex={_blinkIndex}");
            return true;
        }

        public void BeginFrame(bool preserveProbe)
        {
            _isolatedFromProbe = preserveProbe;
            _expression?.SetMicroLifeBlinkOwner(OwnsIdle);
        }

        public void SetOccupancy(MicroLifeOccupancy occupancy) => _occupancy = occupancy;

        private void LateUpdate() => Step(Time.deltaTime);

        internal void Step(float dt)
        {
            if (_signals == null) return;
            _poseBreath = _poseArmBreath = _poseSway = 0f;
            bool active = OwnsIdle;
            if (_isolatedFromProbe)
            {
                _lookAt.SetMicroLifeEyeOffset(false, Vector2.zero);
                return;
            }

            MicroLifeOccupancy occupancy = _occupancy;
            if (_lookAt.HasExternalTarget)
                occupancy |= MicroLifeOccupancy.Gaze;
            _signals.Advance(dt, occupancy, active);
            float weight = Mathf.SmoothStep(0f, 1f, _signals.GlobalWeight);
            if (_report && occupancy != _lastReported)
            {
                Debug.Log($"[M1.3] occupancy={occupancy} eye={_signals.EyeWeight:F2} sway={_signals.SwayWeight:F2}");
                _lastReported = occupancy;
            }
            if (_report && _lastDoubleBlink != _signals.DoubleBlinkCount)
            {
                _lastDoubleBlink = _signals.DoubleBlinkCount;
                Debug.Log($"[M1.3] double-blink={_lastDoubleBlink} blinks={_signals.BlinkCount}");
            }

            _lookAt.SetMicroLifeEyeOffset(active || weight > 0f, _signals.EyeOffset * weight);
            if (weight <= 0f) return;
            _expression.PresentMicroLifeBlink(_blinkIndex, _signals.Blink * weight);
            _poseBreath = _signals.Breath * weight;
            _poseArmBreath = _signals.ArmBreath * weight;
            _poseSway = _signals.Sway * weight;
        }

        public void ApplyPose(PoseFrame frame)
        {
            if (frame == null || !_initialised) return;
            float breath = _poseBreath;
            float armBreath = _poseArmBreath;
            float sway = _poseSway;
            Vector3 up = _root.TransformDirection(_localUp).normalized;
            Vector3 front = _root.TransformDirection(_localForward).normalized;
            Vector3 pitch = Vector3.Cross(up, front).normalized;
            frame.AddWorldRotation(HumanBodyBones.Hips, front, sway * _profile.pelvisRollDegrees);
            frame.AddWorldRotation(HumanBodyBones.Spine, pitch, -breath * _profile.spinePitchDegrees);
            frame.AddWorldRotation(HumanBodyBones.Spine, front, sway * _profile.spineRollDegrees);
            frame.AddWorldRotation(HumanBodyBones.Chest, pitch, -breath * _profile.chestPitchDegrees);
            frame.AddWorldRotation(HumanBodyBones.Neck, pitch, breath * (_profile.spinePitchDegrees + _profile.chestPitchDegrees) * 0.55f);
            frame.AddWorldRotation(HumanBodyBones.LeftShoulder, front, -breath * _profile.shoulderLiftDegrees);
            frame.AddWorldRotation(HumanBodyBones.RightShoulder, front, breath * _profile.shoulderLiftDegrees);
            frame.AddWorldRotation(HumanBodyBones.LeftUpperArm, pitch, -armBreath * _profile.armFollowDegrees);
            frame.AddWorldRotation(HumanBodyBones.RightUpperArm, pitch, -armBreath * _profile.armFollowDegrees);
        }

        private void OnDisable()
        {
            _expression?.SetMicroLifeBlinkOwner(false);
            _lookAt?.SetMicroLifeEyeOffset(false, Vector2.zero);
        }
    }
}
