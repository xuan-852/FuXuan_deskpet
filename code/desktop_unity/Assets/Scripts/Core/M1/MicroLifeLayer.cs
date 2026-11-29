using UnityEngine;

namespace FuXuanPet.Core.M1
{
    [DefaultExecutionOrder(8)]
    public sealed class MicroLifeLayer : MonoBehaviour
    {
        private struct BasePose
        {
            public Transform Bone;
            private Vector3 _position;
            private Quaternion _rotation;

            public void Capture()
            {
                if (Bone == null) return;
                _position = Bone.localPosition;
                _rotation = Bone.localRotation;
            }

            public void Restore()
            {
                if (Bone != null) Bone.SetLocalPositionAndRotation(_position, _rotation);
            }
        }

        private static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest,
            HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg
        };

        private const int Hips = 0, Spine = 1, Chest = 2, LeftShoulder = 3, RightShoulder = 4,
            LeftArm = 5, RightArm = 6, LeftThigh = 7, RightThigh = 8;

        private readonly BasePose[] _base = new BasePose[Bones.Length];
        private MicroLifeProfile _profile;
        private MicroLifeSignals _signals;
        private FuXuanExpressionController _expression;
        private FuXuanLookAtController _lookAt;
        private Transform _root;
        private Vector3 _localForward;
        private Vector3 _localUp;
        private int _blinkIndex;
        private bool _poseApplied;
        private bool _isolatedFromProbe;
        private MicroLifeOccupancy _occupancy;
        private bool _initialised;
        private bool _report;
        private MicroLifeOccupancy _lastReported;
        private int _lastDoubleBlink;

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
            for (int i = 0; i < Bones.Length; i++)
                _base[i].Bone = rigProfile.ResolveBone(animator, Bones[i]);

            Transform leftEye = rigProfile.ResolveBone(animator, HumanBodyBones.LeftEye);
            Transform rightEye = rigProfile.ResolveBone(animator, HumanBodyBones.RightEye);
            _blinkIndex = rigProfile.ResolveMorph(skin, RigMorph.Blink);
            _initialised = _base[Spine].Bone != null && _blinkIndex >= 0 && leftEye != null && rightEye != null;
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
            RestoreBasePose();
            _isolatedFromProbe = preserveProbe;
            _expression?.SetMicroLifeBlinkOwner(OwnsIdle);
        }

        public void SetOccupancy(MicroLifeOccupancy occupancy) => _occupancy = occupancy;

        private void LateUpdate()
        {
            if (_signals == null) return;
            bool active = OwnsIdle;
            if (_isolatedFromProbe)
            {
                _lookAt.SetMicroLifeEyeOffset(false, Vector2.zero);
                return;
            }

            MicroLifeOccupancy occupancy = _occupancy;
            if (_lookAt.HasExternalTarget)
                occupancy |= MicroLifeOccupancy.Gaze;
            _signals.Advance(Time.deltaTime, occupancy, active);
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
            ApplyBody(_signals.Breath * weight, _signals.ArmBreath * weight, _signals.Sway * weight);
        }

        private void ApplyBody(float breath, float armBreath, float sway)
        {
            for (int i = 0; i < _base.Length; i++) _base[i].Capture();
            _poseApplied = true;
            Vector3 up = _root.TransformDirection(_localUp).normalized;
            Vector3 front = _root.TransformDirection(_localForward).normalized;
            Vector3 pitch = Vector3.Cross(up, front).normalized;

            Transform leftLeg = _base[LeftThigh].Bone;
            Transform rightLeg = _base[RightThigh].Bone;
            if (leftLeg != null && rightLeg != null && sway != 0f)
            {
                // Counter-transform the two leg roots to preserve the base animation's entire support chain.
                var left = new Pose(leftLeg.position, leftLeg.rotation);
                var right = new Pose(rightLeg.position, rightLeg.rotation);
                Rotate(Hips, front, sway * _profile.pelvisRollDegrees);
                leftLeg.SetPositionAndRotation(left.position, left.rotation);
                rightLeg.SetPositionAndRotation(right.position, right.rotation);
            }

            Rotate(Spine, pitch, -breath * _profile.spinePitchDegrees);
            Rotate(Spine, front, sway * _profile.spineRollDegrees);
            Rotate(Chest, pitch, -breath * _profile.chestPitchDegrees);
            Rotate(LeftShoulder, front, -breath * _profile.shoulderLiftDegrees);
            Rotate(RightShoulder, front, breath * _profile.shoulderLiftDegrees);
            Rotate(LeftArm, pitch, -armBreath * _profile.armFollowDegrees);
            Rotate(RightArm, pitch, -armBreath * _profile.armFollowDegrees);
        }

        private void Rotate(int slot, Vector3 axis, float degrees)
        {
            Transform bone = _base[slot].Bone;
            if (bone != null)
                bone.rotation = Quaternion.AngleAxis(degrees, axis) * bone.rotation;
        }

        private void RestoreBasePose()
        {
            if (!_poseApplied) return;
            for (int i = 0; i < _base.Length; i++) _base[i].Restore();
            _poseApplied = false;
        }

        private void OnDisable()
        {
            RestoreBasePose();
            _expression?.SetMicroLifeBlinkOwner(false);
            _lookAt?.SetMicroLifeEyeOffset(false, Vector2.zero);
        }
    }
}
