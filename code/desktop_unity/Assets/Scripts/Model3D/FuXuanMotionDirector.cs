using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// 3D 符玄动漫级表演导演（Phase B）：
/// - 统一调度两套动画来源：
///   1) 外部导入的标准 Unity Humanoid 动画（经 VMD/FBX 转换投入 Assets/Models/FuxuanOfficial/Animations/，
///      由 FuXuanAnimatorBuilder 注册，运行时在独立骨架上按动画时间采样）；
///   2) 内置 11 套高频二次元表演状态（含「得吃舞 dance_dechi」彩蛋、任务栏坐姿晃腿、抱臂傲娇、托腮思考、
///      开心挥手、点头赞同、掩嘴轻笑、困倦伸懒腰、惊讶后仰与自然重心待机变体），采用光滑 Hermite 节拍曲线
///      与角色解剖学标定轴驱动，零反关节且自动同步四轨道表情节拍。
/// </summary>
public class FuXuanMotionDirector : MonoBehaviour
{
    public const string AnimatorControllerResourceName = "FuXuanAnimatorController";
    public const string CustomManifestResourceName = "FuXuanCustomClipManifest";

    [Serializable]
    private class CustomClipManifest
    {
        public CustomClipEntry[] clips;
    }

    [Serializable]
    private class CustomClipEntry
    {
        public string name;
        public string stateName;
        public string clipName;
        public float length;
        public bool upperBody;
        public bool loop;
        public bool directClip;
    }

    /// <summary>
    /// 供 FuXuanProceduralMotion 混合的解剖学姿态增量快照（角度单位：度）。
    /// </summary>
    public struct ActionPoseSample
    {
        public float Weight;          // 0..1 平滑淡入淡出权重
        public bool UpperBodyOnly;    // true 时不覆盖下半身（允许轻盈站立/微摆叠加）
        public float VerticalOffsetM; // 垂直偏移（坐姿可为负值，跳跃/踮脚为正值）

        // 躯干与头（pitch = +前倾, yaw = +向左转, roll = +向左歪）
        public Vector3 HipsDeg;
        public Vector3 SpineDeg;
        public Vector3 ChestDeg;
        public Vector3 NeckDeg;
        public Vector3 HeadDeg;

        // 上臂（x = armDown 绝对目标角[°]，+下垂 / -上举；y = legFwd 前摆；z = armAcross 内收跨胸）
        public bool OverrideArms;
        public Vector3 LeftUpperArmDeg;
        public Vector3 RightUpperArmDeg;

        // 前臂/手肘（x = legFwd 向前屈肘；y = armAcross 向胸前折叠；z = 腕/滚转微调）
        public Vector3 LeftElbowDeg;
        public Vector3 RightElbowDeg;
        public Vector3 LeftWristDeg;
        public Vector3 RightWristDeg;

        // 下肢（仅 FullBody 时生效：x = legFwd 抬腿；y = 腿外展；z = 滚转；knee = kneeBack 屈膝）
        public bool OverrideLegs;
        public Vector3 LeftThighDeg;
        public Vector3 RightThighDeg;
        public float LeftKneeDeg;
        public float RightKneeDeg;
        public float LeftAnkleDeg;
        public float RightAnkleDeg;
    }

    private struct ActionMeta
    {
        public string Id;
        public float DefaultDuration;
        public bool UpperBodyOnly;
        public float GazeDamping; // 表演期间 LookAt 权重系数
    }

    private static readonly Dictionary<string, ActionMeta> BuiltInCatalog =
        new Dictionary<string, ActionMeta>(StringComparer.OrdinalIgnoreCase)
    {
        { "idle_sway",        new ActionMeta { Id = "idle_sway",        DefaultDuration = 4.2f, UpperBodyOnly = false, GazeDamping = 1.00f } },
        { "idle_look_around", new ActionMeta { Id = "idle_look_around", DefaultDuration = 3.6f, UpperBodyOnly = false, GazeDamping = 0.30f } },
        { "sit_taskbar",      new ActionMeta { Id = "sit_taskbar",      DefaultDuration = 6.5f, UpperBodyOnly = false, GazeDamping = 0.88f } },
        { "arms_crossed",     new ActionMeta { Id = "arms_crossed",     DefaultDuration = 4.2f, UpperBodyOnly = true,  GazeDamping = 0.90f } },
        { "think_chin",       new ActionMeta { Id = "think_chin",       DefaultDuration = 4.4f, UpperBodyOnly = true,  GazeDamping = 0.72f } },
        { "wave_hello",       new ActionMeta { Id = "wave_hello",       DefaultDuration = 3.2f, UpperBodyOnly = true,  GazeDamping = 0.85f } },
        { "nod_agree",        new ActionMeta { Id = "nod_agree",        DefaultDuration = 2.6f, UpperBodyOnly = true,  GazeDamping = 0.65f } },
        { "giggle_shy",       new ActionMeta { Id = "giggle_shy",       DefaultDuration = 3.4f, UpperBodyOnly = true,  GazeDamping = 0.75f } },
        { "stretch_sleepy",   new ActionMeta { Id = "stretch_sleepy",   DefaultDuration = 4.0f, UpperBodyOnly = false, GazeDamping = 0.35f } },
        { "surprise_recoil",  new ActionMeta { Id = "surprise_recoil",  DefaultDuration = 2.4f, UpperBodyOnly = false, GazeDamping = 0.50f } },
        { "dance_dechi",      new ActionMeta { Id = "dance_dechi",      DefaultDuration = 6.4f, UpperBodyOnly = false, GazeDamping = 0.22f } },
    };

    private static readonly Dictionary<string, string> ActionAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // 得吃舞彩蛋与舞蹈别名
        { "dechi", "dance_dechi" }, { "dechi_dance", "dance_dechi" }, { "dance", "dance_dechi" },
        { "得吃舞", "dance_dechi" }, { "得吃", "dance_dechi" }, { "跳舞", "dance_dechi" },
        { "跳个舞", "dance_dechi" }, { "彩蛋舞", "dance_dechi" }, { "star_spin", "dance_dechi" },
        { "magic_circle", "dance_dechi" },

        // 日常动漫动作中英文别名
        { "wave", "wave_hello" }, { "hello", "wave_hello" }, { "hi", "wave_hello" },
        { "挥手", "wave_hello" }, { "打招呼", "wave_hello" },
        { "nod", "nod_agree" }, { "agree", "nod_agree" }, { "点头", "nod_agree" }, { "赞同", "nod_agree" },
        { "think", "think_chin" }, { "ponder", "think_chin" }, { "思考", "think_chin" }, { "托腮", "think_chin" },
        { "smug", "arms_crossed" }, { "cross_arms", "arms_crossed" }, { "抱臂", "arms_crossed" },
        { "叉腰", "arms_crossed" }, { "傲娇", "arms_crossed" }, { "得意", "arms_crossed" },
        { "sit", "sit_taskbar" }, { "sitting", "sit_taskbar" }, { "坐下", "sit_taskbar" },
        { "坐着", "sit_taskbar" }, { "坐任务栏", "sit_taskbar" }, { "晃腿", "sit_taskbar" },
        { "giggle", "giggle_shy" }, { "shy", "giggle_shy" }, { "laugh", "giggle_shy" },
        { "轻笑", "giggle_shy" }, { "偷笑", "giggle_shy" }, { "捂嘴笑", "giggle_shy" }, { "害羞", "giggle_shy" },
        { "stretch", "stretch_sleepy" }, { "sleepy", "stretch_sleepy" }, { "伸懒腰", "stretch_sleepy" },
        { "困", "stretch_sleepy" }, { "打哈欠", "stretch_sleepy" },
        { "surprise", "surprise_recoil" }, { "shock", "surprise_recoil" }, { "惊讶", "surprise_recoil" },
        { "吓一跳", "surprise_recoil" }, { "后仰", "surprise_recoil" },
        { "look", "idle_look_around" }, { "look_around", "idle_look_around" }, { "张望", "idle_look_around" },
        { "sway", "idle_sway" }, { "idle", "idle_sway" }, { "待机", "idle_sway" },
    };

    private static readonly string[] AutonomousIdlePool =
    {
        "idle_sway", "idle_look_around", "think_chin", "arms_crossed"
    };

    private struct SampleBone
    {
        public Transform Target;
        public Transform Source;
        public HumanBodyBones Id;
    }

    private readonly List<SampleBone> _sampleBones = new List<SampleBone>();
    private Animator _sampleAnimator;
    private AnimationClipPlayable _clipPlayer;
    private PlayableGraph _sampleGraph;
    private AnimationClip _externalClip;
    private Vector3 _hipsRestPosition;
    private bool _externalUpperBody;
    private bool _externalLoop;
    private bool _externalHipsCalibrated;
    private Vector3 _firstSampleHipsPosition;

    private Animator _animator;
    private BodyPoseCommit _poseCommit;
    private FuXuanExpressionController _expressionController;
    private readonly Dictionary<string, CustomClipEntry> _customClips =
        new Dictionary<string, CustomClipEntry>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FuXuanDirectClip> _directClipCache =
        new Dictionary<string, FuXuanDirectClip>(StringComparer.OrdinalIgnoreCase);

    public bool enableAutonomousIdle = true;

    private string _activeAction;
    private bool _usingExternalAnimator;
    private bool _usingDirectClip;
    private FuXuanDirectClip _activeDirectClip;
    private bool _directUpperBody;
    private bool _directLoop;
    private float _actionElapsed;
    private float _actionDuration;
    private float _blendWeight;
    private float _externalAnimatorWeight;
    private float _directClipWeight;
    private float _currentGazeDamping = 1f;
    private int _triggeredBeatMask;
    private float _idleQuietTimer;
    private float _nextAutonomousAt = 16f;

    public string ActiveAction => _activeAction;
    public bool IsPlayingAction => !string.IsNullOrEmpty(_activeAction) || _blendWeight > 0.005f || _externalAnimatorWeight > 0.005f || _directClipWeight > 0.005f;
    public bool IsUsingExternalAnimatorClip => (_sampleGraph.IsValid() && _externalAnimatorWeight > 0.01f) || (_activeDirectClip != null && _directClipWeight > 0.01f);
    public bool NeedsGroundAnchor => (_sampleGraph.IsValid() && !_externalUpperBody) || (_activeDirectClip != null && !_directUpperBody && (_usingDirectClip || _directClipWeight > 0.01f));
    public float ExternalAnimatorWeight => _externalAnimatorWeight;
    public float DirectClipWeight => _directClipWeight;
    public float ExternalMotionWeight => Mathf.Max(_externalAnimatorWeight, _directClipWeight);
    public FuXuanDirectClip ActiveDirectClip => _activeDirectClip;
    public float ActiveDirectClipTime => _activeDirectClip != null && _directLoop && _activeDirectClip.Duration > 0.01f
        ? Mathf.Repeat(_actionElapsed, _activeDirectClip.Duration)
        : Mathf.Min(_actionElapsed, _activeDirectClip != null ? _activeDirectClip.Duration : 0f);
    public float RecommendedGazeDamping => IsPlayingAction ? Mathf.Lerp(1f, _currentGazeDamping, Mathf.Max(_blendWeight, ExternalMotionWeight)) : 1f;
    public int CustomClipCount => _customClips.Count;

    public ActionPoseSample CurrentPose { get; private set; }

    public void Initialize(GameObject modelRoot, Animator animator, FuXuanExpressionController expressionController)
    {
        ReleaseSampler();
        _animator = animator;
        _poseCommit = modelRoot != null ? modelRoot.GetComponent<BodyPoseCommit>() : null;
        _expressionController = expressionController;
        _customClips.Clear();
        _activeAction = null;
        _usingExternalAnimator = false;
        _blendWeight = 0f;
        _externalAnimatorWeight = 0f;
        _currentGazeDamping = 1f;
        _idleQuietTimer = 0f;
        _nextAutonomousAt = 15f;
        CurrentPose = default;

        // 挂载标准分层 FuXuanAnimatorController（若本地已由 FuXuanAnimatorBuilder 构建）
        if (_animator != null)
        {
            if (_animator.runtimeAnimatorController == null)
            {
                var ctrl = Resources.Load<RuntimeAnimatorController>(AnimatorControllerResourceName);
                if (ctrl != null)
                    _animator.runtimeAnimatorController = ctrl;
            }
            _animator.applyRootMotion = false;
            // 默认仅在播放外部 Humanoid Clip 时启用 Animator，避免空状态干扰程序标定姿态
            _animator.enabled = false;
        }

        LoadCustomClipManifest();
    }

    private void LoadCustomClipManifest()
    {
        TextAsset manifestAsset = Resources.Load<TextAsset>(CustomManifestResourceName);
        if (manifestAsset == null || string.IsNullOrWhiteSpace(manifestAsset.text)) return;

        try
        {
            var manifest = JsonUtility.FromJson<CustomClipManifest>(manifestAsset.text);
            if (manifest?.clips == null) return;
            foreach (var entry in manifest.clips)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.name) || string.IsNullOrWhiteSpace(entry.stateName))
                    continue;
                _customClips[entry.name.Trim()] = entry;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[FuXuanMotionDirector] 读取自定义动画清单失败: {ex.Message}");
        }
    }

    public static string NormalizeActionName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        string key = rawName.Trim();
        if (key.StartsWith("act:", StringComparison.OrdinalIgnoreCase))
            key = key.Substring(4).Trim();
        if (key.StartsWith("action:", StringComparison.OrdinalIgnoreCase))
            key = key.Substring(7).Trim();

        if (ActionAliases.TryGetValue(key, out string aliased))
            return aliased;
        if (BuiltInCatalog.ContainsKey(key))
            return BuiltInCatalog[key].Id;
        return key.ToLowerInvariant();
    }

    public string[] GetAvailableActions()
    {
        var list = new List<string>(BuiltInCatalog.Keys);
        foreach (string custom in _customClips.Keys)
        {
            if (!BuiltInCatalog.ContainsKey(custom))
                list.Add(custom);
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list.ToArray();
    }

    public bool PlayAction(string rawName, float durationOverride = -1f)
    {
        string normalized = NormalizeActionName(rawName);
        if (string.IsNullOrEmpty(normalized)) return false;

        _idleQuietTimer = 0f;
        _triggeredBeatMask = 0;

        if (TryGetCustomClip(rawName, normalized, out CustomClipEntry custom))
        {
            // 1) 优先播放无损原生 MMD DirectClip（完整保留 下半身/腕捩/手捩/肩P/30指 与原版 VMD 54 面部 Morph）
            if (custom.directClip)
            {
                FuXuanDirectClip direct = GetOrLoadDirectClip(custom.name);
                if (direct != null)
                {
                    ReleaseClipGraph();
                    _activeAction = custom.name;
                    _usingDirectClip = true;
                    _usingExternalAnimator = false;
                    _activeDirectClip = direct;
                    _directUpperBody = custom.upperBody;
                    _directLoop = custom.loop;
                    _actionElapsed = 0f;
                    _actionDuration = durationOverride > 0.2f ? durationOverride : Mathf.Max(0.5f, direct.Duration);
                    _currentGazeDamping = custom.upperBody ? 0.65f : 0f;
                    _directClipWeight = 0f;
                    if (direct.MorphNames == null || direct.MorphNames.Length == 0)
                        TriggerActionStartExpression(normalized, _actionDuration);
                    Debug.Log($"[FuXuanMotionDirector] ▶ 播放无损 MMD DirectClip: {custom.name} (frames={direct.FrameCount}, dur={_actionDuration:F2}s, morphs={direct.MorphNames?.Length ?? 0})");
                    return true;
                }
            }

            // 2) 回落播放第三方 Humanoid PlayableGraph 采样动画
            if (TryStartExternalClip(custom))
            {
                _usingDirectClip = false;
                _activeDirectClip = null;
                _directClipWeight = 0f;
                _expressionController?.ClearExternalMorphFrame();
                _activeAction = custom.name;
                _usingExternalAnimator = true;
                _actionElapsed = 0f;
                _actionDuration = durationOverride > 0.2f ? durationOverride : _externalClip.length;
                _currentGazeDamping = custom.upperBody ? 0.75f : 0f;
                TriggerActionStartExpression(normalized, _actionDuration);
                Debug.Log($"[FuXuanMotionDirector] 播放外部 Humanoid 动画: {custom.name} ({_actionDuration:F2}s)");
                return true;
            }
        }

        if (!BuiltInCatalog.TryGetValue(normalized, out ActionMeta meta))
            return false;

        ReleaseClipGraph();
        _usingDirectClip = false;
        _activeDirectClip = null;
        _directClipWeight = 0f;
        _expressionController?.ClearExternalMorphFrame();
        _activeAction = meta.Id;
        _usingExternalAnimator = false;
        _actionElapsed = 0f;
        _actionDuration = durationOverride > 0.2f ? durationOverride : meta.DefaultDuration;
        _currentGazeDamping = meta.GazeDamping;
        TriggerActionStartExpression(meta.Id, _actionDuration);
        Debug.Log($"[FuXuanMotionDirector] ▶ 播放内置动漫表演: {meta.Id} (dur={_actionDuration:F2}s, upperOnly={meta.UpperBodyOnly})");
        return true;
    }

    private FuXuanDirectClip GetOrLoadDirectClip(string clipName)
    {
        if (string.IsNullOrWhiteSpace(clipName)) return null;
        if (_directClipCache.TryGetValue(clipName, out FuXuanDirectClip cached))
            return cached;
        FuXuanDirectClip loaded = FuXuanDirectClip.LoadFromResources(clipName);
        if (loaded != null)
            _directClipCache[clipName] = loaded;
        return loaded;
    }

    public void ApplyDirectMorphsIfActive(float[] morphWeights)
    {
        if (_expressionController == null) return;
        if (_activeDirectClip != null && _directClipWeight > 0.005f &&
            _activeDirectClip.MorphNames != null && _activeDirectClip.MorphNames.Length > 0 &&
            morphWeights != null && morphWeights.Length > 0)
        {
            _expressionController.SetExternalMorphFrame(_activeDirectClip.MorphNames, morphWeights, _directClipWeight);
        }
        else
        {
            _expressionController.ClearExternalMorphFrame();
        }
    }

    public void StopAction(bool immediate = false)
    {
        _activeAction = null;
        _usingExternalAnimator = false;
        _usingDirectClip = false;
        _triggeredBeatMask = 0;
        _idleQuietTimer = 0f;
        if (immediate)
        {
            _blendWeight = 0f;
            _externalAnimatorWeight = 0f;
            _directClipWeight = 0f;
            _activeDirectClip = null;
            CurrentPose = default;
            _expressionController?.ClearExternalMorphFrame();
            ReleaseClipGraph();
        }
    }

    public string GetDebugStatus()
    {
        return $"3dact: active={(_activeAction ?? "none")}, direct={_usingDirectClip}, extAnim={_usingExternalAnimator}, " +
               $"weight={_blendWeight:F2}, dirW={_directClipWeight:F2}, extW={_externalAnimatorWeight:F2}, t={_actionElapsed:F2}/{_actionDuration:F2}, customClips={_customClips.Count}";
    }

    /// <summary>
    /// 由 FuXuanProceduralMotion.Step(dt) 每帧同步推进，确保表演采样与骨骼写入严格同帧对齐。
    /// </summary>
    public void Step(float rawDt, bool isCalmIdle, bool isMoving)
    {
        if (rawDt <= 0f) return;
        float dt = Mathf.Min(rawDt, 0.05f);
        if (isMoving && !string.IsNullOrEmpty(_activeAction))
            StopAction(immediate: false);

        if (isCalmIdle && !IsPlayingAction && enableAutonomousIdle)
        {
            _idleQuietTimer += dt;
            if (_idleQuietTimer >= _nextAutonomousAt)
            {
                _idleQuietTimer = 0f;
                _nextAutonomousAt = UnityEngine.Random.Range(14f, 24f);
                string pick = AutonomousIdlePool[UnityEngine.Random.Range(0, AutonomousIdlePool.Length)];
                PlayAction(pick);
            }
        }
        else if (!isCalmIdle)
        {
            _idleQuietTimer = 0f;
        }

        if (_usingDirectClip && _activeDirectClip != null)
        {
            _actionElapsed = Mathf.Min(_actionElapsed + rawDt, _actionDuration);
            _blendWeight = 0f;
            _externalAnimatorWeight = Mathf.MoveTowards(_externalAnimatorWeight, 0f, dt * 4.5f);
            float fadeIn = Smooth01(_actionElapsed / 0.25f);
            float fadeOut = Smooth01((_actionDuration - _actionElapsed) / 0.35f);
            _directClipWeight = Mathf.Min(fadeIn, fadeOut);
            CurrentPose = default;
            if (_actionElapsed >= _actionDuration)
                StopAction();
            return;
        }

        _directClipWeight = Mathf.MoveTowards(_directClipWeight, 0f, dt * 3.6f);
        if (_directClipWeight <= 0.002f && _activeDirectClip != null)
        {
            _activeDirectClip = null;
            _expressionController?.ClearExternalMorphFrame();
        }

        if (_usingExternalAnimator)
        {
            _actionElapsed = Mathf.Min(_actionElapsed + rawDt, _actionDuration);
            float clipTime = _externalLoop
                ? Mathf.Repeat(_actionElapsed, _externalClip.length)
                : Mathf.Min(_actionElapsed, _externalClip.length);
            _clipPlayer.SetTime(clipTime);
            _sampleGraph.Evaluate(0f);
            if (!_externalHipsCalibrated)
            {
                Transform hips = _sampleAnimator.GetBoneTransform(HumanBodyBones.Hips);
                _firstSampleHipsPosition = hips != null ? hips.localPosition : Vector3.zero;
                _externalHipsCalibrated = true;
            }

            _blendWeight = 0f;
            _externalAnimatorWeight = Smooth01(_actionElapsed / 0.28f);
            CurrentPose = default;
            if (_actionElapsed >= _actionDuration)
                StopAction();
            return;
        }

        // Keep the most recent sampled pose alive while fading out after the final authored beat.
        _externalAnimatorWeight = Mathf.MoveTowards(_externalAnimatorWeight, 0f, dt * 3.8f);
        if (_externalAnimatorWeight <= 0f && _sampleGraph.IsValid())
            ReleaseClipGraph();

        if (!string.IsNullOrEmpty(_activeAction))
        {
            _actionElapsed += dt;
            if (_actionElapsed >= _actionDuration)
                _activeAction = null;
        }

        if (!string.IsNullOrEmpty(_activeAction))
        {
            float fadeIn = Smooth01(_actionElapsed / 0.26f);
            float fadeOut = Smooth01((_actionDuration - _actionElapsed) / 0.32f);
            float env = Mathf.Min(fadeIn, fadeOut);
            _blendWeight = Mathf.MoveTowards(_blendWeight, env, dt * 6.5f);
            CurrentPose = EvaluateBuiltInPose(_activeAction, _actionElapsed, _actionDuration, _blendWeight);
        }
        else
        {
            _blendWeight = Mathf.MoveTowards(_blendWeight, 0f, dt * 4.0f);
            var p = CurrentPose;
            p.Weight = _blendWeight;
            CurrentPose = _blendWeight > 0.002f ? p : default;
        }
    }

    private bool TryStartExternalClip(CustomClipEntry entry)
    {
        if (_animator == null || _animator.avatar == null || !_animator.avatar.isHuman ||
            _animator.runtimeAnimatorController == null)
            return false;

        string clipName = string.IsNullOrEmpty(entry.clipName) ? entry.name : entry.clipName;
        AnimationClip clip = Array.Find(_animator.runtimeAnimatorController.animationClips,
            candidate => candidate != null && candidate.isHumanMotion && candidate.length > 0f &&
                         string.Equals(candidate.name, clipName, StringComparison.OrdinalIgnoreCase));
        if (clip == null) return false;

        EnsureSampleRig();
        ReleaseClipGraph();
        _externalUpperBody = entry.upperBody;
        _externalLoop = entry.loop;
        _externalClip = clip;
        _externalHipsCalibrated = false;
        _sampleGraph = PlayableGraph.Create("FuXuan imported motion sampler");
        _sampleGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        _clipPlayer = AnimationClipPlayable.Create(_sampleGraph, clip);
        _clipPlayer.SetApplyFootIK(false);
        _clipPlayer.SetSpeed(0d);
        AnimationPlayableOutput.Create(_sampleGraph, "Pose", _sampleAnimator).SetSourcePlayable(_clipPlayer);
        _sampleGraph.Play();
        _externalAnimatorWeight = 0f;
        return true;
    }

    private void EnsureSampleRig()
    {
        if (_sampleAnimator != null) return;

        // The visible avatar retains all mesh scale, non-humanoid and cloth transforms.
        // Build this detached in case the visible Animator and the Director share a root.
        Transform skeleton = CopyTransformHierarchy(_animator.transform, null);
        skeleton.SetParent(transform, false);
        skeleton.gameObject.hideFlags = HideFlags.HideInHierarchy;
        _sampleAnimator = skeleton.gameObject.AddComponent<Animator>();
        _sampleAnimator.avatar = _animator.avatar;
        _sampleAnimator.applyRootMotion = false;
        _sampleAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        _sampleAnimator.Rebind();

        for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
        {
            var id = (HumanBodyBones)i;
            if (id == HumanBodyBones.LeftEye || id == HumanBodyBones.RightEye || id == HumanBodyBones.Jaw)
                continue;
            Transform target = _animator.GetBoneTransform(id);
            Transform source = _sampleAnimator.GetBoneTransform(id);
            if (target == null || source == null) continue;
            if (id == HumanBodyBones.Hips)
                _hipsRestPosition = target.localPosition;
            _sampleBones.Add(new SampleBone { Id = id, Target = target, Source = source });
        }
    }

    private static Transform CopyTransformHierarchy(Transform source, Transform parent)
    {
        Transform copy = new GameObject(source.name).transform;
        copy.SetParent(parent, false);
        copy.localPosition = source.localPosition;
        copy.localRotation = source.localRotation;
        // The sampling rig uses the original unit scale, independent of the desktop proportions.
        copy.localScale = Vector3.one;
        foreach (Transform child in source)
            CopyTransformHierarchy(child, copy);
        return copy;
    }

    public void ApplyExternalPose()
    {
        if (!_sampleGraph.IsValid() || _externalAnimatorWeight <= 0f) return;

        foreach (SampleBone bone in _sampleBones)
        {
            if (_externalUpperBody && IsLowerBody(bone.Id)) continue;
            bone.Target.localRotation = Quaternion.Slerp(bone.Target.localRotation,
                bone.Source.localRotation, _externalAnimatorWeight);
            if (bone.Id == HumanBodyBones.Hips)
            {
                Vector3 delta = bone.Source.localPosition - _firstSampleHipsPosition;
                Vector2 sway = Vector2.ClampMagnitude(new Vector2(delta.x, delta.z), 0.12f);
                Vector3 offset = new Vector3(sway.x, Mathf.Clamp(delta.y, -0.12f, 0.16f), sway.y);
                bone.Target.localPosition = _hipsRestPosition + offset * _externalAnimatorWeight;
            }
        }
    }

    public void ApplyExternalPose(PoseFrame frame)
    {
        if (frame == null || !_sampleGraph.IsValid() || _externalAnimatorWeight <= 0f) return;
        foreach (SampleBone bone in _sampleBones)
        {
            if (_externalUpperBody && IsLowerBody(bone.Id)) continue;
            frame.SetRotation(bone.Id, Quaternion.Slerp(frame.GetRotation(bone.Id),
                bone.Source.localRotation, _externalAnimatorWeight));
            if (bone.Id == HumanBodyBones.Hips)
            {
                Vector3 delta = bone.Source.localPosition - _firstSampleHipsPosition;
                Vector2 sway = Vector2.ClampMagnitude(new Vector2(delta.x, delta.z), 0.12f);
                Vector3 offset = new Vector3(sway.x, Mathf.Clamp(delta.y, -0.12f, 0.16f), sway.y);
                frame.HipsLocalPosition = _hipsRestPosition + offset * _externalAnimatorWeight;
            }
        }
    }

    private static bool IsLowerBody(HumanBodyBones bone)
    {
        return bone == HumanBodyBones.Hips ||
               bone == HumanBodyBones.LeftUpperLeg || bone == HumanBodyBones.RightUpperLeg ||
               bone == HumanBodyBones.LeftLowerLeg || bone == HumanBodyBones.RightLowerLeg ||
               bone == HumanBodyBones.LeftFoot || bone == HumanBodyBones.RightFoot ||
               bone == HumanBodyBones.LeftToes || bone == HumanBodyBones.RightToes;
    }

    private void ReleaseClipGraph()
    {
        if (_sampleGraph.IsValid())
            _sampleGraph.Destroy();
        _externalClip = null;
        _externalAnimatorWeight = 0f;
        if (!_externalUpperBody && _animator != null && _sampleBones.Count != 0)
        {
            Transform hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            if (hips != null && _poseCommit == null) hips.localPosition = _hipsRestPosition;
        }
    }

    private void ReleaseSampler()
    {
        ReleaseClipGraph();
        if (_sampleAnimator != null)
        {
            if (Application.isPlaying)
                Destroy(_sampleAnimator.gameObject);
            else
                DestroyImmediate(_sampleAnimator.gameObject);
        }
        _sampleAnimator = null;
        _sampleBones.Clear();
    }

    private void OnDestroy()
    {
        ReleaseSampler();
    }

    private bool TryGetCustomClip(string rawName, string normalized, out CustomClipEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(rawName) && _customClips.TryGetValue(rawName.Trim(), out entry))
            return true;
        if (!string.IsNullOrWhiteSpace(normalized) && _customClips.TryGetValue(normalized, out entry))
            return true;
        entry = null;
        return false;
    }

    private void TriggerActionStartExpression(string id, float duration)
    {
        if (_expressionController == null) return;
        switch (id)
        {
            case "arms_crossed":    _expressionController.PlayExpression("smug", duration); break;
            case "think_chin":      _expressionController.PlayExpression("think", duration); break;
            case "wave_hello":      _expressionController.PlayExpression("happy", duration * 0.85f); break;
            case "nod_agree":       _expressionController.PlayExpression("smile", duration); break;
            case "giggle_shy":      _expressionController.PlayExpression("blush", duration); _expressionController.SetTrackOverride(FuXuanExpressionController.FacialTrack.Eye, "happy", duration * 0.72f); break;
            case "stretch_sleepy":  _expressionController.PlayExpression("sleepy", duration * 0.75f); break;
            case "surprise_recoil": _expressionController.PlayExpression("surprise", duration * 0.85f); break;
            case "sit_taskbar":     _expressionController.PlayExpression("smile", duration * 0.85f); break;
            case "dance_dechi":
                _expressionController.PlayExpression("smile", duration);
                _expressionController.SetTrackOverride(FuXuanExpressionController.FacialTrack.Eye, "neutral", duration);
                break;
        }
    }

    private void FireBeatOnce(int bitIndex, Action callback)
    {
        int mask = 1 << bitIndex;
        if ((_triggeredBeatMask & mask) != 0) return;
        _triggeredBeatMask |= mask;
        callback?.Invoke();
    }

    private ActionPoseSample EvaluateBuiltInPose(string id, float t, float dur, float weight)
    {
        float u = Mathf.Clamp01(t / Mathf.Max(0.1f, dur));
        var p = new ActionPoseSample
        {
            Weight = weight,
            LeftUpperArmDeg = new Vector3(33f, 5f, 0f),
            RightUpperArmDeg = new Vector3(33f, 5f, 0f),
            LeftElbowDeg = new Vector3(10f, 0f, 0f),
            RightElbowDeg = new Vector3(10f, 0f, 0f)
        };

        switch (id)
        {
            case "idle_sway":
            {
                float wave = Mathf.Sin(u * Mathf.PI * 2f);
                p.HipsDeg = new Vector3(0.5f, wave * 5.0f, wave * 3.2f);
                p.ChestDeg = new Vector3(Mathf.Sin(u * Mathf.PI * 4f) * 1.8f, -wave * 3.0f, -wave * 2.2f);
                p.HeadDeg = new Vector3(-0.8f, -wave * 3.5f, wave * 4.5f);
                p.OverrideArms = true;
                p.LeftUpperArmDeg = new Vector3(31f - wave * 3.5f, 6f + wave * 4f, 0f);
                p.RightUpperArmDeg = new Vector3(31f + wave * 3.5f, 6f - wave * 4f, 0f);
                p.LeftElbowDeg = new Vector3(14f + Mathf.Max(0f, wave) * 6f, 0f, 0f);
                p.RightElbowDeg = new Vector3(14f + Mathf.Max(0f, -wave) * 6f, 0f, 0f);
                break;
            }

            case "idle_look_around":
            {
                float look = Mathf.Sin(u * Mathf.PI * 2f);
                p.HipsDeg = new Vector3(0f, look * 4f, 0f);
                p.ChestDeg = new Vector3(0f, look * 7f, -look * 2f);
                p.NeckDeg = new Vector3(-1f, look * 8f, look * 2.5f);
                p.HeadDeg = new Vector3(-2f, look * 12f, look * 4.5f);
                break;
            }

            case "sit_taskbar":
            {
                // 坐姿：臀部温柔落在任务栏上沿，双腿自然垂悬交替晃腿
                float swing = Mathf.Sin(t * 3.4f);
                float sway = Mathf.Sin(t * 1.4f);
                p.VerticalOffsetM = -0.21f;
                p.HipsDeg = new Vector3(-6f, sway * 3.5f, sway * 2.0f);
                p.SpineDeg = new Vector3(5f, 0f, 0f);
                p.ChestDeg = new Vector3(3f + Mathf.Sin(t * 2.0f) * 1.5f, -sway * 2.5f, -sway * 1.5f);
                p.HeadDeg = new Vector3(1f, sway * 3.0f, sway * 4.0f);

                p.OverrideArms = true;
                p.LeftUpperArmDeg = new Vector3(26f, 12f, -3f);
                p.RightUpperArmDeg = new Vector3(26f, 12f, -3f);
                p.LeftElbowDeg = new Vector3(18f, 8f, 0f);
                p.RightElbowDeg = new Vector3(18f, 8f, 0f);

                p.OverrideLegs = true;
                p.LeftThighDeg = new Vector3(76f + swing * 7f, 2f, 0f);
                p.RightThighDeg = new Vector3(76f - swing * 7f, 2f, 0f);
                p.LeftKneeDeg = 78f - swing * 16f;
                p.RightKneeDeg = 78f + swing * 16f;
                p.LeftAnkleDeg = 18f - swing * 6f;
                p.RightAnkleDeg = 18f + swing * 6f;
                break;
            }

            case "arms_crossed":
            {
                // 太卜大人标志性抱臂傲娇（前臂贴胸水平交叠，下巴微抬）
                float breathe = Mathf.Sin(t * 2.2f);
                p.UpperBodyOnly = true;
                p.HipsDeg = new Vector3(0f, 6f, 1.5f);
                p.ChestDeg = new Vector3(-4.5f + breathe * 1.2f, -3f, -1.5f);
                p.NeckDeg = new Vector3(-2f, -2f, 2f);
                p.HeadDeg = new Vector3(-4.5f, -3f, 4.5f);

                p.OverrideArms = true;
                p.LeftUpperArmDeg = new Vector3(26f, 34f, 20f);
                p.RightUpperArmDeg = new Vector3(22f, 38f, 22f);
                p.LeftElbowDeg = new Vector3(36f, -86f, 0f);
                p.RightElbowDeg = new Vector3(42f, -92f, 0f);
                break;
            }

            case "think_chin":
            {
                // 托腮占卜思考：右手收折轻点下巴，左手横护胸前托右肘
                float ponder = Mathf.Sin(t * 1.9f);
                p.UpperBodyOnly = true;
                p.HipsDeg = new Vector3(1f, -5f, -1.5f);
                p.ChestDeg = new Vector3(2.5f, 4f, -2.5f);
                p.NeckDeg = new Vector3(2f, 3f, -3.5f);
                p.HeadDeg = new Vector3(4.5f + ponder * 1.5f, 4.5f, -7.5f + ponder * 1.8f);

                p.OverrideArms = true;
                p.RightUpperArmDeg = new Vector3(16f, 52f, 22f);
                p.RightElbowDeg = new Vector3(86f, -58f, 0f);
                p.RightWristDeg = new Vector3(-8f, -10f, 0f);

                p.LeftUpperArmDeg = new Vector3(26f, 30f, 18f);
                p.LeftElbowDeg = new Vector3(30f, -84f, 0f);
                break;
            }

            case "wave_hello":
            {
                // 活力招手问候（右臂微抬入画、前臂高折向上左右轻摆）
                float wag = Mathf.Sin(t * 13.5f);
                float bounce = Mathf.Abs(Mathf.Sin(t * 4.5f));
                p.UpperBodyOnly = true;
                p.VerticalOffsetM = bounce * 0.014f;
                p.HipsDeg = new Vector3(0f, -4f, -3f);
                p.ChestDeg = new Vector3(-2f, 4f, 3.5f);
                p.HeadDeg = new Vector3(-2f, 2f, 8.5f + wag * 1.8f);

                p.OverrideArms = true;
                p.RightUpperArmDeg = new Vector3(-12f, 24f, -4f);
                p.RightElbowDeg = new Vector3(16f, 88f + wag * 22f, 0f);
                p.RightWristDeg = new Vector3(0f, wag * 14f, 0f);

                p.LeftUpperArmDeg = new Vector3(28f, 8f, -4f);
                p.LeftElbowDeg = new Vector3(14f, 6f, 0f);
                break;
            }

            case "nod_agree":
            {
                // 两次温暖点头 + 右手轻摊示意
                float nod = Mathf.Max(0f, Mathf.Sin(u * Mathf.PI * 4f));
                float nodEnv = Mathf.Sin(u * Mathf.PI);
                p.UpperBodyOnly = true;
                p.ChestDeg = new Vector3(nod * 5.5f * nodEnv, 0f, 0f);
                p.NeckDeg = new Vector3(nod * 6.5f * nodEnv, 0f, 0f);
                p.HeadDeg = new Vector3(nod * 11.5f * nodEnv, 0f, 2.5f);

                p.OverrideArms = true;
                p.RightUpperArmDeg = new Vector3(20f, 30f, 8f);
                p.RightElbowDeg = new Vector3(44f, 26f, 0f);
                p.LeftUpperArmDeg = new Vector3(30f, 10f, 4f);
                p.LeftElbowDeg = new Vector3(14f, 6f, 0f);
                break;
            }

            case "giggle_shy":
            {
                // 掩嘴轻笑（右手收折至嘴角旁，左手轻抱胸前）
                float giggle = Mathf.Sin(t * 16f);
                p.UpperBodyOnly = true;
                p.HipsDeg = new Vector3(1f, 5f, 2.5f);
                p.ChestDeg = new Vector3(2.5f + giggle * 1.8f, -3f, 2f);
                p.HeadDeg = new Vector3(4.5f + giggle * 1.6f, -3f, 9.5f);

                p.OverrideArms = true;
                p.RightUpperArmDeg = new Vector3(14f, 54f, 24f);
                p.RightElbowDeg = new Vector3(90f, -64f, 0f);
                p.LeftUpperArmDeg = new Vector3(28f, 22f, 14f);
                p.LeftElbowDeg = new Vector3(32f, -52f, 0f);
                break;
            }

            case "stretch_sleepy":
            {
                // 伸懒腰：双臂高举后仰踮脚，最后温柔舒一口气
                float stretchCurve = Mathf.Sin(Mathf.Clamp01((u - 0.05f) / 0.72f) * Mathf.PI);
                if (u > 0.77f)
                {
                    FireBeatOnce(0, () => _expressionController?.PlayExpression("smile", 1.8f));
                    stretchCurve = 0f;
                }
                p.VerticalOffsetM = stretchCurve * 0.032f;
                p.HipsDeg = new Vector3(-stretchCurve * 4f, 0f, Mathf.Sin(t * 2.2f) * 2.5f * stretchCurve);
                p.SpineDeg = new Vector3(-stretchCurve * 6f, 0f, 0f);
                p.ChestDeg = new Vector3(-stretchCurve * 10f, 0f, 0f);
                p.NeckDeg = new Vector3(-stretchCurve * 5f, 0f, 0f);
                p.HeadDeg = new Vector3(-stretchCurve * 7f, 0f, stretchCurve * 5f);

                p.OverrideArms = true;
                float armLift = Mathf.Lerp(32f, -86f, stretchCurve);
                p.LeftUpperArmDeg = new Vector3(armLift, 14f * stretchCurve, -8f * stretchCurve);
                p.RightUpperArmDeg = new Vector3(armLift, 14f * stretchCurve, -8f * stretchCurve);
                p.LeftElbowDeg = new Vector3(14f + stretchCurve * 10f, 0f, 0f);
                p.RightElbowDeg = new Vector3(14f + stretchCurve * 10f, 0f, 0f);

                p.OverrideLegs = true;
                p.LeftAnkleDeg = -stretchCurve * 14f;
                p.RightAnkleDeg = -stretchCurve * 14f;
                break;
            }

            case "surprise_recoil":
            {
                // 惊讶轻跳后仰
                float peak = u < 0.22f ? Smooth01(u / 0.22f) : (1f - Smooth01((u - 0.22f) / 0.78f));
                p.VerticalOffsetM = peak * 0.038f;
                p.HipsDeg = new Vector3(-peak * 6f, 0f, 0f);
                p.ChestDeg = new Vector3(-peak * 11f, 0f, 0f);
                p.HeadDeg = new Vector3(-peak * 7f, 0f, peak * 4f);

                p.OverrideArms = true;
                p.LeftUpperArmDeg = new Vector3(Mathf.Lerp(32f, -4f, peak), 46f * peak, 8f * peak);
                p.RightUpperArmDeg = new Vector3(Mathf.Lerp(32f, -4f, peak), 46f * peak, 8f * peak);
                p.LeftElbowDeg = new Vector3(10f + 74f * peak, 16f * peak, 0f);
                p.RightElbowDeg = new Vector3(10f + 74f * peak, 16f * peak, 0f);

                p.OverrideLegs = true;
                p.LeftKneeDeg = peak * 18f;
                p.RightKneeDeg = peak * 18f;
                break;
            }

            case "dance_dechi":
            {
                // ★ 符玄 3D「得吃舞」彩蛋（128 BPM 16 拍律动编舞 + 表情节拍联动）
                // Phase 1 (0.00..0.38): 双手交替律动小拳泵 + 膝盖双拍轻弹
                // Phase 2 (0.38..0.72): 双臂左右彩虹摇摆 + 俏皮眨眼/爱心眼 + 双马尾/裙摆大弧甩动
                // Phase 3 (0.72..1.00): 活力踮脚收尾 + 太卜星辰定格 Pose（单手高举 + 叉腰 + Wink）
                float beatHz = 2.133f; // 128 BPM
                float beatRad = t * beatHz * Mathf.PI * 2f;
                float bounce = Mathf.Abs(Mathf.Sin(beatRad * 0.5f));
                float sway = Mathf.Sin(beatRad * 0.5f);
                float pump = Mathf.Sin(beatRad);

                p.OverrideArms = true;
                p.OverrideLegs = true;

                if (u < 0.38f)
                {
                    // Phase 1: 经典得吃节拍交替小手泵 + 俏皮扭胯
                    p.VerticalOffsetM = bounce * 0.032f;
                    p.HipsDeg = new Vector3(3f, sway * 12f, sway * 9f);
                    p.SpineDeg = new Vector3(-2f, -sway * 5f, -sway * 4f);
                    p.ChestDeg = new Vector3(2f + bounce * 3f, sway * 8f, sway * 5f);
                    p.HeadDeg = new Vector3(-2f + bounce * 4f, -sway * 6f, sway * 11f);

                    float leftUp = Mathf.Clamp01(sway);
                    float rightUp = Mathf.Clamp01(-sway);
                    p.LeftUpperArmDeg = new Vector3(Mathf.Lerp(22f, -20f, leftUp), 38f + pump * 10f, 16f);
                    p.RightUpperArmDeg = new Vector3(Mathf.Lerp(22f, -20f, rightUp), 38f - pump * 10f, 16f);
                    p.LeftElbowDeg = new Vector3(76f + leftUp * 14f, -34f, 0f);
                    p.RightElbowDeg = new Vector3(76f + rightUp * 14f, -34f, 0f);

                    p.LeftThighDeg = new Vector3(14f * leftUp + 4f, -3f, 0f);
                    p.RightThighDeg = new Vector3(14f * rightUp + 4f, -3f, 0f);
                    p.LeftKneeDeg = 18f * (1f - bounce) + 12f * leftUp;
                    p.RightKneeDeg = 18f * (1f - bounce) + 12f * rightUp;
                    p.LeftAnkleDeg = -10f * bounce;
                    p.RightAnkleDeg = -10f * bounce;
                }
                else if (u < 0.74f)
                {
                    FireBeatOnce(1, () => _expressionController?.PlayExpression("love", 2.2f));

                    // Phase 2: 双手高举左右彩虹挥摆，带动双马尾与燕尾裙摆大幅飘舞
                    p.VerticalOffsetM = bounce * 0.036f;
                    p.HipsDeg = new Vector3(2f, sway * 15f, sway * 11f);
                    p.SpineDeg = new Vector3(-3f, -sway * 6f, -sway * 5f);
                    p.ChestDeg = new Vector3(-3f, sway * 10f, -sway * 6f);
                    p.HeadDeg = new Vector3(-3f, -sway * 5f, -sway * 12f);

                    p.LeftUpperArmDeg = new Vector3(-56f + sway * 18f, 24f, -sway * 26f);
                    p.RightUpperArmDeg = new Vector3(-56f - sway * 18f, 24f, sway * 26f);
                    p.LeftElbowDeg = new Vector3(44f + bounce * 18f, -sway * 22f, 0f);
                    p.RightElbowDeg = new Vector3(44f + bounce * 18f, sway * 22f, 0f);

                    p.LeftThighDeg = new Vector3(16f * Mathf.Max(0f, sway), -4f, sway * 5f);
                    p.RightThighDeg = new Vector3(16f * Mathf.Max(0f, -sway), -4f, sway * 5f);
                    p.LeftKneeDeg = 22f * Mathf.Max(0f, sway) + 10f * (1f - bounce);
                    p.RightKneeDeg = 22f * Mathf.Max(0f, -sway) + 10f * (1f - bounce);
                    p.LeftAnkleDeg = -12f * bounce;
                    p.RightAnkleDeg = -12f * bounce;
                }
                else
                {
                    FireBeatOnce(2, () => _expressionController?.PlayExpression("wink", 2.0f));

                    // Phase 3: 轻跃定格太卜偶像 Pose（右手星辉高举，左手优雅叉腰，右脚微屈踮尖）
                    float poseIn = Smooth01((u - 0.74f) / 0.12f);
                    float hop = u < 0.84f ? Mathf.Sin(((u - 0.74f) / 0.10f) * Mathf.PI) * 0.045f : 0.008f;
                    p.VerticalOffsetM = hop;
                    p.HipsDeg = new Vector3(0f, 10f * poseIn, 7f * poseIn);
                    p.ChestDeg = new Vector3(-5f * poseIn, -6f * poseIn, -5f * poseIn);
                    p.HeadDeg = new Vector3(-4f * poseIn, -4f * poseIn, 11f * poseIn);

                    p.RightUpperArmDeg = new Vector3(Mathf.Lerp(-30f, -76f, poseIn), 18f, -10f);
                    p.RightElbowDeg = new Vector3(Mathf.Lerp(40f, 18f, poseIn), 0f, 0f);

                    p.LeftUpperArmDeg = new Vector3(Mathf.Lerp(-10f, 24f, poseIn), 14f, 14f * poseIn);
                    p.LeftElbowDeg = new Vector3(24f * poseIn, -78f * poseIn, 0f);

                    p.LeftThighDeg = new Vector3(2f, -3f, 0f);
                    p.RightThighDeg = new Vector3(14f * poseIn, -6f, 0f);
                    p.LeftKneeDeg = 4f;
                    p.RightKneeDeg = 28f * poseIn;
                    p.RightAnkleDeg = 16f * poseIn;
                }
                break;
            }
        }

        return p;
    }

    private static float Smooth01(float x)
    {
        float c = Mathf.Clamp01(x);
        return c * c * (3f - 2f * c);
    }
}
