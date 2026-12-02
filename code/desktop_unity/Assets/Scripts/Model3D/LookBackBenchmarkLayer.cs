using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Level A 视觉标杆层（仅隔离基准测试模式使用，不改默认 V1/M4 路径）：
/// - 作为 BodyPoseCommit（Order 19）内的 IPoseLayer（Order 13）单写入者运行，绝不直接写 Transform；
/// - 驱动「看屏幕 → 听见（眼先动）→ 从容回眸/颔首 → 收势」3 秒手 K 标杆曲线（来自 Resources/M2/LookBackRefSpec.json）；
/// - 播放期间显式接管头部/胸肩/双臂与未声明指骨，并通过 LookAt 通道独占眼球偏转，杜绝双写入叠加；
/// - 支持同 Epoch 二次 F8（dialogueTurn 失效）与肩领抓取立即让位。
/// </summary>
public sealed class LookBackBenchmarkLayer : MonoBehaviour, IPoseLayer
{
    public const string DefaultSpecResource = "M2/LookBackRefSpec";

    [Serializable]
    public sealed class CaptureBeat
    {
        public string tag;
        public float timeSec;
    }

    [Serializable]
    public sealed class KeyframeSpec
    {
        public float t;
        public float weight;
        public float eyeYawDeg;
        public float eyePitchDeg;
        public float[] spineDeg;
        public float[] chestDeg;
        public float[] neckDeg;
        public float[] headDeg;
        public float[] leftArmDeg;
        public float[] leftForearmDeg;
        public float[] rightArmDeg;
        public float[] rightForearmDeg;
        public float[] rightHandDeg;
        public float leftFingerCurlDeg;
        public float rightFingerCurlDeg;
    }

    [Serializable]
    public sealed class BenchmarkSpec
    {
        public string schema;
        public string title;
        public float durationSec;
        public float observationYawDeg;
        public CaptureBeat[] captureBeats;
        public KeyframeSpec[] keyframes;
    }

    public struct SampledBeat
    {
        public float Weight;
        public Vector2 EyeDeg;
        public Vector3 SpineDeg;
        public Vector3 ChestDeg;
        public Vector3 NeckDeg;
        public Vector3 HeadDeg;
        public Vector3 LeftArmDeg;
        public Vector3 LeftForearmDeg;
        public Vector3 RightArmDeg;
        public Vector3 RightForearmDeg;
        public Vector3 RightHandDeg;
        public float LeftFingerCurlDeg;
        public float RightFingerCurlDeg;
    }

    private static readonly HumanBodyBones[] LeftFingerBones =
    {
        HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate,
        HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate,
        HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate,
        HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate,
    };

    private static readonly HumanBodyBones[] RightFingerBones =
    {
        HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate,
        HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate,
        HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate,
        HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate,
    };

    public int Order => 13;
    public bool IsActive => _active || _blendOutWeight > 0.001f;
    public float ElapsedSec => _elapsedSec;
    public long ActiveDialogueTurn => _activeTurn;
    public SampledBeat LastSample => _lastSample;

    private BenchmarkSpec _spec;
    private FuXuanLookAtController _lookAt;
    private bool _active;
    private float _elapsedSec;
    private long _activeTurn;
    private float _blendOutWeight;
    private float _blendOutDuration = 0.22f;
    private SampledBeat _frozenSample;
    private SampledBeat _lastSample;
    private readonly HashSet<string> _capturedTags = new HashSet<string>(StringComparer.Ordinal);
    private readonly Queue<string> _pendingCaptures = new Queue<string>();

    public static BenchmarkSpec LoadDefaultSpec()
    {
        TextAsset asset = Resources.Load<TextAsset>(DefaultSpecResource);
        if (asset == null || string.IsNullOrWhiteSpace(asset.text)) return null;
        return ParseSpec(asset.text);
    }

    public static BenchmarkSpec ParseSpec(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        BenchmarkSpec spec = JsonUtility.FromJson<BenchmarkSpec>(json);
        if (spec == null || spec.keyframes == null || spec.keyframes.Length < 2 || spec.durationSec <= 0.05f)
            return null;
        return spec;
    }

    public void Bind(FuXuanLookAtController lookAt, BenchmarkSpec spec = null)
    {
        _lookAt = lookAt;
        _spec = spec ?? LoadDefaultSpec();
    }

    public bool StartReference(long dialogueTurn = 0, BenchmarkSpec specOverride = null)
    {
        if (specOverride != null) _spec = specOverride;
        if (_spec == null) _spec = LoadDefaultSpec();
        if (_spec == null) return false;

        _active = true;
        _elapsedSec = 0f;
        _activeTurn = dialogueTurn;
        _blendOutWeight = 0f;
        _capturedTags.Clear();
        _pendingCaptures.Clear();
        _lastSample = Evaluate(_spec, 0f);
        return true;
    }

    /// <summary>
    /// 同 Epoch 二次 F8 刷新（dialogueTurn 变化）：平滑丢弃旧回合，从当前可见姿态淡出回待机，无单帧跳变。
    /// </summary>
    public bool InterruptByDialogueTurn(long newTurn, float fadeOutSec = 0.22f)
    {
        if (!IsActive || newTurn == _activeTurn) return false;
        long oldTurn = _activeTurn;
        _activeTurn = newTurn;
        if (!_active) return false;
        _active = false;
        _frozenSample = _lastSample;
        _blendOutWeight = 1f;
        _blendOutDuration = Mathf.Max(0.05f, fadeOutSec);
        Debug.Log($"[A1LookBack] interrupted_by_turn oldTurn={oldTurn} newTurn={newTurn} at={_elapsedSec:F3}s");
        return true;
    }

    /// <summary>肩领抓取或外部抢占时立即让位。</summary>
    public void CancelImmediate(string reason)
    {
        if (!IsActive) return;
        _active = false;
        _blendOutWeight = 0f;
        _pendingCaptures.Clear();
        ReleaseLookAtOwnership();
        Debug.Log($"[A1LookBack] cancelled reason={reason} at={_elapsedSec:F3}s");
    }

    public void Step(float dt)
    {
        if (!IsActive)
        {
            ReleaseLookAtOwnership();
            return;
        }

        dt = Mathf.Clamp(dt, 0f, 0.1f);
        if (_active)
        {
            _elapsedSec += dt;
            _lastSample = Evaluate(_spec, _elapsedSec);
            QueueDueCaptures(_elapsedSec);
            if (_elapsedSec >= _spec.durationSec)
            {
                _active = false;
                _blendOutWeight = 0f;
                ReleaseLookAtOwnership();
                Debug.Log($"[A1LookBack] completed duration={_spec.durationSec:F2}s turn={_activeTurn}");
                return;
            }
        }
        else if (_blendOutWeight > 0f)
        {
            _blendOutWeight = Mathf.Max(0f, _blendOutWeight - dt / _blendOutDuration);
            _lastSample = ScaleSample(_frozenSample, SmoothStep(_blendOutWeight));
            if (_blendOutWeight <= 0.001f)
            {
                _blendOutWeight = 0f;
                ReleaseLookAtOwnership();
                Debug.Log($"[A1LookBack] fade_completed turn={_activeTurn}");
                return;
            }
        }

        if (_lookAt != null)
        {
            _lookAt.SetBenchmarkEyeOverride(true, _lastSample.EyeDeg, suppressBody: true, weight: _lastSample.Weight);
        }
    }

    public bool TryConsumeKeyframeCapture(out string tag)
    {
        if (_pendingCaptures.Count > 0)
        {
            tag = _pendingCaptures.Dequeue();
            return true;
        }
        tag = null;
        return false;
    }

    public void ApplyPose(PoseFrame frame)
    {
        if (frame == null || !IsActive) return;
        float w = _lastSample.Weight;
        if (w <= 0.001f) return;

        Transform root = transform;
        Vector3 up = root.up;
        Vector3 right = root.right;
        Vector3 forward = root.forward;

        ApplyEulerDelta(frame, HumanBodyBones.Spine, _lastSample.SpineDeg * w, right, up, forward);
        ApplyEulerDelta(frame, HumanBodyBones.Chest, _lastSample.ChestDeg * w, right, up, forward);
        ApplyEulerDelta(frame, HumanBodyBones.Neck, _lastSample.NeckDeg * w, right, up, forward);
        ApplyEulerDelta(frame, HumanBodyBones.Head, _lastSample.HeadDeg * w, right, up, forward);

        ApplyEulerDelta(frame, HumanBodyBones.LeftUpperArm, _lastSample.LeftArmDeg * w, right, up, forward);
        ApplyEulerDelta(frame, HumanBodyBones.LeftLowerArm, _lastSample.LeftForearmDeg * w, right, up, forward);
        ApplyEulerDelta(frame, HumanBodyBones.RightUpperArm, _lastSample.RightArmDeg * w, right, up, forward);
        ApplyEulerDelta(frame, HumanBodyBones.RightLowerArm, _lastSample.RightForearmDeg * w, right, up, forward);
        ApplyEulerDelta(frame, HumanBodyBones.RightHand, _lastSample.RightHandDeg * w, right, up, forward);

        ApplyFingerCurl(frame, LeftFingerBones, _lastSample.LeftFingerCurlDeg * w, forward);
        ApplyFingerCurl(frame, RightFingerBones, -_lastSample.RightFingerCurlDeg * w, forward);
    }

    public static SampledBeat Evaluate(BenchmarkSpec spec, float timeSec)
    {
        if (spec == null || spec.keyframes == null || spec.keyframes.Length == 0)
            return default;

        KeyframeSpec[] keys = spec.keyframes;
        if (timeSec <= keys[0].t) return FromKeyframe(keys[0]);
        int last = keys.Length - 1;
        if (timeSec >= keys[last].t) return FromKeyframe(keys[last]);

        int idx = 0;
        for (int i = 0; i < last; i++)
        {
            if (timeSec >= keys[i].t && timeSec <= keys[i + 1].t)
            {
                idx = i;
                break;
            }
        }

        KeyframeSpec a = keys[idx];
        KeyframeSpec b = keys[idx + 1];
        float span = Mathf.Max(1e-4f, b.t - a.t);
        float u = SmoothStep(Mathf.Clamp01((timeSec - a.t) / span));
        return LerpSample(FromKeyframe(a), FromKeyframe(b), u);
    }

    private void QueueDueCaptures(float timeSec)
    {
        if (_spec?.captureBeats == null) return;
        for (int i = 0; i < _spec.captureBeats.Length; i++)
        {
            CaptureBeat beat = _spec.captureBeats[i];
            if (beat == null || string.IsNullOrWhiteSpace(beat.tag)) continue;
            if (timeSec >= beat.timeSec && _capturedTags.Add(beat.tag))
                _pendingCaptures.Enqueue(beat.tag);
        }
    }

    private void ReleaseLookAtOwnership()
    {
        if (_lookAt == null) return;
        _lookAt.SetBenchmarkEyeOverride(false, Vector2.zero, suppressBody: false);
    }

    private static void ApplyEulerDelta(PoseFrame frame, HumanBodyBones bone, Vector3 deg,
        Vector3 right, Vector3 up, Vector3 forward)
    {
        if (!frame.HasBone(bone)) return;
        if (Mathf.Abs(deg.y) > 0.005f) frame.AddWorldRotation(bone, up, deg.y);
        if (Mathf.Abs(deg.x) > 0.005f) frame.AddWorldRotation(bone, right, deg.x);
        if (Mathf.Abs(deg.z) > 0.005f) frame.AddWorldRotation(bone, forward, deg.z);
    }

    private static void ApplyFingerCurl(PoseFrame frame, HumanBodyBones[] bones, float curlDeg, Vector3 axis)
    {
        if (Mathf.Abs(curlDeg) < 0.05f) return;
        for (int i = 0; i < bones.Length; i++)
        {
            if (!frame.HasBone(bones[i])) continue;
            float scale = (i % 2 == 0) ? 0.55f : 0.45f;
            frame.AddWorldRotation(bones[i], axis, curlDeg * scale);
        }
    }

    private static SampledBeat FromKeyframe(KeyframeSpec k)
    {
        return new SampledBeat
        {
            Weight = Mathf.Clamp01(k.weight),
            EyeDeg = new Vector2(k.eyeYawDeg, k.eyePitchDeg),
            SpineDeg = ToVec3(k.spineDeg),
            ChestDeg = ToVec3(k.chestDeg),
            NeckDeg = ToVec3(k.neckDeg),
            HeadDeg = ToVec3(k.headDeg),
            LeftArmDeg = ToVec3(k.leftArmDeg),
            LeftForearmDeg = ToVec3(k.leftForearmDeg),
            RightArmDeg = ToVec3(k.rightArmDeg),
            RightForearmDeg = ToVec3(k.rightForearmDeg),
            RightHandDeg = ToVec3(k.rightHandDeg),
            LeftFingerCurlDeg = k.leftFingerCurlDeg,
            RightFingerCurlDeg = k.rightFingerCurlDeg,
        };
    }

    private static SampledBeat LerpSample(SampledBeat a, SampledBeat b, float t)
    {
        return new SampledBeat
        {
            Weight = Mathf.Lerp(a.Weight, b.Weight, t),
            EyeDeg = Vector2.Lerp(a.EyeDeg, b.EyeDeg, t),
            SpineDeg = Vector3.Lerp(a.SpineDeg, b.SpineDeg, t),
            ChestDeg = Vector3.Lerp(a.ChestDeg, b.ChestDeg, t),
            NeckDeg = Vector3.Lerp(a.NeckDeg, b.NeckDeg, t),
            HeadDeg = Vector3.Lerp(a.HeadDeg, b.HeadDeg, t),
            LeftArmDeg = Vector3.Lerp(a.LeftArmDeg, b.LeftArmDeg, t),
            LeftForearmDeg = Vector3.Lerp(a.LeftForearmDeg, b.LeftForearmDeg, t),
            RightArmDeg = Vector3.Lerp(a.RightArmDeg, b.RightArmDeg, t),
            RightForearmDeg = Vector3.Lerp(a.RightForearmDeg, b.RightForearmDeg, t),
            RightHandDeg = Vector3.Lerp(a.RightHandDeg, b.RightHandDeg, t),
            LeftFingerCurlDeg = Mathf.Lerp(a.LeftFingerCurlDeg, b.LeftFingerCurlDeg, t),
            RightFingerCurlDeg = Mathf.Lerp(a.RightFingerCurlDeg, b.RightFingerCurlDeg, t),
        };
    }

    private static SampledBeat ScaleSample(SampledBeat s, float scale)
    {
        s.Weight *= scale;
        return s;
    }

    private static Vector3 ToVec3(float[] arr)
    {
        if (arr == null || arr.Length < 3) return Vector3.zero;
        return new Vector3(arr[0], arr[1], arr[2]);
    }

    private static float SmoothStep(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);
    }
}
