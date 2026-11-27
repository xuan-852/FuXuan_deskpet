using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3D 符玄表情与自然眨眼控制器：
/// - 自动自然眨眼（含偶发连眨）
/// - 对话/情绪 BlendShape 驱动（仅驱动真实表情键，绝不触碰 mmd_sdef_* 辅助变形）
/// - 鼠标注视眼球微动（目.L / 目.R）
/// </summary>
public class FuXuanExpressionController : MonoBehaviour
{
    private const float BlinkDuration = 0.16f;
    private const float DefaultExpressionDuration = 4.5f;

    private SkinnedMeshRenderer _meshRenderer;
    private Mesh _mesh;
    private readonly Dictionary<string, int> _blendShapeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<int, float> _targetWeights = new Dictionary<int, float>();
    private readonly Dictionary<int, float> _currentWeights = new Dictionary<int, float>();
    private readonly List<int> _managedIndices = new List<int>();

    // 眼球注视骨骼
    private Transform _headBone;
    private Transform _leftEyeBone;
    private Transform _rightEyeBone;
    private Quaternion _leftEyeRestLocal;
    private Quaternion _rightEyeRestLocal;
    private float _eyeTargetX;
    private float _eyeTargetY;
    private float _eyeSmoothX;
    private float _eyeSmoothY;

    // 眨眼计时
    private float _nextBlinkAt;
    private float _blinkTimer = -1f;
    private bool _doubleBlinkPending;

    // 当前活跃表情
    private string _activeExpression = "neutral";
    private float _expressionUntil = -1f;

    // 说话嘴型节奏（可选触发）
    private float _speakUntil = -1f;
    private float _speakPhase;

    private static readonly (string key, float weight)[] NeutralWeights =
    {
        ("にこり2", 14f),
        ("口角上げ", 36f),
        ("びっくり", 18f)
    };

    private static readonly Dictionary<string, (string key, float weight)[]> ExpressionPresets =
        new Dictionary<string, (string key, float weight)[]>(StringComparer.OrdinalIgnoreCase)
    {
        { "neutral", NeutralWeights },
        { "happy", new[] { ("笑い", 72f), ("にこり", 35f), ("口角上げ", 60f), ("照れ", 25f) } },
        { "smile", new[] { ("にこり", 78f), ("口角上げ", 50f) } },
        { "wink", new[] { ("ウィンク", 92f), ("にこり", 48f), ("口角上げ", 45f) } },
        { "angry", new[] { ("怒り", 86f), ("敌意1", 40f), ("口角下げ", 52f) } },
        { "sad", new[] { ("困る", 84f), ("はぅ", 35f), ("口角下げ2", 52f) } },
        { "tear", new[] { ("困る", 88f), ("はぅ", 65f), ("口角下げ1", 45f) } },
        { "surprise", new[] { ("びっくり", 85f), ("お", 36f), ("上", 25f) } },
        { "sleepy", new[] { ("なごみ", 55f), ("じと目", 42f), ("まばたき", 22f) } },
        { "blush", new[] { ("照れ", 100f), ("にこり2", 52f), ("口角上げ", 35f) } },
        { "confused", new[] { ("じと目", 78f), ("困る", 35f), ("倒ω", 35f) } },
        { "love", new[] { ("はちゅ目", 78f), ("照れ", 82f), ("にこり", 62f), ("口角上げ", 45f) } },
        { "smug", new[] { ("にやり２", 65f), ("じと目1", 45f), ("ｷﾘｯ1", 30f) } },
    };

    private static readonly Dictionary<string, string> AliasMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "开心", "happy" }, { "高兴", "happy" }, { "笑", "happy" },
        { "微笑", "smile" }, { "喜", "smile" },
        { "眨眼", "wink" },
        { "生气", "angry" }, { "愤怒", "angry" }, { "怒", "angry" },
        { "伤心", "sad" }, { "难过", "sad" }, { "悲伤", "sad" },
        { "哭", "tear" }, { "哭腔", "tear" }, { "泪目", "tear" },
        { "惊讶", "surprise" }, { "震惊", "surprise" }, { "吃惊", "surprise" },
        { "困", "sleepy" }, { "困倦", "sleepy" }, { "疲劳", "sleepy" },
        { "害羞", "blush" }, { "脸红", "blush" }, { "羞涩", "blush" },
        { "困惑", "confused" }, { "疑惑", "confused" }, { "迷茫", "confused" }, { "吐槽", "confused" },
        { "爱", "love" }, { "喜欢", "love" }, { "心动", "love" }, { "比心", "love" },
        { "得意", "smug" }, { "自信", "smug" },
        { "平静", "neutral" }, { "默认", "neutral" },
    };

    public string ActiveExpression => _activeExpression;

    public void Initialize(GameObject modelRoot)
    {
        _blendShapeIndex.Clear();
        _targetWeights.Clear();
        _currentWeights.Clear();
        _managedIndices.Clear();

        if (modelRoot == null) return;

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

        ApplyExpressionTargets("neutral");
        ScheduleNextBlink();
    }

    public void PlayExpression(string rawName, float duration = DefaultExpressionDuration)
    {
        string normalized = NormalizeExpressionName(rawName);
        _activeExpression = normalized;
        _expressionUntil = normalized == "neutral" ? -1f : Time.time + Mathf.Max(0.5f, duration);
        ApplyExpressionTargets(normalized);
    }

    public void PulseSpeaking(float duration)
    {
        _speakUntil = Mathf.Max(_speakUntil, Time.time + Mathf.Max(0.15f, duration));
    }

    public void SetEyeTarget(float? targetX, float? targetY)
    {
        _eyeTargetX = targetX.HasValue ? Mathf.Clamp(targetX.Value, -1f, 1f) : 0f;
        _eyeTargetY = targetY.HasValue ? Mathf.Clamp(targetY.Value, -1f, 1f) : 0f;
    }

    private void Update()
    {
        if (_meshRenderer == null || _mesh == null) return;

        if (_expressionUntil > 0f && Time.time >= _expressionUntil)
        {
            _activeExpression = "neutral";
            _expressionUntil = -1f;
            ApplyExpressionTargets("neutral");
        }

        float blinkWeight = EvaluateBlinkWeight();
        EvaluateSpeakingTargets(out float mouthA, out float mouthI, out float mouthU);

        float blendSpeed = 12f * Time.deltaTime;
        for (int i = 0; i < _managedIndices.Count; i++)
        {
            int idx = _managedIndices[i];
            float target = _targetWeights[idx];
            string shapeName = _mesh.GetBlendShapeName(idx);

            if (shapeName == "まばたき")
            {
                bool eyeAlreadyClosed = _activeExpression == "happy" || _activeExpression == "wink";
                if (!eyeAlreadyClosed)
                    target = Mathf.Max(target, blinkWeight);
            }
            else if (Time.time < _speakUntil)
            {
                if (shapeName == "あ") target = Mathf.Max(target, mouthA);
                else if (shapeName == "い") target = Mathf.Max(target, mouthI);
                else if (shapeName == "う") target = Mathf.Max(target, mouthU);
            }

            float cur = Mathf.Lerp(_currentWeights[idx], target, blendSpeed);
            if (Mathf.Abs(cur - target) < 0.05f) cur = target;
            _currentWeights[idx] = cur;
            _meshRenderer.SetBlendShapeWeight(idx, cur);
        }

        UpdateEyeFollow();
    }

    private void ApplyExpressionTargets(string presetName)
    {
        for (int i = 0; i < _managedIndices.Count; i++)
            _targetWeights[_managedIndices[i]] = 0f;

        if (!ExpressionPresets.TryGetValue(presetName, out var pairs))
            pairs = NeutralWeights;

        foreach (var (key, weight) in pairs)
        {
            if (_blendShapeIndex.TryGetValue(key, out int idx))
                _targetWeights[idx] = Mathf.Clamp(weight, 0f, 100f);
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
        if (ExpressionPresets.ContainsKey(key))
            return key.ToLowerInvariant();
        return "neutral";
    }

    private float EvaluateBlinkWeight()
    {
        if (_blinkTimer < 0f && Time.time >= _nextBlinkAt)
            _blinkTimer = 0f;

        if (_blinkTimer < 0f) return 0f;

        _blinkTimer += Time.deltaTime;
        float t = _blinkTimer / BlinkDuration;
        if (t >= 1f)
        {
            _blinkTimer = -1f;
            if (_doubleBlinkPending)
            {
                _doubleBlinkPending = false;
                _nextBlinkAt = Time.time + 0.09f;
            }
            else
            {
                ScheduleNextBlink();
            }
            return 0f;
        }

        // 快速闭眼 + 柔顺睁眼曲线
        float curve = t < 0.42f ? (t / 0.42f) : (1f - (t - 0.42f) / 0.58f);
        return Mathf.Clamp01(curve * curve * (3f - 2f * curve)) * 100f;
    }

    private void ScheduleNextBlink()
    {
        _doubleBlinkPending = UnityEngine.Random.value < 0.16f;
        _nextBlinkAt = Time.time + UnityEngine.Random.Range(2.4f, 5.2f);
    }

    private void EvaluateSpeakingTargets(out float mouthA, out float mouthI, out float mouthU)
    {
        mouthA = mouthI = mouthU = 0f;
        if (Time.time >= _speakUntil) return;

        _speakPhase += Time.deltaTime * 11f;
        float env = Mathf.Clamp01((_speakUntil - Time.time) * 4f);
        mouthA = Mathf.Max(0f, Mathf.Sin(_speakPhase)) * 52f * env;
        mouthI = Mathf.Max(0f, Mathf.Sin(_speakPhase * 0.7f + 1.4f)) * 28f * env;
        mouthU = Mathf.Max(0f, -Mathf.Cos(_speakPhase * 0.85f)) * 22f * env;
    }

    private void UpdateEyeFollow()
    {
        if (_headBone == null) return;
        _eyeSmoothX = Mathf.Lerp(_eyeSmoothX, _eyeTargetX, Time.deltaTime * 10f);
        _eyeSmoothY = Mathf.Lerp(_eyeSmoothY, _eyeTargetY, Time.deltaTime * 10f);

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
