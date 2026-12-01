using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace FuXuanPet.Core.M1
{
    internal sealed class M1LocomotionSampler : IDisposable
    {
        internal enum Shot { TurnLeft, TurnRight, WalkStart, WalkLoop, WalkStop, Idle }
        private sealed class Bone
        {
            public Transform Target;
            public Transform Source;
            public HumanBodyBones Id;
            public Quaternion Idle;
            public Vector3 IdlePosition;
            public Quaternion Previous;
            public Quaternion Last;
            public bool IsLeg;
        }

        private readonly Animator _visible;
        private readonly LocomotionProfile _profile;
        private readonly GameObject _sourceRoot;
        private readonly Animator _sourceAnimator;
        private readonly Dictionary<string, Transform> _byName = new Dictionary<string, Transform>();
        private readonly List<Bone> _bones = new List<Bone>();
        private readonly FuXuanDirectClip[] _direct = new FuXuanDirectClip[5];
        private readonly AnimationClip[] _clips;
        private readonly Transform[] _ankles;
        private readonly Vector3[] _idleAnkles;
        private PlayableGraph _graph;
        private AnimationClipPlayable _player;
        private Shot? _active;
        private bool _frameDriven;
        private double _started;
        private float _transitionSeconds;

        public M1LocomotionSampler(Animator visible, LocomotionProfile profile)
        {
            _visible = visible;
            _profile = profile;
            _clips = new[] { profile.turnLeftClip, profile.turnRightClip, profile.walkStartClip,
                profile.walkLoopClip, profile.walkStopClip };
            var byTransform = new Dictionary<Transform, Transform>();
            _sourceRoot = Copy(visible.transform, null, byTransform, _byName).gameObject;
            _sourceRoot.hideFlags = HideFlags.HideInHierarchy;
            _sourceAnimator = _sourceRoot.AddComponent<Animator>();
            _sourceAnimator.applyRootMotion = false;
            _sourceAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var id = (HumanBodyBones)i;
                if (id == HumanBodyBones.LeftEye || id == HumanBodyBones.RightEye || id == HumanBodyBones.Jaw)
                    continue;

                Transform bone = visible.GetBoneTransform(id);
                if (bone == null) continue;
                _bones.Add(new Bone { Target = bone, Source = byTransform[bone], Id = id, Idle = bone.localRotation,
                    IdlePosition = bone.localPosition, Previous = bone.localRotation, Last = bone.localRotation, IsLeg = IsLeg(id) });
            }

            _ankles = new[] { byTransform[visible.GetBoneTransform(HumanBodyBones.LeftFoot)],
                byTransform[visible.GetBoneTransform(HumanBodyBones.RightFoot)] };
            _idleAnkles = new[] { AnklePosition(0), AnklePosition(1) };

            if (profile.preferInstalledMocap)
            {
                LoadLocal(Shot.WalkStart, "WalkStart", "locomotion_walk_start");
                LoadLocal(Shot.WalkLoop, "WalkLoop", "locomotion_walk");
                LoadLocal(Shot.WalkStop, "WalkStop", "locomotion_walk_stop");
            }
            Debug.Log($"[M1.2] clips start={SourceName(Shot.WalkStart)} loop={SourceName(Shot.WalkLoop)} stop={SourceName(Shot.WalkStop)}");
        }

        private void LoadLocal(Shot slot, string defaultName, string resource)
        {
            var fallback = Resources.Load<AnimationClip>("M1/Locomotion/" + defaultName);
            if (_clips[(int)slot] == fallback)
                _direct[(int)slot] = FuXuanDirectClip.LoadFromResources(resource);
        }

        private string SourceName(Shot shot) => _direct[(int)shot]?.Name ?? _clips[(int)shot]?.name ?? "idle";

        public void Apply(Shot shot, float phase, double now, PoseFrame frame = null)
        {
            _frameDriven |= frame != null;
            if (_active != shot)
                BeginTransition(shot, now);
            FuXuanDirectClip direct = shot == Shot.Idle ? null : _direct[(int)shot];
            AnimationClip clip = shot == Shot.Idle ? null : _clips[(int)shot];
            if (direct != null)
                direct.SampleAndBlend(phase * direct.Duration, 1f, _byName, out _, out _);
            else if (_graph.IsValid())
            {
                _player.SetTime(phase * Mathf.Max(0.001f, clip.length - 0.0001f));
                _graph.Evaluate(0f);
            }

            float mix = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((float)(now - _started) / _transitionSeconds));
            foreach (Bone bone in _bones)
            {
                float strength = bone.IsLeg ? 0.74f : _profile.armAndTorsoWeight;
                Quaternion goal = shot == Shot.Idle ? bone.Idle :
                    Quaternion.Slerp(bone.Idle, bone.Source.localRotation, strength);
                bone.Last = Quaternion.Slerp(bone.Previous, goal, mix);
                if (frame != null) frame.SetRotation(bone.Id, bone.Last);
                else bone.Target.localRotation = bone.Last;
            }
        }

        private Vector3 AnklePosition(int side) => _sourceRoot.transform.InverseTransformPoint(_ankles[side].position);

        public float SwingHeight(int side)
        {
            float authoredHeight = Mathf.Clamp(AnklePosition(side).y - _idleAnkles[side].y, 0f, _profile.swingHeight);
            return _profile.swingHeight + authoredHeight * _profile.clipSwingInfluence;
        }

        private void BeginTransition(Shot shot, double now)
        {
            foreach (Bone bone in _bones)
            {
                bone.Previous = bone.Last;
                bone.Source.localRotation = bone.Idle;
            }
            if (_graph.IsValid()) _graph.Destroy();
            _active = shot;
            _started = now;
            _transitionSeconds = Mathf.Max(0.01f, shot == Shot.Idle ? _profile.fadeOut : _profile.fadeIn);
            if (shot == Shot.Idle || _direct[(int)shot] != null || _clips[(int)shot] == null)
                return;

            AnimationClip clip = _clips[(int)shot];
            _sourceAnimator.avatar = clip.isHumanMotion ? _visible.avatar : null;
            _sourceAnimator.Rebind();
            _graph = PlayableGraph.Create("M1.2 Locomotion Clip");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            _player = AnimationClipPlayable.Create(_graph, clip);
            _player.SetApplyFootIK(false);
            _player.SetApplyPlayableIK(false);
            _player.SetSpeed(0d);
            AnimationPlayableOutput.Create(_graph, "Locomotion", _sourceAnimator).SetSourcePlayable(_player);
            _graph.Play();
        }

        private static Transform Copy(Transform from, Transform parent,
            Dictionary<Transform, Transform> byTransform, Dictionary<string, Transform> byName)
        {
            Transform copy = new GameObject(from.name).transform;
            copy.SetParent(parent, false);
            copy.SetLocalPositionAndRotation(from.localPosition, from.localRotation);
            copy.localScale = from.localScale;
            byTransform.Add(from, copy);
            if (!byName.ContainsKey(from.name)) byName.Add(from.name, copy);
            foreach (Transform child in from)
                Copy(child, copy, byTransform, byName);
            return copy;
        }

        private static bool IsLeg(HumanBodyBones id) =>
            id == HumanBodyBones.LeftUpperLeg || id == HumanBodyBones.RightUpperLeg ||
            id == HumanBodyBones.LeftLowerLeg || id == HumanBodyBones.RightLowerLeg ||
            id == HumanBodyBones.LeftFoot || id == HumanBodyBones.RightFoot;

        public void ResetDesktopPose(bool applyToVisibleRig = true)
        {
            if (_graph.IsValid()) _graph.Destroy();
            _active = null;
            foreach (Bone bone in _bones)
            {
                bone.Previous = bone.Last = bone.Idle;
                if (applyToVisibleRig && !_frameDriven && bone.Target != null)
                    bone.Target.SetLocalPositionAndRotation(bone.IdlePosition, bone.Idle);
            }
        }

        public void Dispose()
        {
            if (_graph.IsValid()) _graph.Destroy();
            if (_sourceRoot != null) UnityEngine.Object.Destroy(_sourceRoot);
            if (!_frameDriven)
                foreach (Bone bone in _bones)
                    if (bone.Target != null) bone.Target.localRotation = bone.Idle;
        }
    }
}
