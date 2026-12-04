using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Animation-side presentation adapter. The host applies Translation and
    // Yaw from the chunk via its own body and stage owner before Present().
    public sealed class ActionChunkBridge : IPoseSource
    {
        private readonly Animator _animator;
        private readonly CharacterRigProfile _rig;
        private readonly MotionBrainProfile _options;
        private HumanBodyBones[] _joints;
        private PoseFrame _boundFrame;
        private readonly SupportFoot[] _support =
        {
            new SupportFoot(0, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
            new SupportFoot(1, HumanBodyBones.RightFoot, HumanBodyBones.RightToes)
        };
        public IActionChunkSource Source { get; private set; }

        public ActionChunkBridge(Animator animator, CharacterRigProfile rig, MotionBrainProfile options)
        {
            _animator = animator;
            _rig = rig;
            _options = options;
        }

        public bool TryEnableConfigured(float facing)
        {
            if (!_options.enableMotionMatching) return false;
            TextAsset bytes = Resources.Load<TextAsset>(_options.databaseResource);
            if (bytes == null) return false;
            SwitchTo(new MotionMatchingProvider(MotionDatabase.Load(bytes.bytes), _options), facing);
            return true;
        }

        public void SwitchTo(IActionChunkSource replacement, float facing)
        {
            ActionChunk outgoing = Source?.Current;
            if (replacement == null)
            {
                Source = null;
                return;
            }
            replacement.Seed(outgoing, facing);
            HumanBodyBones[] joints = replacement.Current.Bones;
            if (outgoing == null || !SameChannels(joints, outgoing.Bones))
                Bind(joints);
            Source = replacement;
        }

        private static bool SameChannels(HumanBodyBones[] a, HumanBodyBones[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private void Bind(HumanBodyBones[] joints)
        {
            for (int i = 0; i < joints.Length; i++)
            {
                Transform transform = _rig.ResolveBone(_animator, joints[i]);
                if (transform == null) throw new InvalidOperationException($"Missing rig role {joints[i]}.");
            }
            _joints = (HumanBodyBones[])joints.Clone();
            foreach (SupportFoot foot in _support) foot.Reset();
        }

        public void AdvanceFootLocks(PoseFrame frame, Pose root, float dt)
        {
            ActionChunk chunk = Source?.Current;
            if (chunk == null || !_options.pinSupportFeet) return;
            frame.CaptureRestPose();
            frame.SetRootPose(root.position, root.rotation);
            foreach (SupportFoot foot in _support) foot.CalibrateSole(frame);
            WriteSample(frame, chunk);
            bool doubleSupport = (chunk.FootContact & 3) == 3;
            float facing = root.rotation.eulerAngles.y;
            for (int foot = 0; foot < _support.Length; foot++)
                _support[foot].Advance(frame, (chunk.FootContact & (1 << foot)) != 0,
                    doubleSupport, facing, dt, _options.footPinFade);
        }

        public void WritePose(PoseFrame frame)
        {
            ActionChunk chunk = Source?.Current;
            if (chunk == null) return;
            WriteSample(frame, chunk);
            if (!_options.pinSupportFeet) return;
            Quaternion rootRotation = frame.HasRootPose ? frame.RootWorldRotation : _animator.transform.rotation;
            foreach (SupportFoot foot in _support)
                foot.Apply(frame, rootRotation, _options.maxFootCorrection, _options.maxPlantedSoleTilt,
                    _options.maxLateralSoleTilt);
        }

        private void WriteSample(PoseFrame frame, ActionChunk chunk)
        {
            for (int i = 0; i < _joints.Length; i++) frame.SetRotation(_joints[i], chunk.Rotations[i]);
            frame.HipsLocalPosition = chunk.Hips;
            frame.RootDelta = chunk.Translation;
            frame.YawDelta = chunk.YawDelta;
            frame.LeftFootContact = (chunk.FootContact & 1) != 0 ? 1f : 0f;
            frame.RightFootContact = (chunk.FootContact & 2) != 0 ? 1f : 0f;
        }

        public void BindFrame(PoseFrame frame) => _boundFrame = frame;

        public void ResumeVisiblePose(float facing) => ResumeVisiblePose(facing, 0);

        public void ResumeVisiblePose(float facing, byte footContact)
        {
            if (_boundFrame != null)
            {
                _boundFrame.CaptureVisiblePose();
                SeedVisiblePose(_boundFrame, facing, footContact);
                return;
            }
            var pose = Source.Current;
            pose.FootContact = footContact;
            Source.Seed(pose, facing);
            foreach (var foot in _support) foot.Reset();
        }

        public void SeedVisiblePose(PoseFrame frame, float facing) => SeedVisiblePose(frame, facing, 0);

        public void SeedVisiblePose(PoseFrame frame, float facing, byte footContact)
        {
            if (Source == null || frame == null) return;
            ActionChunk seed = Source.Current;
            for (int i = 0; i < _joints.Length; i++) seed.Rotations[i] = frame.GetRotation(_joints[i]);
            seed.Hips = frame.HipsLocalPosition;
            seed.Translation = Vector3.zero;
            seed.Yaw = facing;
            seed.FootContact = footContact;
            Source.Seed(seed, facing);
            foreach (var foot in _support) foot.Reset();
        }

        public void RebaseSupports(Vector3 shift)
        {
            foreach (var foot in _support) foot.Shift(shift);
        }

        private sealed class SupportFoot
        {
            private readonly int _side;
            private readonly HumanBodyBones _ankle, _toe;
            private bool _planted;
            private Vector3 _anchor, _soleUp, _soleForward;
            private float _anchorFacing, _weight;

            public SupportFoot(int side, HumanBodyBones ankle, HumanBodyBones toe)
            {
                _side = side;
                _ankle = ankle;
                _toe = toe;
            }

            public void CalibrateSole(PoseFrame frame)
            {
                if (_soleUp != Vector3.zero || !frame.HasBone(_ankle)) return;
                Quaternion local = Quaternion.Inverse(frame.WorldRotation(_ankle));
                _soleUp = local * Vector3.up;
                Vector3 forward = frame.RootWorldRotation * Vector3.forward;
                if (frame.HasBone(_toe))
                {
                    Vector3 toToe = frame.WorldMatrix(_toe).GetColumn(3) - frame.WorldMatrix(_ankle).GetColumn(3);
                    forward = Vector3.ProjectOnPlane(toToe, Vector3.up);
                    if (forward.sqrMagnitude < 1e-6f) forward = frame.RootWorldRotation * Vector3.forward;
                }
                _soleForward = local * forward.normalized;
            }

            public void Advance(PoseFrame frame, bool contact, bool doubleSupport, float facing, float dt, float fade)
            {
                if (!frame.HasBone(_ankle)) return;
                if (contact && !_planted)
                {
                    _anchor = frame.WorldMatrix(_ankle).GetColumn(3);
                    _anchorFacing = facing;
                    _weight = 0;
                }
                if (doubleSupport)
                    _anchorFacing = Mathf.LerpAngle(_anchorFacing, facing, 1f - Mathf.Exp(-dt / fade));
                _planted = contact;
                _weight = Mathf.MoveTowards(_weight, contact ? 1 : 0, dt / fade);
            }

            public void Apply(PoseFrame frame, Quaternion rootRotation, float maxCorrection, float maxSoleTilt, float maxRoll)
            {
                if (!frame.HasBone(_ankle) || _soleForward == Vector3.zero) return;
                // Leave toe lift and toe-off pitch intact. Limit twisting about the long axis of the shoe.
                Quaternion raw = frame.WorldRotation(_ankle);
                Vector3 forward = raw * _soleForward;
                Vector3 neutralUp = Vector3.ProjectOnPlane(Vector3.up, forward);
                if (neutralUp.sqrMagnitude > .02f)
                {
                    float roll = Vector3.SignedAngle(neutralUp, raw * _soleUp, forward);
                    frame.AddWorldRotation(_ankle, forward, Mathf.Clamp(roll, -maxRoll, maxRoll) - roll);
                }
                if (_weight <= 0f) return;
                Vector3 anklePosition = frame.WorldMatrix(_ankle).GetColumn(3);
                Vector3 error = _anchor - anklePosition;
                error.y = 0; // vertical articulation and pelvis stay with the sampled pose
                Vector3 correction = Vector3.ClampMagnitude(error, maxCorrection);
                // Compensate stage yaw without capturing a transient ankle rotation from the motion blend.
                float yaw = Mathf.DeltaAngle(rootRotation.eulerAngles.y, _anchorFacing);
                Quaternion rotation = Quaternion.AngleAxis(yaw * _weight * .68f, Vector3.up) * frame.WorldRotation(_ankle);
                Vector3 soleUp = rotation * _soleUp;
                float excessTilt = Vector3.Angle(soleUp, Vector3.up) - maxSoleTilt;
                if (excessTilt > 0f)
                {
                    Quaternion upright = Quaternion.FromToRotation(soleUp, Vector3.up) * rotation;
                    rotation = Quaternion.RotateTowards(rotation, upright, excessTilt * _weight);
                }
                frame.SolveLeg(_side, anklePosition + correction, rootRotation * Vector3.forward,
                    Mathf.SmoothStep(0, 1, _weight), rotation);
            }
            public void Reset() { _weight = 0; _planted = false; }
            public void Shift(Vector3 offset) => _anchor += offset;
        }
    }
}
