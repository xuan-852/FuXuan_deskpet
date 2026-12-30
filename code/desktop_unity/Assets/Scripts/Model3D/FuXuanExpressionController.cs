using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3D 符玄四轨道表情与五元音口型控制器（Phase B）：
/// - 四独立表情通道：眉（Brow，领先眼/嘴 0.04s≈2 帧启动实现动漫预备动作）、眼（Eye，与自动眨眼零冲突）、
///   嘴（Mouth，待机微笑 + 文本驱动 あ/い/う/え/お 连续音节口型）、腮红/贴花（Blush，慢升慢褪）；
/// - 严格屏蔽 mmd_sdef_* 辅助形态键，仅驱动官方模型的 65 个真实表情 BlendShape；
/// - 保留 SetEyeTarget 兜底，默认由 FuXuanLookAtController 执行眼→头→胸分层视线追踪。
/// </summary>
[DefaultExecutionOrder(0)]
public class FuXuanExpressionController : MonoBehaviour
{
    public enum FacialTrack
    {
        Brow = 0,
        Eye = 1,
        Mouth = 2,
        Blush = 3
    }

    private struct TrackState
    {
        public string ActivePreset;
        public string PendingPreset;
        public float DelayRemaining;
        public float OverrideUntil;
        public bool HasOverride;
    }

    private struct SyllableStep
    {
        public string VowelKey; // "あ" / "い" / "う" / "え" / "お" / null(停顿)
        public float Duration;
        public float Intensity;
    }

    private const float BlinkCloseDuration = 0.055f;
    private const float BlinkHoldDuration = 0.015f;
    private const float BlinkOpenDuration = 0.095f;
    private const float TotalBlinkDuration = BlinkCloseDuration + BlinkHoldDuration + BlinkOpenDuration;
    private const float DefaultExpressionDuration = 4.5f;
    public const float BrowAnticipationLeadSeconds = 0.04f; // ~2 帧 @60fps 眉毛先行预备动作

    private static readonly string[] BrowKeys =
    {
        "怒り", "怒り-", "怒り2", "下", "上", "困る",
        "にこり", "にこり2", "敌意1", "敌意2", "ｷﾘｯ1", "ｷﾘｯ2"
    };

    private static readonly string[] EyeKeys =
    {
        "びっくり", "びっくり1", "びっくり2", "びっくり3",
        "じと目", "じと目1", "まばたき",
        "ウィンク", "ウィンク右", "ウィンク２", "ｳｨﾝｸ２右",
        "笑い", "笑い1", "なごみ", "はちゅ目"
    };

    private static readonly string[] MouthKeys =
    {
        "あ", "あ3", "あ4", "い", "い1", "い2", "い3", "い4", "い5",
        "う", "え", "え1", "え2", "お", "お1", "お2", "お3",
        "倒ω", "倒ω2", "□", "□1", "口下", "口上", "口横缩げ", "口横広げ",
        "口角下げ", "口角下げ0", "口角下げ1", "口角下げ2", "口角下げ3",
        "にやり２", "にやり3", "口角上げ", "ワ", "ワ1", "ワ3"
    };

    private static readonly string[] BlushKeys =
    {
        "照れ", "はぅ"
    };

    private static readonly string[] VowelOrder = { "あ", "い", "う", "え", "お" };

    private SkinnedMeshRenderer _meshRenderer;
    private Mesh _mesh;
    private readonly Dictionary<string, int> _blendShapeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _indexToName = new Dictionary<int, string>();
    private readonly Dictionary<int, FacialTrack> _indexToTrack = new Dictionary<int, FacialTrack>();
    private readonly Dictionary<int, float> _targetWeights = new Dictionary<int, float>();
    private readonly Dictionary<int, float> _currentWeights = new Dictionary<int, float>();
    private readonly List<int> _managedIndices = new List<int>();

    private readonly TrackState[] _tracks = new TrackState[4];

    // 兜底眼球跟随（当未挂载 FuXuanLookAtController 时启用）
    private Transform _headBone;
    private Transform _leftEyeBone;
    private Transform _rightEyeBone;
    private Quaternion _leftEyeRestLocal;
    private Quaternion _rightEyeRestLocal;
    private float _eyeTargetX;
    private float _eyeTargetY;
    private float _eyeSmoothX;
    private float _eyeSmoothY;
    private bool _externalLookAtActive;

    // 眨眼状态（零冲突独立曲线）
    private float _clock;
    private float _nextBlinkAt = 2.6f;
    private float _blinkTimer = -1f;
    private bool _doubleBlinkPending;

    // 整体主表情状态
    private string _activeExpression = "neutral";
    private float _expressionUntil = -1f;

    // 五元音连续口型队列
    private readonly List<SyllableStep> _syllableQueue = new List<SyllableStep>();
    private int _syllableIndex;
    private float _syllableElapsed;
    private float _speakUntil = -1f;
    private float _speakPhase;
    private float _lipSyncBlend;
    private readonly float[] _vowelWeights = new float[5]; // あ, い, う, え, お

    // 外部 VMD 舞蹈原版面部 Morph 覆盖通道（零 SDEF 触碰）
    private readonly Dictionary<int, float> _externalMorphTargets = new Dictionary<int, float>();
    private float _externalMorphWeight;
    private bool _allowNaturalBlink;

    private static readonly Dictionary<string, (string key, float weight)[]> BrowPresets =
        new Dictionary<string, (string key, float weight)[]>(StringComparer.OrdinalIgnoreCase)
    {
        { "neutral",   new[] { ("にこり2", 14f) } },
        { "happy",     new[] { ("にこり", 42f), ("上", 12f) } },
        { "smile",     new[] { ("にこり", 54f) } },
        { "wink",      new[] { ("にこり", 46f), ("上", 10f) } },
        { "wink_right",new[] { ("にこり", 46f), ("上", 10f) } },
        { "angry",     new[] { ("怒り", 86f), ("敌意1", 40f) } },
        { "sad",       new[] { ("困る", 84f) } },
        { "tear",      new[] { ("困る", 90f) } },
        { "surprise",  new[] { ("上", 62f) } },
        { "sleepy",    new[] { ("困る", 18f), ("下", 26f) } },
        { "blush",     new[] { ("にこり2", 48f), ("困る", 16f) } },
        { "shy",       new[] { ("困る", 32f), ("にこり2", 44f) } },
        { "confused",  new[] { ("困る", 42f), ("下", 18f) } },
        { "think",     new[] { ("ｷﾘｯ1", 34f), ("困る", 20f) } },
        { "love",      new[] { ("にこり", 58f), ("上", 12f) } },
        { "smug",      new[] { ("ｷﾘｯ1", 58f), ("上", 10f) } },
    };

    private static readonly Dictionary<string, (string key, float weight)[]> EyePresets =
        new Dictionary<string, (string key, float weight)[]>(StringComparer.OrdinalIgnoreCase)
    {
        { "neutral",   new[] { ("びっくり", 18f) } },
        { "happy",     new[] { ("笑い", 76f) } },
        { "smile",     new[] { ("びっくり", 16f), ("なごみ", 22f) } },
        { "wink",      new[] { ("ウィンク", 94f), ("びっくり", 14f) } },
        { "wink_right",new[] { ("ウィンク右", 94f), ("びっくり", 14f) } },
        { "angry",     new[] { ("じと目", 34f) } },
        { "sad",       new[] { ("じと目", 24f) } },
        { "tear",      new[] { ("じと目", 28f), ("なごみ", 20f) } },
        { "surprise",  new[] { ("びっくり", 86f) } },
        { "sleepy",    new[] { ("なごみ", 58f), ("じと目", 44f), ("まばたき", 22f) } },
        { "blush",     new[] { ("びっくり", 16f), ("なごみ", 18f) } },
        { "shy",       new[] { ("なごみ", 34f), ("じと目1", 18f) } },
        { "confused",  new[] { ("じと目", 72f) } },
        { "think",     new[] { ("じと目1", 36f), ("びっくり", 10f) } },
        { "love",      new[] { ("はちゅ目", 82f) } },
        { "smug",      new[] { ("じと目1", 48f) } },
    };

    private static readonly Dictionary<string, (string key, float weight)[]> MouthPresets =
        new Dictionary<string, (string key, float weight)[]>(StringComparer.OrdinalIgnoreCase)
    {
        { "neutral",   new[] { ("口角上げ", 36f) } },
        { "happy",     new[] { ("ワ", 46f), ("口角上げ", 58f) } },
        { "smile",     new[] { ("口角上げ", 54f) } },
        { "wink",      new[] { ("ワ1", 34f), ("口角上げ", 52f) } },
        { "wink_right",new[] { ("ワ1", 34f), ("口角上げ", 52f) } },
        { "angry",     new[] { ("口角下げ", 54f), ("口横缩げ", 18f) } },
        { "sad",       new[] { ("口角下げ2", 52f) } },
        { "tear",      new[] { ("口角下げ1", 48f), ("う", 14f) } },
        { "surprise",  new[] { ("お", 44f) } },
        { "sleepy",    new[] { ("う", 18f), ("口角上げ", 12f) } },
        { "blush",     new[] { ("口角上げ", 40f), ("倒ω", 18f) } },
        { "shy",       new[] { ("倒ω", 28f), ("口角上げ", 30f) } },
        { "confused",  new[] { ("倒ω", 38f) } },
        { "think",     new[] { ("口横缩げ", 22f), ("口角上げ", 14f) } },
        { "love",      new[] { ("ワ", 42f), ("口角上げ", 52f) } },
        { "smug",      new[] { ("にやり２", 66f), ("口角上げ", 24f) } },
    };

    private static readonly Dictionary<string, (string key, float weight)[]> BlushPresets =
        new Dictionary<string, (string key, float weight)[]>(StringComparer.OrdinalIgnoreCase)
    {
        { "neutral",   Array.Empty<(string, float)>() },
        { "happy",     new[] { ("照れ", 26f) } },
        { "smile",     new[] { ("照れ", 12f) } },
        { "wink",      new[] { ("照れ", 22f) } },
        { "wink_right",new[] { ("照れ", 22f) } },
        { "angry",     Array.Empty<(string, float)>() },
        { "sad",       new[] { ("はぅ", 34f) } },
        { "tear",      new[] { ("はぅ", 68f) } },
        { "surprise",  Array.Empty<(string, float)>() },
        { "sleepy",    new[] { ("照れ", 16f) } },
        { "blush",     new[] { ("照れ", 92f) } },
        { "shy",       new[] { ("照れ", 84f), ("はぅ", 22f) } },
        { "confused",  Array.Empty<(string, float)>() },
        { "think",     Array.Empty<(string, float)>() },
        { "love",      new[] { ("照れ", 82f) } },
        { "smug",      Array.Empty<(string, float)>() },
    };

    private static readonly Dictionary<string, string> AliasMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "开心", "happy" }, { "高兴", "happy" }, { "笑", "happy" }, { "大笑", "happy" },
        { "微笑", "smile" }, { "喜", "smile" }, { "温柔", "smile" },
        { "眨眼", "wink" }, { "俏皮", "wink" },
        { "右眨眼", "wink_right" },
        { "生气", "angry" }, { "愤怒", "angry" }, { "怒", "angry" }, { "气鼓鼓", "angry" },
        { "伤心", "sad" }, { "难过", "sad" }, { "悲伤", "sad" }, { "失落", "sad" },
        { "哭", "tear" }, { "哭腔", "tear" }, { "泪目", "tear" }, { "委屈", "tear" },
        { "惊讶", "surprise" }, { "震惊", "surprise" }, { "吃惊", "surprise" }, { "surprised", "surprise" },
        { "困", "sleepy" }, { "困倦", "sleepy" }, { "疲劳", "sleepy" }, { "打哈欠", "sleepy" },
        { "害羞", "blush" }, { "脸红", "blush" }, { "羞涩", "shy" }, { "embarrassed", "blush" },
        { "困惑", "confused" }, { "疑惑", "confused" }, { "迷茫", "confused" }, { "吐槽", "confused" }, { "confuse", "confused" },
        { "思考", "think" }, { "思索", "think" }, { "认真", "think" }, { "focus", "think" },
        { "爱", "love" }, { "喜欢", "love" }, { "心动", "love" }, { "比心", "love" },
        { "得意", "smug" }, { "自信", "smug" }, { "傲娇", "smug" },
        { "平静", "neutral" }, { "默认", "neutral" }, { "default", "neutral" },
    };

    public string ActiveExpression => _activeExpression;
    public bool IsSpeaking => _clock < _speakUntil || _syllableIndex < _syllableQueue.Count;
    public float CurrentLipSyncBlend => _lipSyncBlend;

    public void SetExternalLookAtActive(bool active)
    {
        _externalLookAtActive = active;
    }

    public void Initialize(GameObject modelRoot)
    {
        _blendShapeIndex.Clear();
        _indexToName.Clear();
        _indexToTrack.Clear();
        _targetWeights.Clear();
        _currentWeights.Clear();
        _managedIndices.Clear();
        _syllableQueue.Clear();
        _syllableIndex = 0;
        _syllableElapsed = 0f;
        _clock = 0f;
        _expressionUntil = -1f;
        _speakUntil = -1f;
        _lipSyncBlend = 0f;
        Array.Clear(_vowelWeights, 0, _vowelWeights.Length);

        for (int t = 0; t < 4; t++)
        {
            _tracks[t] = new TrackState
            {
                ActivePreset = "neutral",
                PendingPreset = null,
                DelayRemaining = 0f,
                OverrideUntil = -1f,
                HasOverride = false
            };
        }

        if (modelRoot == null) return;

        var browSet = new HashSet<string>(BrowKeys, StringComparer.Ordinal);
        var eyeSet = new HashSet<string>(EyeKeys, StringComparer.Ordinal);
        var mouthSet = new HashSet<string>(MouthKeys, StringComparer.Ordinal);
        var blushSet = new HashSet<string>(BlushKeys, StringComparer.Ordinal);

        _meshRenderer = modelRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
        _mesh = _meshRenderer != null ? _meshRenderer.sharedMesh : null;
        if (_mesh != null)
        {
            for (int i = 0; i < _mesh.blendShapeCount; i++)
            {
                string shapeName = _mesh.GetBlendShapeName(i);
                if (shapeName.StartsWith("mmd_sdef_", StringComparison.OrdinalIgnoreCase))
                    continue; // 严禁驱动 SDEF 辅助形态键

                _blendShapeIndex[shapeName] = i;
                _indexToName[i] = shapeName;
                if (browSet.Contains(shapeName)) _indexToTrack[i] = FacialTrack.Brow;
                else if (eyeSet.Contains(shapeName)) _indexToTrack[i] = FacialTrack.Eye;
                else if (blushSet.Contains(shapeName)) _indexToTrack[i] = FacialTrack.Blush;
                else if (mouthSet.Contains(shapeName)) _indexToTrack[i] = FacialTrack.Mouth;
                else _indexToTrack[i] = FacialTrack.Mouth;

                _targetWeights[i] = 0f;
                _currentWeights[i] = 0f;
                _managedIndices.Add(i);
            }
        }

        _headBone = FindTransformRecursive(modelRoot.transform, "頭");
        _leftEyeBone = FindTransformRecursive(modelRoot.transform, "目.L");
        _rightEyeBone = FindTransformRecursive(modelRoot.transform, "目.R");
        if (_leftEyeBone != null) _leftEyeRestLocal = _leftEyeBone.localRotation;
        if (_rightEyeBone != null) _rightEyeRestLocal = _rightEyeBone.localRotation;

        RebuildTrackTargets();
        // 首帧直接对齐待机中性微表情，避免首帧突跳
        for (int i = 0; i < _managedIndices.Count; i++)
        {
            int idx = _managedIndices[i];
            float v = _targetWeights[idx];
            _currentWeights[idx] = v;
            _meshRenderer?.SetBlendShapeWeight(idx, v);
        }
        ScheduleNextBlink();
    }

    public void PlayExpression(string rawName, float duration = DefaultExpressionDuration)
    {
        string normalized = NormalizeExpressionName(rawName);
        bool changing = !string.Equals(_activeExpression, normalized, StringComparison.OrdinalIgnoreCase);
        _activeExpression = normalized;
        _expressionUntil = normalized == "neutral" ? -1f : _clock + Mathf.Max(0.4f, duration);

        // 动漫微表情预备法则：眉毛立即启动，眼/嘴滞后 ~2 帧（0.04s），腮红暖升
        SetTrackTarget(FacialTrack.Brow, normalized, delaySec: 0f);
        SetTrackTarget(FacialTrack.Eye, normalized, delaySec: changing ? BrowAnticipationLeadSeconds : 0f);
        SetTrackTarget(FacialTrack.Mouth, normalized, delaySec: changing ? BrowAnticipationLeadSeconds : 0f);
        SetTrackTarget(FacialTrack.Blush, normalized, delaySec: changing ? BrowAnticipationLeadSeconds * 1.5f : 0f);
        RebuildTrackTargets();
    }

    public void SetTrackOverride(FacialTrack track, string rawPreset, float duration)
    {
        int ti = (int)track;
        if (string.IsNullOrWhiteSpace(rawPreset))
        {
            _tracks[ti].HasOverride = false;
            _tracks[ti].OverrideUntil = -1f;
            _tracks[ti].ActivePreset = _activeExpression;
            _tracks[ti].PendingPreset = null;
            _tracks[ti].DelayRemaining = 0f;
        }
        else
        {
            string normalized = NormalizeExpressionName(rawPreset);
            _tracks[ti].HasOverride = true;
            _tracks[ti].OverrideUntil = duration > 0f ? _clock + duration : -1f;
            _tracks[ti].ActivePreset = normalized;
            _tracks[ti].PendingPreset = null;
            _tracks[ti].DelayRemaining = 0f;
        }
        RebuildTrackTargets();
    }

    public void ClearTrackOverrides()
    {
        for (int t = 0; t < 4; t++)
        {
            _tracks[t].HasOverride = false;
            _tracks[t].OverrideUntil = -1f;
            _tracks[t].ActivePreset = _activeExpression;
            _tracks[t].PendingPreset = null;
            _tracks[t].DelayRemaining = 0f;
        }
        RebuildTrackTargets();
    }

    /// <summary>
    /// 根据对话文本生成 あ/い/う/え/お 连续音节口型序列（含标点呼吸停顿）。
    /// </summary>
    public void SpeakText(string text, float durationOverride = -1f)
    {
        _syllableQueue.Clear();
        _syllableIndex = 0;
        _syllableElapsed = 0f;

        if (string.IsNullOrWhiteSpace(text))
        {
            if (durationOverride > 0f) PulseSpeaking(durationOverride);
            return;
        }

        string trimmed = text.Trim();
        int maxChars = Mathf.Min(trimmed.Length, 120);
        float totalDur = 0f;
        for (int i = 0; i < maxChars; i++)
        {
            char c = trimmed[i];
            if (char.IsWhiteSpace(c)) continue;

            if (IsSentencePause(c))
            {
                _syllableQueue.Add(new SyllableStep { VowelKey = null, Duration = 0.22f, Intensity = 0f });
                totalDur += 0.22f;
                continue;
            }
            if (IsClausePause(c))
            {
                _syllableQueue.Add(new SyllableStep { VowelKey = null, Duration = 0.13f, Intensity = 0f });
                totalDur += 0.13f;
                continue;
            }

            string vowel = MapCharToJapaneseVowel(c, i);
            float dur = 0.125f + ((c + i) % 3) * 0.022f;
            float intensity = 0.68f + ((c * 7 + i * 3) % 4) * 0.08f;
            _syllableQueue.Add(new SyllableStep { VowelKey = vowel, Duration = dur, Intensity = intensity });
            totalDur += dur;
        }

        if (_syllableQueue.Count == 0)
        {
            PulseSpeaking(durationOverride > 0f ? durationOverride : 1.0f);
            return;
        }

        if (durationOverride > 0.2f && totalDur > 0.01f)
        {
            float scale = Mathf.Clamp(durationOverride / totalDur, 0.45f, 1.85f);
            for (int i = 0; i < _syllableQueue.Count; i++)
            {
                var step = _syllableQueue[i];
                step.Duration *= scale;
                _syllableQueue[i] = step;
            }
            totalDur *= scale;
        }

        // 限制单次文本口型总时长在舒适范围（最长 ~9 秒）
        _speakUntil = Mathf.Max(_speakUntil, _clock + Mathf.Min(totalDur, 9.0f));
    }

    public void PulseSpeaking(float duration)
    {
        _speakUntil = Mathf.Max(_speakUntil, _clock + Mathf.Max(0.15f, duration));
    }

    public void StopSpeaking()
    {
        _speakUntil = _clock;
        _syllableQueue.Clear();
        _syllableIndex = 0;
        _syllableElapsed = 0f;
    }

    public void SetExternalMorphFrame(string[] morphNames, float[] morphWeights, float weight,
        bool allowNaturalBlink = false)
    {
        _allowNaturalBlink = allowNaturalBlink;
        _externalMorphTargets.Clear();
        _externalMorphWeight = Mathf.Clamp01(weight);
        if (_externalMorphWeight <= 0.001f || morphNames == null || morphWeights == null)
        {
            _externalMorphWeight = 0f;
            return;
        }
        int count = Mathf.Min(morphNames.Length, morphWeights.Length);
        for (int i = 0; i < count; i++)
        {
            string name = morphNames[i];
            if (string.IsNullOrEmpty(name) || name.StartsWith("mmd_sdef_", StringComparison.OrdinalIgnoreCase))
                continue;
            if (_blendShapeIndex.TryGetValue(name, out int idx))
                _externalMorphTargets[idx] = Mathf.Clamp(morphWeights[i], 0f, 100f);
        }
    }

    public void ClearExternalMorphFrame()
    {
        _externalMorphTargets.Clear();
        _externalMorphWeight = 0f;
    }

    public void SetEyeTarget(float? targetX, float? targetY)
    {
        _eyeTargetX = targetX.HasValue ? Mathf.Clamp(targetX.Value, -1f, 1f) : 0f;
        _eyeTargetY = targetY.HasValue ? Mathf.Clamp(targetY.Value, -1f, 1f) : 0f;
    }

    public string GetActiveTrackPreset(FacialTrack track) => _tracks[(int)track].ActivePreset;

    public float GetBlendShapeCurrentWeight(string shapeName)
    {
        if (string.IsNullOrEmpty(shapeName)) return 0f;
        if (_blendShapeIndex.TryGetValue(shapeName, out int idx) && _currentWeights.TryGetValue(idx, out float w))
            return w;
        return 0f;
    }

    private bool _microLifeBlinkOwner;

    internal void SetMicroLifeBlinkOwner(bool owned) => _microLifeBlinkOwner = owned;

    internal void PresentMicroLifeBlink(int index, float closure)
    {
        if (_meshRenderer == null || !_currentWeights.TryGetValue(index, out float baseWeight) ||
            SuppressesAutomaticBlink(_tracks[(int)FacialTrack.Eye].ActivePreset))
            return;

        _meshRenderer.SetBlendShapeWeight(index, Mathf.Max(baseWeight, 100f * closure));
    }

    private static bool SuppressesAutomaticBlink(string eyePreset) =>
        eyePreset == "happy" || eyePreset == "wink" || eyePreset == "wink_right";

    private void Update()
    {
        Step(Time.deltaTime);
    }

    public void Step(float rawDt)
    {
        if (_meshRenderer == null || _mesh == null) return;

        float dt = Mathf.Clamp(rawDt > 0f ? rawDt : 0.016f, 0.001f, 0.05f);
        _clock += dt;

        bool dirtyTargets = false;

        if (_expressionUntil > 0f && _clock >= _expressionUntil)
        {
            _activeExpression = "neutral";
            _expressionUntil = -1f;
            SetTrackTarget(FacialTrack.Brow, "neutral", 0f);
            SetTrackTarget(FacialTrack.Eye, "neutral", BrowAnticipationLeadSeconds);
            SetTrackTarget(FacialTrack.Mouth, "neutral", BrowAnticipationLeadSeconds);
            SetTrackTarget(FacialTrack.Blush, "neutral", BrowAnticipationLeadSeconds);
            dirtyTargets = true;
        }

        for (int t = 0; t < 4; t++)
        {
            if (_tracks[t].HasOverride && _tracks[t].OverrideUntil > 0f && _clock >= _tracks[t].OverrideUntil)
            {
                _tracks[t].HasOverride = false;
                _tracks[t].OverrideUntil = -1f;
                _tracks[t].ActivePreset = _activeExpression;
                _tracks[t].PendingPreset = null;
                _tracks[t].DelayRemaining = 0f;
                dirtyTargets = true;
            }

            if (_tracks[t].PendingPreset != null)
            {
                _tracks[t].DelayRemaining -= dt;
                if (_tracks[t].DelayRemaining <= 0f)
                {
                    _tracks[t].ActivePreset = _tracks[t].PendingPreset;
                    _tracks[t].PendingPreset = null;
                    _tracks[t].DelayRemaining = 0f;
                    dirtyTargets = true;
                }
            }
        }

        if (dirtyTargets)
            RebuildTrackTargets();

        float blinkWeight = _microLifeBlinkOwner ? 0f : EvaluateBlinkWeight(dt);
        EvaluateSpeakingVowels(dt);

        string activeEyePreset = _tracks[(int)FacialTrack.Eye].ActivePreset;
        bool suppressFullBlink = SuppressesAutomaticBlink(activeEyePreset);

        for (int i = 0; i < _managedIndices.Count; i++)
        {
            int idx = _managedIndices[i];
            float target = _targetWeights[idx];
            string shapeName = _indexToName[idx];
            FacialTrack track = _indexToTrack[idx];

            if (_externalMorphWeight > 0.005f)
            {
                float extVal = _externalMorphTargets.TryGetValue(idx, out float v) ? v : 0f;
                // 若原版 VMD 本身不含待机微笑基底，在无嘴部关键帧时保留柔和微微笑容
                if (shapeName == "口角上げ" && extVal < 1f)
                    extVal = 24f;
                target = Mathf.Lerp(target, extVal, _externalMorphWeight);
                // A daily expression may hold the eyes closed on purpose.
                // Use the larger closure to keep spontaneous blinks independent
                // of that intent, without competing with authored clip tracks.
                if (_allowNaturalBlink && !suppressFullBlink && shapeName == "まばたき")
                    target = Mathf.Max(target,blinkWeight);
            }
            else if (shapeName == "まばたき")
            {
                if (!suppressFullBlink)
                    target = Mathf.Max(target, blinkWeight);
            }
            else if (track == FacialTrack.Mouth && _lipSyncBlend > 0.005f)
            {
                int vowelIdx = GetVowelIndex(shapeName);
                if (vowelIdx >= 0)
                {
                    target = Mathf.Max(target * (1f - _lipSyncBlend * 0.65f), _vowelWeights[vowelIdx]);
                }
                else if (shapeName == "口角上げ")
                {
                    // 说话时温和减弱静态微笑幅度，防嘴角撕裂
                    target *= Mathf.Lerp(1f, 0.45f, _lipSyncBlend);
                }
                else
                {
                    target *= Mathf.Lerp(1f, 0.25f, _lipSyncBlend);
                }
            }

            float cur = _currentWeights[idx];
            float speed = GetTrackBlendSpeed(track, target > cur);
            float alpha = 1f - Mathf.Exp(-speed * dt);
            cur = Mathf.Lerp(cur, target, alpha);
            if (Mathf.Abs(cur - target) < 0.05f) cur = target;
            _currentWeights[idx] = cur;
            _meshRenderer.SetBlendShapeWeight(idx, cur);
        }

        if (!_externalLookAtActive)
            UpdateFallbackEyeFollow(dt);
    }

    private void SetTrackTarget(FacialTrack track, string presetName, float delaySec)
    {
        int ti = (int)track;
        if (_tracks[ti].HasOverride) return;

        if (delaySec <= 0.0001f)
        {
            _tracks[ti].ActivePreset = presetName;
            _tracks[ti].PendingPreset = null;
            _tracks[ti].DelayRemaining = 0f;
        }
        else
        {
            _tracks[ti].PendingPreset = presetName;
            _tracks[ti].DelayRemaining = delaySec;
        }
    }

    private void RebuildTrackTargets()
    {
        for (int i = 0; i < _managedIndices.Count; i++)
            _targetWeights[_managedIndices[i]] = 0f;

        ApplyTrackPreset(BrowPresets, _tracks[(int)FacialTrack.Brow].ActivePreset);
        ApplyTrackPreset(EyePresets, _tracks[(int)FacialTrack.Eye].ActivePreset);
        ApplyTrackPreset(MouthPresets, _tracks[(int)FacialTrack.Mouth].ActivePreset);
        ApplyTrackPreset(BlushPresets, _tracks[(int)FacialTrack.Blush].ActivePreset);
    }

    private void ApplyTrackPreset(Dictionary<string, (string key, float weight)[]> table, string presetName)
    {
        if (string.IsNullOrEmpty(presetName) || !table.TryGetValue(presetName, out var pairs))
            table.TryGetValue("neutral", out pairs);
        if (pairs == null) return;

        for (int i = 0; i < pairs.Length; i++)
        {
            if (_blendShapeIndex.TryGetValue(pairs[i].key, out int idx))
                _targetWeights[idx] = Mathf.Clamp(pairs[i].weight, 0f, 100f);
        }
    }

    private static float GetTrackBlendSpeed(FacialTrack track, bool rising)
    {
        switch (track)
        {
            case FacialTrack.Brow:  return rising ? 18f : 11f;
            case FacialTrack.Eye:   return rising ? 16f : 12f;
            case FacialTrack.Mouth: return rising ? 20f : 14f;
            case FacialTrack.Blush: return rising ? 4.8f : 2.4f;
            default:                return 12f;
        }
    }

    private string NormalizeExpressionName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "neutral";
        string key = raw.Trim();
        if (key.StartsWith("exp:", StringComparison.OrdinalIgnoreCase))
            key = key.Substring(4).Trim();
        if (AliasMap.TryGetValue(key, out string aliased))
            return aliased;
        if (BrowPresets.ContainsKey(key))
            return key.ToLowerInvariant();
        return "neutral";
    }

    private float EvaluateBlinkWeight(float dt)
    {
        if (_blinkTimer < 0f && _clock >= _nextBlinkAt)
            _blinkTimer = 0f;

        if (_blinkTimer < 0f) return 0f;

        _blinkTimer += dt;
        if (_blinkTimer >= TotalBlinkDuration)
        {
            _blinkTimer = -1f;
            if (_doubleBlinkPending)
            {
                _doubleBlinkPending = false;
                _nextBlinkAt = _clock + 0.085f;
            }
            else
            {
                ScheduleNextBlink();
            }
            return 0f;
        }

        // 快速闭眼（0.055s）→ 轻微停留（0.015s）→ 柔顺睁眼（0.095s）
        if (_blinkTimer < BlinkCloseDuration)
        {
            float t = _blinkTimer / BlinkCloseDuration;
            return (t * t) * 100f;
        }
        if (_blinkTimer < BlinkCloseDuration + BlinkHoldDuration)
            return 100f;

        float openT = (_blinkTimer - BlinkCloseDuration - BlinkHoldDuration) / BlinkOpenDuration;
        float smooth = 1f - openT * openT * (3f - 2f * openT);
        return Mathf.Clamp01(smooth) * 100f;
    }

#if UNITY_EDITOR || FX_DAILY
    private System.Random _trialBlink;

    // Before frame zero of an offline take. Keep the ambient Unity RNG and
    // the expression tracks (including externally driven blinks) untouched.
    internal void InitialiseTrialBlink(int seed)
    {
        _trialBlink = new System.Random(seed);
        _blinkTimer = -1f;
        ScheduleNextBlink();
    }
#endif

    private void ScheduleNextBlink()
    {
#if UNITY_EDITOR || FX_DAILY
        if (_trialBlink != null)
        {
            _doubleBlinkPending = _trialBlink.NextDouble() < .18;
            _nextBlinkAt = _clock + 2.4f + (float)_trialBlink.NextDouble()*2.8f;
            return;
        }
#endif
        _doubleBlinkPending = UnityEngine.Random.value < 0.18f;
        _nextBlinkAt = _clock + UnityEngine.Random.Range(2.4f, 5.2f);
    }

    private void EvaluateSpeakingVowels(float dt)
    {
        float[] desired = { 0f, 0f, 0f, 0f, 0f };
        bool speakingNow = false;

        if (_syllableIndex < _syllableQueue.Count)
        {
            speakingNow = true;
            var step = _syllableQueue[_syllableIndex];
            _syllableElapsed += dt;
            float u = Mathf.Clamp01(_syllableElapsed / Mathf.Max(0.04f, step.Duration));
            // 音节包络：快速张口 + 自然收口，带协同发音过渡
            float env = Mathf.Sin(u * Mathf.PI);
            if (!string.IsNullOrEmpty(step.VowelKey))
            {
                int vIdx = GetVowelIndex(step.VowelKey);
                if (vIdx >= 0)
                    desired[vIdx] = env * step.Intensity * GetVowelMaxWeight(vIdx);
            }

            if (_syllableElapsed >= step.Duration)
            {
                _syllableElapsed -= step.Duration;
                _syllableIndex++;
            }
        }
        else if (_clock < _speakUntil)
        {
            speakingNow = true;
            _speakPhase += dt * 7.2f;
            float env = Mathf.Clamp01((_speakUntil - _clock) * 4.5f);
            int idx = Mathf.FloorToInt(_speakPhase) % VowelOrder.Length;
            float frac = _speakPhase - Mathf.Floor(_speakPhase);
            // 每隔 5 拍自然留一个极短换气
            float syllableWave = Mathf.Sin(frac * Mathf.PI);
            int nextIdx = (idx + 1) % VowelOrder.Length;
            desired[idx] = syllableWave * env * GetVowelMaxWeight(idx) * 0.85f;
            desired[nextIdx] = Mathf.Max(0f, frac - 0.55f) * 2f * env * GetVowelMaxWeight(nextIdx) * 0.35f;
        }

        _lipSyncBlend = Mathf.MoveTowards(_lipSyncBlend, speakingNow ? 1f : 0f, dt * (speakingNow ? 10f : 6.5f));
        float smooth = 1f - Mathf.Exp(-24f * dt);
        for (int i = 0; i < 5; i++)
            _vowelWeights[i] = Mathf.Lerp(_vowelWeights[i], desired[i], smooth);
    }

    private static int GetVowelIndex(string key)
    {
        switch (key)
        {
            case "あ": return 0;
            case "い": return 1;
            case "う": return 2;
            case "え": return 3;
            case "お": return 4;
            default:   return -1;
        }
    }

    private static float GetVowelMaxWeight(int vowelIdx)
    {
        switch (vowelIdx)
        {
            case 0: return 54f; // あ（开口最明显但保持精致少女嘴型）
            case 1: return 38f; // い
            case 2: return 36f; // う
            case 3: return 42f; // え
            case 4: return 46f; // お
            default: return 40f;
        }
    }

    private static bool IsSentencePause(char c)
    {
        return c == '。' || c == '！' || c == '？' || c == '!' || c == '?' || c == '…' || c == '\n';
    }

    private static bool IsClausePause(char c)
    {
        return c == '，' || c == '、' || c == ',' || c == '；' || c == ';' || c == '：' || c == ':';
    }

    private static string MapCharToJapaneseVowel(char c, int pos)
    {
        char lower = char.ToLowerInvariant(c);
        if (lower == 'a' || lower == 'あ' || lower == 'ア') return "あ";
        if (lower == 'i' || lower == 'y' || lower == 'い' || lower == 'イ') return "い";
        if (lower == 'u' || lower == 'w' || lower == 'う' || lower == 'ウ') return "う";
        if (lower == 'e' || lower == 'え' || lower == 'エ') return "え";
        if (lower == 'o' || lower == 'お' || lower == 'オ') return "お";

        // 中文字符与辅音按确定性分布映射到五元音，确保相邻字元音自然交替
        int bucket = (c * 31 + pos * 7) % 10;
        if (bucket <= 2) return "あ";
        if (bucket <= 4) return "い";
        if (bucket <= 6) return "う";
        if (bucket <= 7) return "え";
        return "お";
    }

    private void UpdateFallbackEyeFollow(float dt)
    {
        if (_headBone == null) return;
        float alpha = 1f - Mathf.Exp(-12f * dt);
        _eyeSmoothX = Mathf.Lerp(_eyeSmoothX, _eyeTargetX, alpha);
        _eyeSmoothY = Mathf.Lerp(_eyeSmoothY, _eyeTargetY, alpha);

        float yawDeg = _eyeSmoothX * 8.5f;
        float pitchDeg = _eyeSmoothY * 6.0f;

        ApplyEyeOffset(_leftEyeBone, _leftEyeRestLocal, yawDeg, pitchDeg);
        ApplyEyeOffset(_rightEyeBone, _rightEyeRestLocal, yawDeg, pitchDeg);
    }

    private void ApplyEyeOffset(Transform eye, Quaternion restLocal, float yawDeg, float pitchDeg)
    {
        if (eye == null || eye.parent == null) return;
        Vector3 localUp = eye.parent.InverseTransformDirection(_headBone.up);
        Vector3 localRight = eye.parent.InverseTransformDirection(_headBone.right);
        eye.localRotation = Quaternion.AngleAxis(yawDeg, localUp)
                          * Quaternion.AngleAxis(pitchDeg, localRight)
                          * restLocal;
    }

    private static Transform FindTransformRecursive(Transform parent, string targetName)
    {
        if (parent == null) return null;
        if (parent.name == targetName) return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var found = FindTransformRecursive(parent.GetChild(i), targetName);
            if (found != null) return found;
        }
        return null;
    }
}
