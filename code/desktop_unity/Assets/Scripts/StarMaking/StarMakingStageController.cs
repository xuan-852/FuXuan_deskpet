using System;
using System.Collections.Generic;
using UnityEngine;

namespace FuXuanPet.StarMaking
{
    public enum StarStageLifecycle
    {
        Idle = 0,
        Weaving = 1,
        Holding = 2,
        Dissolving = 3
    }

    public sealed class StarNodeRuntimeState
    {
        public string Id;
        public StarFormKind Form;
        public StarTierKind Tier;
        public StarMaterialKind Material;
        public StarToneKind Tone;
        public StarNodeOp LastOp;
        public string Label;

        public Vector3 StartPos;
        public Vector3 CurrentPos;
        public Vector3 TargetPos;

        public Vector3 StartScale;
        public Vector3 CurrentScale;
        public Vector3 TargetScale;

        public Vector3 StartRotDeg;
        public Vector3 CurrentRotDeg;
        public Vector3 TargetRotDeg;
        public Vector3 SpinDegPerSec;

        public Color StartMainColor;
        public Color CurrentMainColor;
        public Color TargetMainColor;
        public Color CurrentAccentColor;

        public int BirthOrder;
        public float TransitionProgress;
        public float VisibilityWeight;
        public float FocusEmphasis;
        public bool IsRemoving;
        public bool Alive;
    }

    public sealed class StarEdgeRuntimeState
    {
        public StarEdgeSpec Spec;
        public float Presence;
        public float Highlight;
        public float PulsePhase;
    }

    /// <summary>
    /// 通用三维星图舞台控制器（无题型硬编码、不直写骨骼）。
    /// 支持初始渐进织星、追问时的结构增量 morph 变形、阶段节奏推进以及跨端 ControlEpoch 抢占平滑撤收。
    /// </summary>
    public sealed class StarMakingStageController
    {
        private const float MorphDurationSeconds = 0.72f;
        private const float DissolveDurationSeconds = 0.34f;
        private const float BirthStaggerSeconds = 0.24f;
        private const float BirthRiseSeconds = 0.55f;

        private readonly StarStagePlacement _placement;
        private readonly Dictionary<string, StarNodeRuntimeState> _nodes = new Dictionary<string, StarNodeRuntimeState>(StringComparer.Ordinal);
        private readonly List<StarNodeRuntimeState> _nodeList = new List<StarNodeRuntimeState>();
        private readonly List<StarEdgeRuntimeState> _edges = new List<StarEdgeRuntimeState>();

        private StarSceneSpec _activeScene;
        private StarStageLifecycle _lifecycle = StarStageLifecycle.Idle;
        private long _committedEpoch = -1;
        private double _sceneStartTime;
        private float _sceneElapsed;
        private float _masterPresence;
        private float _morphElapsed;
        private int _currentPhaseIndex;
        private Vector3 _smoothedFocusOffset;
        private bool _hasSmoothedFocus;

        public StarMakingStageController()
            : this(StarStagePlacement.Default)
        {
        }

        public StarMakingStageController(StarStagePlacement placement)
        {
            _placement = placement;
            _smoothedFocusOffset = placement.AnchorOffsetFromFeet;
        }

        public StarSceneSpec ActiveScene { get { return _activeScene; } }
        public StarStageLifecycle Lifecycle { get { return _lifecycle; } }
        public long CommittedEpoch { get { return _committedEpoch; } }
        public float MasterPresence { get { return _masterPresence; } }
        public int CurrentPhaseIndex { get { return _currentPhaseIndex; } }
        public IList<StarNodeRuntimeState> Nodes { get { return _nodeList; } }
        public IList<StarEdgeRuntimeState> Edges { get { return _edges; } }
        public StarStagePlacement Placement { get { return _placement; } }

        public bool TryApplyJson(
            string jsonText,
            long controlEpoch,
            double nowSeconds,
            out string errorCode,
            out string errorMessage)
        {
            if (controlEpoch < 0 || (_committedEpoch >= 0 && controlEpoch < _committedEpoch))
            {
                errorCode = "STALE_EPOCH";
                errorMessage = "Incoming scene controlEpoch precedes current stage epoch.";
                return false;
            }

            StarSceneSpec parsed;
            if (!StarSceneValidator.TryParseAndValidate(jsonText, _activeScene, out parsed, out errorCode, out errorMessage))
            {
                return false;
            }

            ApplyScene(parsed, controlEpoch, nowSeconds);
            return true;
        }

        public void ApplyScene(StarSceneSpec scene, long controlEpoch, double nowSeconds)
        {
            if (scene == null) throw new ArgumentNullException("scene");
            if (controlEpoch < 0) throw new ArgumentOutOfRangeException("controlEpoch");

            _activeScene = scene;
            _committedEpoch = controlEpoch;
            _sceneStartTime = nowSeconds;
            _sceneElapsed = 0f;
            _morphElapsed = 0f;
            _currentPhaseIndex = 0;
            _lifecycle = StarStageLifecycle.Weaving;

            HashSet<string> nextIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < scene.Nodes.Count; i++)
            {
                StarNodeSpec spec = scene.Nodes[i];
                nextIds.Add(spec.Id);

                Color targetMain, targetAccent;
                StarTonePalette.GetColors(spec.Tone, out targetMain, out targetAccent);
                Vector3 targetLocalPos = _placement.NormalizedToStageOffset(spec.NormalizedPos);
                Vector3 physicalScale = new Vector3(
                    spec.Scale.x * 0.42f,
                    spec.Scale.y * 0.42f,
                    spec.Scale.z * 0.42f);

                StarNodeRuntimeState state;
                if (_nodes.TryGetValue(spec.Id, out state) && state.Alive)
                {
                    if (spec.Op == StarNodeOp.Remove)
                    {
                        state.IsRemoving = true;
                        state.LastOp = StarNodeOp.Remove;
                        state.TransitionProgress = 0f;
                        state.StartPos = state.CurrentPos;
                        state.StartScale = state.CurrentScale;
                        continue;
                    }

                    state.Form = spec.Form;
                    state.Tier = spec.Tier;
                    state.Material = spec.Material;
                    state.Tone = spec.Tone;
                    state.LastOp = spec.Op == StarNodeOp.Add ? StarNodeOp.Morph : spec.Op;
                    state.Label = spec.Label;
                    state.StartPos = state.CurrentPos;
                    state.TargetPos = targetLocalPos;
                    state.StartScale = state.CurrentScale;
                    state.TargetScale = physicalScale;
                    state.StartRotDeg = state.CurrentRotDeg;
                    state.TargetRotDeg = spec.RotationDeg;
                    state.SpinDegPerSec = spec.SpinDegPerSec;
                    state.StartMainColor = state.CurrentMainColor;
                    state.TargetMainColor = targetMain;
                    state.CurrentAccentColor = targetAccent;
                    state.BirthOrder = spec.BirthOrder;
                    state.TransitionProgress = 0f;
                    state.IsRemoving = false;
                }
                else
                {
                    if (spec.Op == StarNodeOp.Remove) continue;

                    Vector3 spawnOrigin = targetLocalPos + new Vector3(0f, -0.08f, -0.04f);
                    StarNodeRuntimeState created = new StarNodeRuntimeState
                    {
                        Id = spec.Id,
                        Form = spec.Form,
                        Tier = spec.Tier,
                        Material = spec.Material,
                        Tone = spec.Tone,
                        LastOp = StarNodeOp.Add,
                        Label = spec.Label,
                        StartPos = spawnOrigin,
                        CurrentPos = spawnOrigin,
                        TargetPos = targetLocalPos,
                        StartScale = physicalScale * 0.15f,
                        CurrentScale = physicalScale * 0.15f,
                        TargetScale = physicalScale,
                        StartRotDeg = spec.RotationDeg,
                        CurrentRotDeg = spec.RotationDeg,
                        TargetRotDeg = spec.RotationDeg,
                        SpinDegPerSec = spec.SpinDegPerSec,
                        StartMainColor = targetMain,
                        CurrentMainColor = targetMain,
                        TargetMainColor = targetMain,
                        CurrentAccentColor = targetAccent,
                        BirthOrder = spec.BirthOrder,
                        TransitionProgress = 0f,
                        VisibilityWeight = 0f,
                        FocusEmphasis = 0f,
                        IsRemoving = false,
                        Alive = true
                    };
                    _nodes[spec.Id] = created;
                }
            }

            // Nodes absent from a follow-up scene dissolve gracefully instead of snapping away.
            foreach (KeyValuePair<string, StarNodeRuntimeState> kv in _nodes)
            {
                if (!nextIds.Contains(kv.Key) && !kv.Value.IsRemoving)
                {
                    kv.Value.IsRemoving = true;
                    kv.Value.LastOp = StarNodeOp.Remove;
                    kv.Value.TransitionProgress = 0f;
                    kv.Value.StartPos = kv.Value.CurrentPos;
                    kv.Value.StartScale = kv.Value.CurrentScale;
                }
            }

            _edges.Clear();
            for (int i = 0; i < scene.Edges.Count; i++)
            {
                _edges.Add(new StarEdgeRuntimeState
                {
                    Spec = scene.Edges[i],
                    Presence = 0f,
                    Highlight = 0f,
                    PulsePhase = i * 0.37f
                });
            }

            RebuildNodeList();
        }

        public void CancelOrPreempt(long newEpoch)
        {
            if (newEpoch > _committedEpoch)
            {
                _committedEpoch = newEpoch;
            }
            if (_lifecycle != StarStageLifecycle.Idle)
            {
                _lifecycle = StarStageLifecycle.Dissolving;
            }
        }

        public void Step(float dtSeconds, long hostControlEpoch, double nowSeconds)
        {
            if (hostControlEpoch != _committedEpoch && _lifecycle != StarStageLifecycle.Idle && _lifecycle != StarStageLifecycle.Dissolving)
            {
                CancelOrPreempt(hostControlEpoch);
            }

            if (_lifecycle == StarStageLifecycle.Idle) return;

            float dt = (!float.IsNaN(dtSeconds) && !float.IsInfinity(dtSeconds) && dtSeconds > 0f)
                ? Mathf.Min(dtSeconds, 0.1f)
                : 0f;

            _sceneElapsed += dt;
            _morphElapsed += dt;

            if (_lifecycle == StarStageLifecycle.Dissolving)
            {
                _masterPresence = Mathf.Max(0f, _masterPresence - dt / DissolveDurationSeconds);
                if (_masterPresence <= 0.0001f)
                {
                    _masterPresence = 0f;
                    _lifecycle = StarStageLifecycle.Idle;
                    _nodes.Clear();
                    _nodeList.Clear();
                    _edges.Clear();
                    return;
                }
            }
            else
            {
                _masterPresence = Mathf.Min(1f, _masterPresence + dt / 0.25f);
            }

            UpdateActivePhase();

            StarPhaseSpec phase = (_activeScene != null && _activeScene.Phases.Count > 0 && _currentPhaseIndex < _activeScene.Phases.Count)
                ? _activeScene.Phases[_currentPhaseIndex]
                : null;

            bool allBorn = true;
            Vector3 focusSum = Vector3.zero;
            int focusCount = 0;

            for (int i = _nodeList.Count - 1; i >= 0; i--)
            {
                StarNodeRuntimeState n = _nodeList[i];
                if (n.IsRemoving)
                {
                    n.TransitionProgress = Mathf.Min(1f, n.TransitionProgress + dt / 0.42f);
                    float k = SmoothStep(n.TransitionProgress);
                    n.CurrentPos = Vector3.Lerp(n.StartPos, n.StartPos + new Vector3(0f, 0.06f, 0.04f), k);
                    n.CurrentScale = Vector3.Lerp(n.StartScale, Vector3.zero, k);
                    n.VisibilityWeight = (1f - k) * _masterPresence;
                    if (n.TransitionProgress >= 1f)
                    {
                        n.Alive = false;
                        _nodes.Remove(n.Id);
                        _nodeList.RemoveAt(i);
                    }
                    continue;
                }

                if (n.LastOp == StarNodeOp.Add)
                {
                    float startDelay = n.BirthOrder * BirthStaggerSeconds;
                    float localT = Mathf.Clamp01((_sceneElapsed - startDelay) / BirthRiseSeconds);
                    if (localT < 1f) allBorn = false;
                    float s = SmoothStep(localT);
                    n.TransitionProgress = s;
                    n.CurrentPos = Vector3.Lerp(n.StartPos, n.TargetPos, s);
                    n.CurrentScale = Vector3.Lerp(n.StartScale, n.TargetScale, s);
                    n.CurrentMainColor = Color.Lerp(n.StartMainColor, n.TargetMainColor, s);
                    n.VisibilityWeight = s * _masterPresence;
                }
                else
                {
                    n.TransitionProgress = Mathf.Min(1f, _morphElapsed / MorphDurationSeconds);
                    float s = SmoothStep(n.TransitionProgress);
                    n.CurrentPos = Vector3.Lerp(n.StartPos, n.TargetPos, s);
                    n.CurrentScale = Vector3.Lerp(n.StartScale, n.TargetScale, s);
                    n.CurrentRotDeg = Vector3.Lerp(n.StartRotDeg, n.TargetRotDeg, s);
                    n.CurrentMainColor = Color.Lerp(n.StartMainColor, n.TargetMainColor, s);
                    n.VisibilityWeight = _masterPresence;
                }

                // Gentle ambient float & spin so stars breathe without jitter.
                float hoverAmp = n.Tier == StarTierKind.Primary ? 0.005f : 0.008f;
                n.CurrentPos.y += Mathf.Sin(_sceneElapsed * 1.4f + i * 1.1f) * hoverAmp;
                n.CurrentRotDeg += n.SpinDegPerSec * dt;

                bool isFocused = phase != null && phase.FocusNodeIds.Contains(n.Id);
                float targetFocus = isFocused ? 1f : 0f;
                n.FocusEmphasis = Mathf.Lerp(n.FocusEmphasis, targetFocus, Mathf.Clamp01(dt * 6f));
                if (isFocused)
                {
                    focusSum += n.CurrentPos;
                    focusCount++;
                }
            }

            if (_lifecycle == StarStageLifecycle.Weaving && allBorn)
            {
                _lifecycle = StarStageLifecycle.Holding;
            }

            for (int i = 0; i < _edges.Count; i++)
            {
                StarEdgeRuntimeState e = _edges[i];
                StarNodeRuntimeState fromNode, toNode;
                if (_nodes.TryGetValue(e.Spec.FromId, out fromNode) && _nodes.TryGetValue(e.Spec.ToId, out toNode))
                {
                    float endpointsVis = Mathf.Min(fromNode.VisibilityWeight, toNode.VisibilityWeight);
                    e.Presence = Mathf.Lerp(e.Presence, endpointsVis, Mathf.Clamp01(dt * 7f));
                }
                else
                {
                    e.Presence = 0f;
                }
                bool hi = phase != null && phase.HighlightEdgeIds.Contains(e.Spec.Id);
                e.Highlight = Mathf.Lerp(e.Highlight, hi ? 1f : 0f, Mathf.Clamp01(dt * 6f));
                e.PulsePhase += dt * (0.45f + e.Spec.PulseSpeed);
            }

            Vector3 desiredFocus = focusCount > 0 ? (focusSum * (1f / focusCount)) : _placement.AnchorOffsetFromFeet;
            if (!_hasSmoothedFocus)
            {
                _smoothedFocusOffset = desiredFocus;
                _hasSmoothedFocus = true;
            }
            else
            {
                _smoothedFocusOffset = Vector3.Lerp(_smoothedFocusOffset, desiredFocus, Mathf.Clamp01(dt * 4.5f));
            }
        }

        public bool TryGetCharacterFocusHint(out Vector3 stageFocusOffset, out StarGestureHint gestureHint, out float strength)
        {
            stageFocusOffset = _smoothedFocusOffset;
            gestureHint = StarGestureHint.Weave;
            strength = _masterPresence;

            if (_lifecycle == StarStageLifecycle.Idle || _activeScene == null || _masterPresence <= 0.01f)
            {
                return false;
            }

            if (_activeScene.Phases.Count > 0 && _currentPhaseIndex < _activeScene.Phases.Count)
            {
                gestureHint = _activeScene.Phases[_currentPhaseIndex].GestureHint;
            }
            return true;
        }

        private void UpdateActivePhase()
        {
            if (_activeScene == null || _activeScene.Phases.Count == 0) return;

            float totalDur = 0f;
            for (int i = 0; i < _activeScene.Phases.Count; i++)
            {
                totalDur += _activeScene.Phases[i].DurationSec;
            }
            if (totalDur <= 0.01f)
            {
                _currentPhaseIndex = 0;
                return;
            }

            float loopT = _sceneElapsed % totalDur;
            float acc = 0f;
            for (int i = 0; i < _activeScene.Phases.Count; i++)
            {
                acc += _activeScene.Phases[i].DurationSec;
                if (loopT <= acc)
                {
                    _currentPhaseIndex = i;
                    return;
                }
            }
            _currentPhaseIndex = _activeScene.Phases.Count - 1;
        }

        private void RebuildNodeList()
        {
            _nodeList.Clear();
            foreach (KeyValuePair<string, StarNodeRuntimeState> kv in _nodes)
            {
                _nodeList.Add(kv.Value);
            }
        }

        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
