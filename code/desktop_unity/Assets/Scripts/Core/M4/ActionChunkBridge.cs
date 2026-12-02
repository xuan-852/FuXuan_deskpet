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
            new SupportFoot(0, HumanBodyBones.LeftFoot),
            new SupportFoot(1, HumanBodyBones.RightFoot)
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
            WriteSample(frame, chunk);
            for (int foot = 0; foot < _support.Length; foot++)
                _support[foot].Advance(frame, (chunk.FootContact & (1 << foot)) != 0, dt, _options.footPinFade);
        }

        public void WritePose(PoseFrame frame)
        {
            ActionChunk chunk = Source?.Current;
            if (chunk == null) return;
            WriteSample(frame, chunk);
            if (!_options.pinSupportFeet) return;
            foreach (SupportFoot foot in _support)
                foot.Apply(frame, (frame.HasRootPose ? frame.RootWorldRotation : _animator.transform.rotation) *
                    Vector3.forward, _options.maxFootCorrection);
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

        public void ResumeVisiblePose(float facing)
        {
            if (_boundFrame != null)
            {
                _boundFrame.CaptureVisiblePose();
                SeedVisiblePose(_boundFrame, facing);
                return;
            }
            var pose = Source.Current;
            pose.FootContact = 0;
            Source.Seed(pose, facing);
            foreach (var foot in _support) foot.Reset();
        }

        public void SeedVisiblePose(PoseFrame frame, float facing)
        {
            if (Source == null || frame == null) return;
            ActionChunk seed = Source.Current;
            for (int i = 0; i < _joints.Length; i++) seed.Rotations[i] = frame.GetRotation(_joints[i]);
            seed.Hips = frame.HipsLocalPosition;
            seed.Translation = Vector3.zero;
            seed.Yaw = facing;
            seed.FootContact = 0;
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
            private readonly HumanBodyBones _ankle;
            private bool _planted;
            private Pose _anchor;
            private float _weight;

            public SupportFoot(int side, HumanBodyBones ankle)
            {
                _side = side;
                _ankle = ankle;
            }

            public void Advance(PoseFrame frame, bool contact, float dt, float fade)
            {
                if (!frame.HasBone(_ankle)) return;
                if (contact && !_planted)
                {
                    _anchor = new Pose(frame.WorldMatrix(_ankle).GetColumn(3), frame.WorldRotation(_ankle));
                    _weight = 0;
                }
                _planted = contact;
                _weight = Mathf.MoveTowards(_weight, contact ? 1 : 0, dt / fade);
            }

            public void Apply(PoseFrame frame, Vector3 forward, float maxCorrection)
            {
                if (_weight <= 0 || !frame.HasBone(_ankle)) return;
                Vector3 anklePosition = frame.WorldMatrix(_ankle).GetColumn(3);
                Vector3 error = _anchor.position - anklePosition;
                error.y = 0; // vertical articulation and pelvis stay with the sampled pose
                Vector3 correction = Vector3.ClampMagnitude(error, maxCorrection);
                Quaternion rotation = Quaternion.Slerp(frame.WorldRotation(_ankle),
                    _anchor.rotation, _weight * .68f);
                frame.SolveLeg(_side, anklePosition + correction, forward,
                    Mathf.SmoothStep(0, 1, _weight), rotation);
            }
            public void Reset() { _weight = 0; _planted = false; }
            public void Shift(Vector3 offset) => _anchor.position += offset;
        }
    }
}
