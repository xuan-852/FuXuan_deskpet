using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Animation-side presentation adapter. The host applies Translation and
    // Yaw from the chunk via its own body and stage owner before Present().
    public sealed class ActionChunkBridge
    {
        private readonly Animator _animator;
        private readonly CharacterRigProfile _rig;
        private readonly MotionBrainProfile _options;
        private Transform[] _targets;
        private Vector3[] _basePositions;
        private int _hips;
        private SupportFoot[] _support;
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
            _targets = new Transform[joints.Length];
            _basePositions = new Vector3[joints.Length];
            _hips = Array.IndexOf(joints, HumanBodyBones.Hips);
            for (int i = 0; i < joints.Length; i++)
            {
                Transform transform = _rig.ResolveBone(_animator, joints[i]);
                if (transform == null) throw new InvalidOperationException($"Missing rig role {joints[i]}.");
                _targets[i] = transform;
                _basePositions[i] = transform.localPosition;
            }
            _support = new[]
            {
                new SupportFoot(_rig.ResolveBone(_animator, HumanBodyBones.LeftUpperLeg),
                    _rig.ResolveBone(_animator, HumanBodyBones.LeftLowerLeg),
                    _rig.ResolveBone(_animator, HumanBodyBones.LeftFoot)),
                new SupportFoot(_rig.ResolveBone(_animator, HumanBodyBones.RightUpperLeg),
                    _rig.ResolveBone(_animator, HumanBodyBones.RightLowerLeg),
                    _rig.ResolveBone(_animator, HumanBodyBones.RightFoot))
            };
        }

        public void Present(Vector3 forward, float dt)
        {
            ActionChunk chunk = Source?.Current;
            if (chunk == null) return;
            for (int i = 0; i < _targets.Length; i++)
                _targets[i].SetLocalPositionAndRotation(i == _hips ? chunk.Hips : _basePositions[i],
                    chunk.Rotations[i]);
            if (!_options.pinSupportFeet) return;
            for (int foot = 0; foot < _support.Length; foot++)
                _support[foot].Correct((chunk.FootContact & (1 << foot)) != 0, forward, dt, _options);
        }

        public void ResumeVisiblePose(float facing)
        {
            var pose = Source.Current;
            for (int i = 0; i < _targets.Length; i++) pose.Rotations[i] = _targets[i].localRotation;
            pose.Hips = _targets[_hips].localPosition;
            pose.FootContact = 0;
            Source.Seed(pose, facing);
            foreach (var foot in _support) foot.Reset();
        }

        public void RebaseSupports(Vector3 shift)
        {
            foreach (var foot in _support) foot.Shift(shift);
        }

        private sealed class SupportFoot
        {
            private readonly Transform _ankle;
            private readonly M0TwoBoneLeg _leg;
            private bool _planted;
            private Pose _anchor;
            private float _weight;

            public SupportFoot(Transform thigh, Transform shin, Transform ankle)
            {
                _ankle = ankle;
                if (thigh != null && shin != null && ankle != null)
                    _leg = new M0TwoBoneLeg(thigh, shin, ankle);
            }

            public void Correct(bool contact, Vector3 forward, float dt, MotionBrainProfile options)
            {
                if (_leg == null) return;
                if (contact && !_planted)
                {
                    _anchor = new Pose(_ankle.position, _ankle.rotation);
                    _weight = 0;
                }
                _planted = contact;
                _weight = Mathf.MoveTowards(_weight, contact ? 1 : 0, dt / options.footPinFade);
                if (_weight <= 0) return;
                Vector3 error = _anchor.position - _ankle.position;
                error.y = 0; // vertical articulation and pelvis stay with the sampled pose
                Vector3 correction = Vector3.ClampMagnitude(error, options.maxFootCorrection);
                Quaternion rotation = Quaternion.Slerp(_ankle.rotation, _anchor.rotation, _weight * .45f);
                _leg.Solve(_ankle.position + correction, forward, Mathf.SmoothStep(0, 1, _weight), rotation);
            }
            public void Reset() { _weight = 0; _planted = false; }
            public void Shift(Vector3 offset) => _anchor.position += offset;
        }
    }
}
