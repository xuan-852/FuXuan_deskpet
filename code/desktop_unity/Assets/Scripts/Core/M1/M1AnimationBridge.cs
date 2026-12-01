using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace FuXuanPet.Core.M1
{
    // Animation owns the rendered skeleton; the playable never writes to the physics body.
    public sealed class M1AnimationBridge : IDisposable, IPoseSource
    {
        private sealed class PoseChannel
        {
            public Transform Target;
            public Transform Sample;
            public Quaternion IdleRotation;
            public Quaternion ReferenceRotation;
            public Vector3 IdlePosition;
            public Vector3 ReferencePosition;
            public bool IsHips;
            public HumanBodyBones Bone;
        }

        private readonly IM1LandingSource _source;
        private readonly GameObject _sampleRoot;
        private readonly AnimationClip _clip;
        private readonly PlayableGraph _graph;
        private readonly AnimationClipPlayable _player;
        private readonly List<PoseChannel> _channels = new List<PoseChannel>();
        private readonly AnimationCurve _blendCurve;
        private readonly float _fadeIn;
        private readonly float _fadeOut;
        private float _elapsed;
        private float _intensity;
        private bool _playing;
        private bool _peakChecked;
        private bool _disposed;
        private Quaternion[] _poseRotations;
        private Vector3 _hipsPosition;

        public M1AnimationBridge(Animator visible, IM1LandingSource source, AnimationClip clip,
            float fadeIn, float fadeOut, AnimationCurve blendCurve)
        {
            _source = source;
            _clip = clip;
            _fadeIn = Mathf.Clamp(fadeIn, 0.01f, clip.length);
            _fadeOut = Mathf.Clamp(fadeOut, 0.01f, clip.length);
            _blendCurve = blendCurve;
            var mapping = new Dictionary<Transform, Transform>();
            _sampleRoot = CopySkeleton(visible.transform, null, mapping).gameObject;
            _sampleRoot.hideFlags = HideFlags.HideInHierarchy;
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var bone = (HumanBodyBones)i;
                if (bone == HumanBodyBones.Jaw || bone == HumanBodyBones.LeftEye || bone == HumanBodyBones.RightEye)
                    continue;
                Transform live = visible.GetBoneTransform(bone);
                if (live == null)
                    continue;

                _channels.Add(new PoseChannel
                {
                    Target = live,
                    Sample = mapping[live],
                    IdleRotation = live.localRotation,
                    IdlePosition = live.localPosition,
                    IsHips = bone == HumanBodyBones.Hips,
                    Bone = bone
                });
            }

            var sampleAnimator = _sampleRoot.AddComponent<Animator>();
            // Generic transform curves and Humanoid muscle curves use separate binding modes.
            if (_clip.isHumanMotion) sampleAnimator.avatar = visible.avatar;
            sampleAnimator.applyRootMotion = false;
            sampleAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            sampleAnimator.Rebind();
            _graph = PlayableGraph.Create("M1 Landing Sampler");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            _player = AnimationClipPlayable.Create(_graph, _clip);
            _player.SetApplyFootIK(false);
            _player.SetApplyPlayableIK(false);
            _player.SetSpeed(0d);
            AnimationPlayableOutput.Create(_graph, "M1 landing pose", sampleAnimator).SetSourcePlayable(_player);
            _graph.Play();
            Sample(0f);
            foreach (PoseChannel channel in _channels)
            {
                channel.ReferenceRotation = channel.Sample.localRotation;
                channel.ReferencePosition = channel.Sample.localPosition;
            }
            _poseRotations = new Quaternion[_channels.Count];
            PoseChannel hips = _channels.Find(channel => channel.IsHips);
            _hipsPosition = hips != null ? hips.IdlePosition : Vector3.zero;
            source.OnLanded += PlayLanding;
        }

        private static Transform CopySkeleton(Transform from, Transform parent, Dictionary<Transform, Transform> mapping)
        {
            Transform copy = new GameObject(from.name).transform;
            copy.SetParent(parent, false);
            copy.SetLocalPositionAndRotation(from.localPosition, from.localRotation);
            copy.localScale = from.localScale;
            mapping.Add(from, copy);
            foreach (Transform child in from)
                CopySkeleton(child, copy, mapping);
            return copy;
        }

        private void PlayLanding(M1LandingImpact impact)
        {
            if (impact.ImpactIntensity <= 0f) return;
            _elapsed = 0f;
            _peakChecked = false;
            _intensity = impact.ImpactIntensity;
            _playing = true;
            Debug.Log($"[M1Landing] clip={_clip.name} impactWeight={_intensity:F3}");
        }

        internal bool IsPlaying => _playing;

        public void UpdatePose(float dt, bool restoreBodyTranslations = false)
        {
            float weight = 0f;
            if (_playing)
            {
                float envelope = Mathf.Min(Mathf.Clamp01(_elapsed / _fadeIn),
                    Mathf.Clamp01((_clip.length - _elapsed) / _fadeOut));
                float shapedEnvelope = _blendCurve != null && _blendCurve.length > 0
                    ? _blendCurve.Evaluate(envelope) : Mathf.SmoothStep(0f, 1f, envelope);
                weight = Mathf.Clamp01(shapedEnvelope) * _intensity;
                Sample(Mathf.Min(_elapsed, _clip.length));
                if (!_peakChecked && _elapsed >= _clip.length * 0.35f)
                {
                    _peakChecked = true;
                    float maxDelta = 0f;
                    foreach (PoseChannel channel in _channels)
                        maxDelta = Mathf.Max(maxDelta, Quaternion.Angle(channel.ReferenceRotation, channel.Sample.localRotation));
                    Debug.Log($"[M1Landing] sampleMode={(_clip.isHumanMotion ? "humanoid" : "rig-path")} poseDelta={maxDelta:F1} appliedWeight={weight:F3}");
                }
                _elapsed += dt;
                _playing = _elapsed < _clip.length;
            }

            for (int i = 0; i < _channels.Count; i++)
            {
                PoseChannel channel = _channels[i];
                Quaternion delta = Quaternion.Inverse(channel.ReferenceRotation) * channel.Sample.localRotation;
                _poseRotations[i] = channel.IdleRotation * Quaternion.Slerp(Quaternion.identity, delta, weight);
                if (channel.IsHips)
                    _hipsPosition = channel.IdlePosition +
                        (channel.Sample.localPosition - channel.ReferencePosition) * weight;
            }
        }

        public void WritePose(PoseFrame frame)
        {
            if (frame == null || _poseRotations == null) return;
            for (int i = 0; i < _channels.Count; i++)
                frame.SetRotation(_channels[i].Bone, _poseRotations[i]);
            frame.HipsLocalPosition = _hipsPosition;
        }

        private void Sample(float time)
        {
            _player.SetTime(time);
            _graph.Evaluate(0);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _source.OnLanded -= PlayLanding;
            if (_graph.IsValid()) _graph.Destroy();
            if (_sampleRoot != null) UnityEngine.Object.Destroy(_sampleRoot);
        }
    }
}
