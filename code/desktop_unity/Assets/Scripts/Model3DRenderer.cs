using System;
using System.Collections.Generic;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M0;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 3D 符玄渲染器 — 暖调二次元赛璐璐官方模型渲染、贴底定位与表情/动作调度。
///
/// 渲染与透明窗设计：
/// - 独立使用 MODEL3D_LAYER (Layer 30) 与局部 RenderTexture，从 Camera.main 剔除，
///   不篡改主相机 orthographicSize (200)，保证 Live2D 与 UI/拖拽坐标链路完好无损。
/// - Windows 独立播放器复用 NativeLive2DOverlay 逐像素 Alpha 分层窗口合成，
///   消除 DWM 色键黑洞与抗锯齿边缘锯齿；Unity Editor 内通过 OnGUI 预览叠加。
/// - 脚底（模型本地 Y=0）直接锚定屏幕 groundFloor（默认贴齐桌面工作区/任务栏上沿），
///   保留清晰的缩放比例（modelScale）与 Y 像素偏移（verticalOffset）调参口。
/// </summary>
[DefaultExecutionOrder(-10)]
[RequireComponent(typeof(DesktopPet))]
public partial class Model3DRenderer : MonoBehaviour, IPetRenderer
{
    public const string OfficialPrefabResourceName = "FuXuan_Official";
    public const string OfficialPrefabEditorPath = "Assets/Models/FuxuanOfficial/FuXuan_Official.prefab";
    private const int MODEL3D_LAYER = 30;
    private const float BASE_PIXEL_HEIGHT = 294f; // 配合 5 头身骨骼缩比后完整双鞋高度与 Live2D 高度对齐
    private const float CALF_SINK_RATIO = 0.25f;
    private const int SUPERSAMPLE_SCALE = 2;
    private const float OVERLAY_PADDING_PX = 72f;
    private const float OVERLAY_MIN_WIDTH_PX = 320f;
    private const float OVERLAY_MIN_HEIGHT_PX = 384f;
    private const int OVERLAY_SIZE_QUANTUM = 32;
    private const float FOOT_BOTTOM_MARGIN_PX = 8f;
    private const float TELE_FOV_DEG = 18f; // 接近长焦插画透视，减弱近大远小畸变

    [Header("模型 Prefab（留空时自动从 Resources/Editor 加载）")]
    public GameObject modelPrefab;

    [Header("显示尺寸与贴底调参（实机可微调）")]
    [Tooltip("整体视觉缩放倍率（1.0 对应 330px 取景基准）")]
    [Range(0.5f, 3.0f)]
    public float modelScale = 1.0f;

    [Tooltip("垂直 Y 偏移（像素：正值往下沉，负值往上抬）")]
    public float verticalOffset = 0f;

    [Tooltip("模型站立隔离世界 Y 原点（远离 0,0,0 防止与 Live2D/相机近裁面碰撞）")]
    public Vector3 isolatedWorldOrigin = new Vector3(0f, -200f, 0f);

    [Header("暖调赛璐璐材质实时微调（不开启则保留 52 套材质独立预设）")]
    public bool overrideShaderTuning = false;
    [Range(-0.15f, 0.15f)] public float hairHueShift = 0.008f;
    [Range(-0.5f, 0.5f)] public float skinWarmth = 0.20f;
    public Color globalShadowTint = new Color(0.80f, 0.67f, 0.82f, 1f);
    public Color globalOutlineColor = new Color(0.24f, 0.11f, 0.19f, 1f);
    [Range(0f, 0.015f)] public float globalOutlineWidth = 0.0024f;

    private DesktopPet _pet;
    private GameObject _modelRoot;
    private Animator _animator;
    private SkinnedMeshRenderer _meshRenderer;
    private FuXuanExpressionController _expressionController;
    private FuXuanProceduralMotion _proceduralMotion;
    private FuXuanLookAtController _lookAtController;
    private FuXuanMotionDirector _motionDirector;
    private bool _ownsImportedMovementLock;
    private FuXuanSpringBone _springBone;
    private Light _keyLight;

    // 局部叠加相机与 RT
    private Camera _overlayCamera;
    private RenderTexture _overlayRT;
    private RenderTexture _supersampledRT;
    private CommandBuffer _resolveOverlay;
    private Material _resolveMaterial;
    private int _overlayWidth;
    private int _overlayHeight;
    private Rect _overlayDrawRect;
    private Rect _inputBounds;
    private bool _overlayOwnerActive;
    private NativeLive2DOverlay _nativeOverlay;

    // 材质缓存（保留每个槽位独立的基础 Alpha 与描边基准宽，避免热调时覆盖各材质差异）
    private readonly List<Material> _runtimeMaterials = new List<Material>();
    private readonly List<float> _baseMaterialAlphas = new List<float>();
    private readonly List<float> _baseOutlineWidths = new List<float>();
    private FuXuanVisualProfile _visualProfile = new FuXuanVisualProfile();
    private float _currentFadeAlpha = 1f;

    // 模型物理规格与朝向
    private float _modelHeightMeters = 1.48f;
    private float _frontFacingYaw = 180f;
    private float _smoothYaw = 180f;
    private float? _debugYawOffsetDeg;
    private float _lastWalkFacingSign = 0f; // 0 = 正对屏幕，1 = 向右，-1 = 向左
    private Vector2 _previousScreenAnchor;
    private Vector2 _screenVelocity;
    private bool _hasScreenAnchor;
    private bool _initialized;
    private bool _loaded;

    public bool IsReady => _loaded && _modelRoot != null;
    public float CurrentAlpha => _currentFadeAlpha;

    private void Start()
    {
        EnsureInitialized();
    }

    public bool EnsureInitialized()
    {
        if (_initialized) return IsReady;
        _initialized = true;
        _pet = GetComponent<DesktopPet>();

        ExcludeModelLayerFromMainCamera();
        EnsureAnimeKeyLight();
        TryLoadModel();
        if (_loaded)
            SetupOverlayRendering();
        return IsReady;
    }

    private void ExcludeModelLayerFromMainCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        cam.cullingMask &= ~(1 << MODEL3D_LAYER);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
    }

    private void EnsureAnimeKeyLight()
    {
        // 3D 模型独占 Layer 30，避免受场景原有强俯射平行光干扰（把白袜和白裙压成暗灰）
        int modelMask = 1 << MODEL3D_LAYER;
        foreach (Light l in FindObjectsOfType<Light>())
        {
            if (l == null || l.type != LightType.Directional) continue;
            if (l.gameObject.name == "FuXuan_AnimeKeyLight")
            {
                _keyLight = l;
            }
            else
            {
                l.cullingMask &= ~modelMask;
            }
        }

        if (_keyLight == null)
        {
            var lightGo = new GameObject("FuXuan_AnimeKeyLight");
            lightGo.transform.SetParent(transform, false);
            _keyLight = lightGo.AddComponent<Light>();
            _keyLight.type = LightType.Directional;
        }

        // 平缓前上方补光：照亮前裙摆与白袜高光面，只在侧面与褶皱转折处留轻柔赛璐璐影
        _keyLight.cullingMask = modelMask;
        _keyLight.transform.rotation = Quaternion.Euler(14f, 18f, 0f);
        _keyLight.color = new Color(1.0f, 0.985f, 0.97f, 1f);
        _keyLight.intensity = 1.15f;
        _keyLight.shadows = LightShadows.None;
    }

    private void TryLoadModel()
    {
        if (modelPrefab == null)
            modelPrefab = Resources.Load<GameObject>(OfficialPrefabResourceName);

#if UNITY_EDITOR
        if (modelPrefab == null)
            modelPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(OfficialPrefabEditorPath);
#endif

        if (modelPrefab == null)
        {
            Debug.LogWarning("[Model3DRenderer] 未找到官方 3D 符玄 Prefab，将允许回退 Live2D");
            return;
        }

        _modelRoot = Instantiate(modelPrefab);
        _modelRoot.name = "FuXuan_3D_Instance";
        _modelRoot.transform.position = isolatedWorldOrigin;
        _modelRoot.transform.localScale = Vector3.one;
        SetLayerRecursively(_modelRoot, MODEL3D_LAYER);

        _animator = _modelRoot.GetComponentInChildren<Animator>(true);
        if (_animator != null)
        {
            _animator.applyRootMotion = false;
            if (_animator.runtimeAnimatorController == null)
                _animator.enabled = false;
        }

        _meshRenderer = _modelRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (_meshRenderer != null)
        {
            // 始终更新离屏包围盒，防止切视角或动画微摆时部分网格被裁剪
            _meshRenderer.updateWhenOffscreen = true;
            Bounds localB = _meshRenderer.localBounds;
            if (localB.size.y > 0.3f && localB.size.y < 3.0f)
                _modelHeightMeters = localB.size.y;

            _runtimeMaterials.Clear();
            _baseMaterialAlphas.Clear();
            Material[] mats = _meshRenderer.materials; // 实例化运行时可调材质副本
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                _runtimeMaterials.Add(m);
                float baseA = (m != null && m.HasProperty("_AlphaScale")) ? m.GetFloat("_AlphaScale") : 1f;
                _baseMaterialAlphas.Add(baseA);
                float baseW = (m != null && m.HasProperty("_OutlineWidth")) ? m.GetFloat("_OutlineWidth") : 0f;
                _baseOutlineWidths.Add(baseW);
            }
        }

        _proceduralMotion = _modelRoot.AddComponent<FuXuanProceduralMotion>();
        _proceduralMotion.Initialize(_modelRoot);

        // 根据校准到的本地前向量计算面向屏幕相机(-Z)所需 Yaw 角
        Vector3 localFwd = _proceduralMotion.LocalCharacterForward;
        _frontFacingYaw = Mathf.Atan2(-localFwd.x, -localFwd.z) * Mathf.Rad2Deg;
        _smoothYaw = _frontFacingYaw;
        _modelRoot.transform.rotation = Quaternion.Euler(0f, _smoothYaw, 0f);
        if (ChatManager.IsTestMode && FuXuanPet.Core.M0.M0GrabProbe.CanBind(_animator))
            _m12RestFeet = FuXuanPet.Core.M1.M1LocomotionDemo.CaptureRestFeet(_modelRoot.transform, _animator);

        _expressionController = _modelRoot.AddComponent<FuXuanExpressionController>();
        _expressionController.Initialize(_modelRoot);

        _lookAtController = _modelRoot.AddComponent<FuXuanLookAtController>();
        _lookAtController.Initialize(_modelRoot, _proceduralMotion);
        _expressionController.SetExternalLookAtActive(true);
        var microProfile = microLifeProfile != null ? microLifeProfile :
            Resources.Load<MicroLifeProfile>("M1/MicroLifeProfile");
        var rigProfile = characterRigProfile != null ? characterRigProfile :
            Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        if (microProfile != null && rigProfile != null)
        {
            _microLife = _modelRoot.AddComponent<MicroLifeLayer>();
            _microLife.Initialize(microProfile, rigProfile, _animator, _meshRenderer,
                _expressionController, _lookAtController, localFwd, _proceduralMotion.LocalCharacterUp);
        }

        _motionDirector = _modelRoot.AddComponent<FuXuanMotionDirector>();
        _motionDirector.Initialize(_modelRoot, _animator, _expressionController);
        _proceduralMotion.SetMotionDirector(_motionDirector);

        _springBone = _modelRoot.AddComponent<FuXuanSpringBone>();
        _springBone.Initialize(_modelRoot);

        InitializeStage();
        InitializeDesktopActions();
        _loaded = true;
        ApplyVisualProfile(FuXuanVisualProfile.LoadOrDefault(out bool loadedProfile, out _), rebuildRt: false);
        Debug.Log(
            $"[Model3DRenderer] 官方 3D 符玄就绪 | height={_modelHeightMeters:F2}m | frontYaw={_frontFacingYaw:F1}° | " +
            $"mats={_runtimeMaterials.Count} | msaa={GetEffectiveMsaaSamples()}x | profileDisk={loadedProfile} | " +
            $"customClips={_motionDirector.CustomClipCount} | " +
            $"physSpec={_springBone.HasOfficialPhysicsSpec} " +
            $"cols={_springBone.ColliderCount} dyn={_springBone.DynamicNodeCount} xlinks={_springBone.CrossLinkCount}"
        );
    }

    private void SetupOverlayRendering()
    {
        if (_modelRoot == null) return;

        float scale = GetRTScale();
        var camGo = new GameObject("FuXuan3D_OverlayCamera");
        camGo.transform.SetParent(transform, false);
        _overlayCamera = camGo.AddComponent<Camera>();
        _overlayCamera.cullingMask = 1 << MODEL3D_LAYER;
        _overlayCamera.clearFlags = CameraClearFlags.SolidColor;
        _overlayCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        _overlayCamera.orthographic = false;
        _overlayCamera.fieldOfView = _visualProfile != null ? _visualProfile.cameraFov : TELE_FOV_DEG;
        _overlayCamera.allowMSAA = true;
        _overlayCamera.nearClipPlane = 0.2f;
        _overlayCamera.farClipPlane = 40f;
        _overlayCamera.allowHDR = false;
        _overlayCamera.allowMSAA = false;
        _overlayCamera.enabled = _overlayOwnerActive;
        _resolveOverlay = new CommandBuffer { name = "Resolve FuXuan 3D overlay" };
        _overlayCamera.AddCommandBuffer(CameraEvent.AfterEverything, _resolveOverlay);
        RebuildOverlayRT(QuantizeSize(Mathf.CeilToInt(OVERLAY_MIN_WIDTH_PX * scale)),
            QuantizeSize(Mathf.CeilToInt(OVERLAY_MIN_HEIGHT_PX * scale)));

#if !UNITY_EDITOR
        _nativeOverlay = gameObject.GetComponent<NativeLive2DOverlay>();
        if (_nativeOverlay == null)
            _nativeOverlay = gameObject.AddComponent<NativeLive2DOverlay>();
#endif
    }

    public void SetOverlayActive(bool active)
    {
        if (_overlayOwnerActive != active)
            _hasScreenAnchor = false;
        _overlayOwnerActive = active;
        if (!active)
        {
            HideDialogue();
            EndDesktopTravel();
            if (_desktopGrab)
            {
                _m0GrabProbe?.Dispose();
                _m0GrabProbe = null;
                EndDesktopGrab();
                if (_pet != null) _pet.isDragging = false;
            }
            ResetStage();
#if !UNITY_EDITOR
            _nativeOverlay?.ClearDesktopClip();
#endif
            RevokeScreenRegion();
        }
        if (!active)
            StopAction(immediate: true);
        if (_modelRoot != null)
            _modelRoot.SetActive(active);
        if (_overlayCamera != null)
            _overlayCamera.enabled = active;
#if !UNITY_EDITOR
        if (active && _overlayRT != null)
        {
            if (_nativeOverlay == null)
                _nativeOverlay = gameObject.GetComponent<NativeLive2DOverlay>() ?? gameObject.AddComponent<NativeLive2DOverlay>();
            _nativeOverlay.SetSource(_overlayRT, _overlayDrawRect, premultipliedAlpha: true);
        }
#endif
    }

    public void SetAlpha(float alpha)
    {
        _currentFadeAlpha = Mathf.Clamp01(alpha);
        for (int i = 0; i < _runtimeMaterials.Count; i++)
        {
            Material m = _runtimeMaterials[i];
            if (m == null) continue;
            if (m.HasProperty("_AlphaScale"))
                m.SetFloat("_AlphaScale", _baseMaterialAlphas[i] * _currentFadeAlpha);
            else if (m.HasProperty("_Color"))
            {
                Color c = m.color;
                c.a = _baseMaterialAlphas[i] * _currentFadeAlpha;
                m.color = c;
            }
        }
    }

    [Header("M1 landing animation")]
    [SerializeField] private FuXuanPet.Core.M1.M1LandingProfile landingProfile;

    private FuXuanPet.Core.M1.M1LandingDemo _m1LandingDemo;
    private FuXuanPet.Core.M1.M1AnimationBridge _m1LandingBridge;
    private bool _m1RestoreProcedural;
    private Quaternion _m1LandingFacing;
    private Color _m1PriorCameraColor;

    internal bool StartM1LandingProbe()
    {
        if (!ChatManager.IsTestMode || !IsReady || !_overlayOwnerActive || _m1LandingDemo != null ||
            _m0GrabProbe != null || _m0AttentionProbe != null || _animator == null || !_animator.isHuman)
            return false;

        var profile = landingProfile != null ? landingProfile :
            Resources.Load<FuXuanPet.Core.M1.M1LandingProfile>("M1/LandingProfile");
        AnimationClip clip = profile != null ? profile.landingCushionClip : null;
        if (clip == null || clip.legacy || clip.length <= 0f)
            return false;

        EndDesktopTravel();
        _m1LandingFacing = _modelRoot.transform.rotation;
        _m1PriorCameraColor = _overlayCamera.backgroundColor;
        _overlayCamera.backgroundColor = new Color(0.12f, 0.105f, 0.145f, 1f);
        _m1RestoreProcedural = _proceduralMotion.enabled;
        _proceduralMotion.enabled = false;
        _m1LandingDemo = FuXuanPet.Core.M1.M1LandingDemo.Create();
        _m1LandingBridge = new FuXuanPet.Core.M1.M1AnimationBridge(_animator,
            _m1LandingDemo.Contact, clip, profile.fadeIn, profile.fadeOut, profile.blendCurve);
        return true;
    }

    [SerializeField] private FuXuanPet.Core.M1.LocomotionProfile locomotionProfile;
    private FuXuanPet.Core.M1.M1LocomotionDemo _m12Locomotion;
    private Pose[] _m12RestFeet;
    private bool _m12PriorProcedural;
    private Color _m12PriorCameraColor;

    internal bool StartM12Locomotion(bool fullBody)
    {
        if (!ChatManager.IsTestMode || !IsReady || !_overlayOwnerActive || _m12Locomotion != null ||
            _m1LandingDemo != null || _m0GrabProbe != null || _m0AttentionProbe != null ||
            _m12RestFeet == null)
            return false;

        var profile = locomotionProfile != null ? locomotionProfile :
            Resources.Load<FuXuanPet.Core.M1.LocomotionProfile>("M1/LocomotionProfile");
        if (profile == null || profile.turnLeftClip == null || profile.turnRightClip == null ||
            profile.walkStartClip == null || profile.walkLoopClip == null || profile.walkStopClip == null)
            return false;

        EndDesktopTravel();
        _m12PriorProcedural = _proceduralMotion.enabled;
        _m12PriorCameraColor = _overlayCamera.backgroundColor;
        _hasScreenAnchor = false;
        _proceduralMotion.enabled = false;
        if (fullBody) _overlayCamera.backgroundColor = new Color(0.12f, 0.105f, 0.145f, 1f);
        _m12Locomotion = new FuXuanPet.Core.M1.M1LocomotionDemo(_modelRoot.transform,
            _animator, profile, fullBody, _proceduralMotion.LocalCharacterForward, _m12RestFeet);
        return true;
    }

    internal bool StopM12Locomotion() => _m12Locomotion != null && _m12Locomotion.RequestStop();

    [Header("M1 micro-life")]
    [SerializeField] private MicroLifeProfile microLifeProfile;
    [SerializeField] private CharacterRigProfile characterRigProfile;
    private MicroLifeLayer _microLife;
    private bool _microLifeInspection;
    private bool _microLifeGaze;
    private Color _microLifePriorBackground;
    private bool _microLifePriorAutonomousIdle;

    internal bool StartMicroLifeInspection(int seed)
    {
        if (!ChatManager.IsTestMode || !IsReady || !_overlayOwnerActive || _microLifeInspection ||
            _m0AttentionProbe != null || _m0GrabProbe != null || _m1LandingDemo != null || _m12Locomotion != null ||
            _microLife == null || !_microLife.ResetSignals(seed, true))
            return false;
        EndDesktopTravel();
        _microLifeInspection = true;
        if (_motionDirector != null)
        {
            _microLifePriorAutonomousIdle = _motionDirector.enableAutonomousIdle;
            _motionDirector.enableAutonomousIdle = false;
            StopAction(immediate: true);
        }
        _microLifePriorBackground = _overlayCamera.backgroundColor;
        _overlayCamera.backgroundColor = new Color(0.12f, 0.105f, 0.145f, 1f);
        _hasScreenAnchor = false;
        return true;
    }

    internal bool SetMicroLifeInspectionGaze(bool active)
    {
        if (!_microLifeInspection) return false;
        _microLifeGaze = active;
        _lookAtController.SetGazeTarget(active ? 0.82f : (float?)null, active ? -0.30f : (float?)null);
        return true;
    }

    internal bool EndMicroLifeInspection()
    {
        if (!_microLifeInspection) return false;
        SetMicroLifeInspectionGaze(false);
        FinishM12Locomotion();
        if (_motionDirector != null) _motionDirector.enableAutonomousIdle = _microLifePriorAutonomousIdle;
        _microLifeInspection = false;
        _overlayCamera.backgroundColor = _microLifePriorBackground;
        _hasScreenAnchor = false;
        return true;
    }

    private void PrepareMicroLifeFrame()
    {
        if (_microLife == null || _pet == null) return;
        _microLife.BeginFrame(_m0AttentionProbe != null || _m0GazeTurn != null ||
            (_m0GrabProbe != null && !_m0GrabProbe.IsMouse));
        _proceduralMotion.MicroLifeIdleInUpdate = _microLife.OwnsIdle &&
            _m1LandingDemo == null && _m12Locomotion == null &&
            _pet.onGround && !_pet.isDragging && (_pet.isPaused || _pet.petVx == 0) &&
            !(_motionDirector?.IsPlayingAction ?? false);
    }

    private void UpdateMicroLifeOccupancy(bool walking)
    {
        if (_microLife == null) return;
        bool interacting = _pet.isDragging || (_expressionController?.IsSpeaking ?? false) ||
            (_motionDirector?.IsPlayingAction ?? false);
        bool vigorous = _pet.isDragging || !_pet.onGround || _m1LandingDemo != null;
        bool bodyBusy = vigorous || walking || interacting || RuleTravel || (_brainActive && !_brain.Source.Settled) || _debugYawOffsetDeg.HasValue ||
            (_m12Locomotion != null && !_m12Locomotion.Finished) ||
            (_proceduralMotion != null && _proceduralMotion.enabled && _proceduralMotion.HasMicroLifeBodyMotion);
        MicroLifeOccupancy occupancy = MicroLifeOccupancy.Free;
        if (interacting || ScreenOwnsPose || DialogueOwnsAttention) occupancy |= MicroLifeOccupancy.Gaze;
        if (bodyBusy || ScreenOwnsPose) occupancy |= MicroLifeOccupancy.Body;
        if (vigorous) occupancy |= MicroLifeOccupancy.Vigorous;
        _microLife.SetOccupancy(occupancy);
    }

    private void FixedUpdate()
    {
        StepDesktopActions();
        _m12Locomotion?.AdvanceFixed(Time.fixedDeltaTime);
    }

    private void Update()
    {
        PollScreenPerception();
        AdvanceDialogue();
        _boundaryLean?.Restore();
        PrepareMicroLifeFrame();
        _m1LandingBridge?.UpdatePose(Time.deltaTime);
        PresentDesktopActions();
        if (_m12Locomotion != null)
        {
            float remainder = Mathf.Clamp((float)(Time.timeAsDouble - Time.fixedTimeAsDouble), 0f, Time.fixedDeltaTime);
            _m12Locomotion.Present(remainder, Time.realtimeSinceStartupAsDouble);
        }
    }

    internal bool FinishM12Locomotion()
    {
        if (_m12Locomotion == null) return false;
        _m12Locomotion.Dispose();
        _m12Locomotion = null;
        if (_proceduralMotion != null) _proceduralMotion.enabled = _m12PriorProcedural;
        if (_overlayCamera != null) _overlayCamera.backgroundColor = _m12PriorCameraColor;
        _hasScreenAnchor = false;
        return true;
    }

    private void FinishM1LandingProbe()
    {
        if (_m1LandingBridge == null && _m1LandingDemo == null) return;
        _m1LandingBridge?.Dispose();
        _m1LandingBridge = null;
        if (_overlayCamera != null) _overlayCamera.backgroundColor = _m1PriorCameraColor;
        if (_proceduralMotion != null)
            _proceduralMotion.enabled = _m1RestoreProcedural;
        if (_m1LandingDemo != null) Destroy(_m1LandingDemo.gameObject);
        _m1LandingDemo = null;
    }

    private void LateUpdate()
    {
        if (!_loaded || _modelRoot == null || !_overlayOwnerActive) return;

        if (overrideShaderTuning)
            ApplyRuntimeColorTuning();

        UpdateImportedMovementLock();
        UpdateWorldPoseAndFraming();
        RenderDialogueBubble();
    }

    private void UpdateWorldPoseAndFraming()
    {
        if (_pet == null || _overlayCamera == null) return;

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        float userScale = Mathf.Max(0.25f, modelScale) * (_microLifeInspection ? 1.18f : 1f);
        float targetHeightPx = BASE_PIXEL_HEIGHT * userScale;
        float pixelsPerMeter = targetHeightPx / Mathf.Max(0.5f, _modelHeightMeters);

        // 显式表演/舞蹈期间锁定 DesktopPet 巡逻移动，防止中途被随机走路打断；表演结束自动归还移动权
        UpdateImportedMovementLock();

        // 平滑转身：表演/待机正对相机，行走时采用优雅 3/4 侧身朝向
        bool isWalking = RuleTravel ||
            (!_ownsImportedMovementLock && _pet.onGround && !_pet.isDragging && Mathf.Abs(_pet.petVx) > 0);
        if (isWalking)
            _lastWalkFacingSign = _pet.petVx > 0 ? 1f : -1f;
        else if (!_pet.isDragging && _pet.onGround)
            _lastWalkFacingSign = 0f;

        float desiredYawOffset = _lastWalkFacingSign * -32f; // ±32° 让走路兼顾侧面步态与正脸表情
        if (_m0AttentionProbe != null)
        {
            _m0AttentionProbe.Step(Time.realtimeSinceStartupAsDouble, dt,
                _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg,
                Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
            Vector2 gaze = _m0AttentionProbe.Gaze;
            _lookAtController.SetGazeTarget(_m0AttentionProbe.HasGaze ? (float?)gaze.x : null,
                _m0AttentionProbe.HasGaze ? (float?)gaze.y : null);
            _expressionController?.SetEyeTarget(_m0AttentionProbe.HasGaze ? (float?)gaze.x : null,
                _m0AttentionProbe.HasGaze ? (float?)gaze.y : null);
            desiredYawOffset = _m0AttentionProbe.YawOffset;
        }
        desiredYawOffset = UpdateScreenObservation(isWalking, pixelsPerMeter, dt, desiredYawOffset);
        TickStageGeometry();
        desiredYawOffset = ClampBoundaryYaw(desiredYawOffset);
        UpdateMicroLifeOccupancy(isWalking);
        float targetYaw = _frontFacingYaw + desiredYawOffset;
        float prevYaw = _smoothYaw;
        _brainObservationYaw = desiredYawOffset;
        if (_brainActive) _smoothYaw = _frontFacingYaw + _brain.Source.Current.Yaw;
        else if (RuleTravel) _smoothYaw = _modelRoot.transform.eulerAngles.y;
        else _smoothYaw = Mathf.LerpAngle(_smoothYaw, targetYaw, dt * 8f);
        float yawRateTilt = Mathf.Clamp(Mathf.DeltaAngle(prevYaw, _smoothYaw) * 0.45f, -10f, 10f);

        _proceduralMotion?.UpdateState(isWalking, _pet.onGround, _pet.isDragging, yawRateTilt);
        if (_springBone != null)
            _springBone.ImportedMotionWeight = _motionDirector != null ? _motionDirector.ExternalMotionWeight : 0f;
        if (_lookAtController != null)
        {
            float baseDamp = (_pet.isDragging || !_pet.onGround) ? 0.22f : (isWalking ? 0.45f : 1.0f);
            float actDamp = _motionDirector != null ? _motionDirector.RecommendedGazeDamping : 1.0f;
            _lookAtController.SetDampingWeight(baseDamp * actDamp);
        }
        float bounceM = _proceduralMotion != null ? _proceduralMotion.CurrentVerticalBounceMeters : 0f;
        Vector3 localRootXZ = _proceduralMotion != null ? _proceduralMotion.CurrentRootLocalOffsetMeters : Vector3.zero;
        Vector3 worldRootXZ = Quaternion.Euler(0f, _smoothYaw, 0f) * localRootXZ;

        // 将角色本地 Y=0 脚底锚定在 isolatedWorldOrigin + 行走/舞蹈贴地偏移
        bool m1LandingActive = _m1LandingDemo != null;
        bool m12Active = _m12Locomotion != null;
        bool m12Full = m12Active && _m12Locomotion.FullBody;
        bool fullBodyInspection = m12Full || _microLifeInspection;
        bool grabProbeActive = _m0GrabProbe != null;
        bool mouseGrabActive = grabProbeActive && _m0GrabProbe.IsMouse;
        if (grabProbeActive)
        {
            bool finished;
            if (_desktopGrab)
            {
                _m0GrabProbe.PresentDesktop(FixedFrameRemainder(), _desktopActions.LandingOwnsPose);
                finished = _desktopGrabFinished && !_desktopActions.LandingPlaying;
            }
            else
            {
                finished = _m0GrabProbe.Step(Time.realtimeSinceStartupAsDouble, dt);
                _m0GrabProbe.Present();
            }
            if (_m0GrabProbe.IsMouse && _m0GrabProbe.LimitReason != null && !_m0ReportedRefusal)
            {
                _m0ReportedRefusal = true;
                FindObjectOfType<DragHandler>()?.ReportM0Refusal(_m0GrabProbe.LimitReason);
            }
            if (finished)
            {
                if (_m0GrabProbe.IsMouse)
                {
                    _pet.petX += Mathf.RoundToInt((_m0GrabProbe.Current?.RootPose.position.x ?? 0f) * pixelsPerMeter);
                    _pet.isDragging = false;
                }
                _m0GrabProbe.Dispose();
                _m0GrabProbe = null;
                EndDesktopGrab();
            }
        }
        else if (m1LandingActive)
        {
            _modelRoot.transform.SetPositionAndRotation(
                isolatedWorldOrigin + Vector3.up * _m1LandingDemo.VisualHeight, _m1LandingFacing);
            if (_m1LandingDemo.Finished)
            {
                Debug.Log("[M1Landing] low/high comparison complete");
                FinishM1LandingProbe();
            }
        }
        else if (!m12Active && !OwnsDesktopTravel)
        {
            _modelRoot.transform.position = isolatedWorldOrigin + worldRootXZ + Vector3.up * bounceM;
            _modelRoot.transform.rotation = Quaternion.Euler(0f, _smoothYaw, 0f);
        }
        _modelRoot.transform.localScale = Vector3.one;

        // 局部叠加相机尺寸：舞蹈/动作期间适当放宽左右边距，防止宽展挥手、踢腿与长飘带被 RT 裁切
        float danceFullFootWeight = (_motionDirector != null && _motionDirector.NeedsGroundAnchor)
            ? Mathf.Clamp01(_motionDirector.ExternalMotionWeight)
            : 0f;
        float calfSinkPx = targetHeightPx * CALF_SINK_RATIO * (1f - danceFullFootWeight);
        float visibleBodyHeightPx = Mathf.Max(140f, targetHeightPx - calfSinkPx);
        if (grabProbeActive || m1LandingActive || fullBodyInspection)
        {
            calfSinkPx = 0f;
            visibleBodyHeightPx = targetHeightPx * 1.75f;
        }
        if (_m0GazeTurn != null)
        {
            calfSinkPx = 0f;
            visibleBodyHeightPx = targetHeightPx * 1.28f;
        }
        float widthFactor = (m12Active || _microLifeInspection) ? 2.55f : (grabProbeActive || m1LandingActive || _m0GazeTurn != null ? 1.6f :
            ((_motionDirector != null && _motionDirector.IsPlayingAction) ? 1.48f : 0.96f));
        float cropWidthPx = Mathf.Max(OVERLAY_MIN_WIDTH_PX, targetHeightPx * widthFactor + OVERLAY_PADDING_PX * 2f);
        float cropHeightBasis = (m12Active || _microLifeInspection) ? visibleBodyHeightPx : targetHeightPx;
        float cropHeightPx = Mathf.Max(OVERLAY_MIN_HEIGHT_PX, cropHeightBasis + FOOT_BOTTOM_MARGIN_PX + OVERLAY_PADDING_PX + 28f);

        float rtScale = GetRTScale();
        int texW = QuantizeSize(Mathf.CeilToInt(cropWidthPx * rtScale));
        int texH = QuantizeSize(Mathf.CeilToInt(cropHeightPx * rtScale));
        if (!(_pet.isDragging && _overlayRT != null) &&
            (_overlayWidth != texW || _overlayHeight != texH))
        {
            if (Mathf.Abs(texW - _overlayWidth) > OVERLAY_SIZE_QUANTUM ||
                Mathf.Abs(texH - _overlayHeight) > OVERLAY_SIZE_QUANTUM)
                RebuildOverlayRT(texW, texH);
        }

        float footScreenX = RuleTravel
            ? DesktopTravelScreenX(_desktopActions.Travel.DesktopVisualX(FixedFrameRemainder()))
            : _pet.petX + _pet.petWidth * 0.5f;
        float footScreenY = _pet.petY + _pet.petHeight + verticalOffset;
        if ((grabProbeActive && !mouseGrabActive) || m1LandingActive || _m0GazeTurn != null)
        {
            footScreenX = Screen.width * 0.5f;
            footScreenY = _pet.GetGroundFloor() - Mathf.Max(36f, targetHeightPx * 0.18f);
        }
        if (m12Active || _microLifeInspection)
        {
            footScreenX = Screen.width * (fullBodyInspection ? 0.5f : 0.68f);
            footScreenY = _pet.GetGroundFloor() - (fullBodyInspection ? targetHeightPx * 0.28f : 0f);
        }
        UpdateSpringBoneScreenMotion(new Vector2(footScreenX, -footScreenY), pixelsPerMeter, dt);
        if (_m1LandingDemo != null && _springBone != null)
            _springBone.IsGrounded = _m1LandingDemo.Contact.IsGrounded;

        if (_motionDirector != null && _motionDirector.NeedsGroundAnchor)
        {
            // Give the choreography room for extended arms even near the screen edge.
            // Only the projection and its hit area move, so the pet's physics stay anchored.
            float horizontalMargin = Mathf.Min(Screen.width * 0.5f, targetHeightPx * 0.56f);
            float framedX = Mathf.Clamp(footScreenX, horizontalMargin, Screen.width - horizontalMargin);
            footScreenX = Mathf.Lerp(footScreenX, framedX, _motionDirector.ExternalMotionWeight);
        }

        // 完整保留双脚与紫色系带鞋贴齐任务栏上沿，不再向下沉没裁剪小腿
        float actualCropW = _overlayWidth / Mathf.Max(0.1f, rtScale);
        float actualCropH = _overlayHeight / Mathf.Max(0.1f, rtScale);
        float drawX = Mathf.Clamp(footScreenX - actualCropW * 0.5f, 0f, Mathf.Max(0f, Screen.width - actualCropW));
        float footBottomMargin = fullBodyInspection ? targetHeightPx * 0.15f : FOOT_BOTTOM_MARGIN_PX;
        float desiredFootY = footScreenY;
        if (m12Active || _microLifeInspection)
            desiredFootY += Mathf.Max(0f, Screen.height - _pet.GetGroundFloor()) + calfSinkPx;
        float idealDrawY = desiredFootY - actualCropH + footBottomMargin;
        float drawY = Mathf.Clamp(idealDrawY, 0f, Mathf.Max(0f, Screen.height - actualCropH));
        _overlayDrawRect = new Rect(drawX, drawY, actualCropW, actualCropH);

        float projectedFootY = drawY + actualCropH - footBottomMargin;
        if (m12Active && idealDrawY >= 0f && desiredFootY >= Screen.height)
            projectedFootY = desiredFootY;
        float inputTop = Mathf.Max(0f, projectedFootY - targetHeightPx);
        float inputBottom = Mathf.Min(projectedFootY, Screen.height);
        float inputWidth = targetHeightPx * 0.5f;
        _inputBounds = new Rect(footScreenX - inputWidth * 0.5f, inputTop,
            inputWidth, Mathf.Max(0f, inputBottom - inputTop));

        float visibleWorldH = actualCropH / pixelsPerMeter;
        float activeFov = _overlayCamera != null ? _overlayCamera.fieldOfView : TELE_FOV_DEG;
        float tanHalf = Mathf.Tan(activeFov * 0.5f * Mathf.Deg2Rad);
        float camDist = visibleWorldH / (2f * tanHalf);
        float camCenterYFromFeet = (projectedFootY - _overlayDrawRect.center.y) / pixelsPerMeter;

        // 水平方向跟随 drawRect 裁切偏移，防止贴屏幕最左/最右边缘时角色偏出 RT
        float localAnchorPxX = footScreenX - drawX;
        float worldOffsetX = (actualCropW * 0.5f - localAnchorPxX) / pixelsPerMeter;

        _overlayCamera.aspect = (float)_overlayWidth / Mathf.Max(1, _overlayHeight);
        _overlayCamera.transform.position = isolatedWorldOrigin + new Vector3(worldOffsetX, camCenterYFromFeet, -camDist);
        _overlayCamera.transform.rotation = Quaternion.identity;
        if (m1LandingActive || (_m0GrabProbe != null && _m0GrabProbe.IsLift && CaptureLiftExternally))
        {
            Quaternion inspectionAngle = Quaternion.Euler(0f, -23f, 0f);
            _overlayCamera.transform.SetPositionAndRotation(
                isolatedWorldOrigin + new Vector3(worldOffsetX, camCenterYFromFeet, 0f) +
                inspectionAngle * (Vector3.back * camDist), inspectionAngle);
        }

#if !UNITY_EDITOR
        if (_nativeOverlay != null && BoundaryProfile != null)
            _nativeOverlay.SetDesktopClip(StageSpace.Left, StageSpace.Right);
        _nativeOverlay?.SetSource(_overlayRT, _overlayDrawRect, premultipliedAlpha: true);
#endif
    }

    internal bool TryGetInputBounds(out Rect bounds)
    {
        bounds = _inputBounds;
        return _overlayOwnerActive && bounds.height > 0f;
    }

    private void UpdateSpringBoneScreenMotion(Vector2 anchor, float pixelsPerMeter, float dt)
    {
        if (_springBone == null || dt <= 0f) return;

        _springBone.ImportedMotionWeight = _motionDirector != null ? _motionDirector.ExternalMotionWeight : 0f;
        _springBone.IsGrounded = _pet.onGround && !_pet.isDragging;
        _springBone.GroundHeight = isolatedWorldOrigin.y;
        Vector2 delta = (anchor - _previousScreenAnchor) / pixelsPerMeter;
        _previousScreenAnchor = anchor;
        if (!_hasScreenAnchor || delta.sqrMagnitude > 0.36f)
        {
            // Renderer switches and screen relocations should not fling the cloth.
            _hasScreenAnchor = true;
            _screenVelocity = Vector2.zero;
            return;
        }

        // The overlay moves on screen while the model stays in its private world.
        // Feed the change in screen velocity once, including acceleration and braking.
        Vector2 measuredVelocity = Vector2.ClampMagnitude(delta / dt, 4f);
        Vector2 smoothedVelocity = Vector2.Lerp(_screenVelocity, measuredVelocity, 1f - Mathf.Exp(-dt * 18f));
        _springBone.AddExternalImpulse(Vector2.ClampMagnitude(_screenVelocity - smoothedVelocity, 0.42f));
        _screenVelocity = smoothedVelocity;
    }

    private void ApplyRuntimeColorTuning()
    {
        foreach (Material m in _runtimeMaterials)
        {
            if (m == null) continue;
            bool isHair = m.name.StartsWith("髪") || m.name.StartsWith("馬尾");
            bool isFace = m.name == "顏" || m.name == "口齒" || m.name == "眉目" || m.name == "二重";

            if (isHair && m.HasProperty("_HueShift")) m.SetFloat("_HueShift", hairHueShift);
            if (isFace && m.HasProperty("_Warmth")) m.SetFloat("_Warmth", skinWarmth);
            if (!isFace && m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", globalShadowTint);
            if (m.HasProperty("_OutlineColor")) m.SetColor("_OutlineColor", globalOutlineColor);
            if (m.HasProperty("_OutlineWidth") && m.HasProperty("_OutlineEnable") && m.GetFloat("_OutlineEnable") > 0.5f)
                m.SetFloat("_OutlineWidth", globalOutlineWidth);
        }
    }

    public void ReloadVisualProfile()
    {
        FuXuanVisualProfile loaded = FuXuanVisualProfile.LoadOrDefault(out bool fromDisk, out string path);
        ApplyVisualProfile(loaded, rebuildRt: true);
        Debug.Log($"[Model3DRenderer] 已重载视觉配置 (fromDisk={fromDisk}, path={path}) | {GetVisualProfileSummary()}");
    }

    public string GetVisualProfileSummary()
    {
        FuXuanVisualProfile p = _visualProfile ?? new FuXuanVisualProfile();
        return $"3dprofile: scale={p.modelScale:F2}, yOff={p.verticalOffset:F0}, fov={p.cameraFov:F1}, " +
               $"msaa={GetEffectiveMsaaSamples()}x, outlineScale={p.outlineWidthScale:F2}, " +
               $"heroLight={p.cameraLightBlend:F2}, head=({p.headScaleX:F2},{p.headScaleY:F2},{p.headScaleZ:F2}), " +
               $"legY={p.legHeightScale:F2}";
    }

    private int GetEffectiveMsaaSamples()
    {
        int requested = _visualProfile != null ? _visualProfile.msaaLevel : 4;
        if (SystemInfo.supportsMultisampledTextures == 0) return 1;
        return requested >= 4 ? 4 : (requested >= 2 ? 2 : 1);
    }

    private void ApplyVisualProfile(FuXuanVisualProfile profile, bool rebuildRt)
    {
        if (profile == null) return;
        profile.ClampSafe();
        int prevMsaa = GetEffectiveMsaaSamples();
        _visualProfile = profile;

        modelScale = profile.modelScale;
        verticalOffset = profile.verticalOffset;
        if (_overlayCamera != null)
            _overlayCamera.fieldOfView = profile.cameraFov;

        _proceduralMotion?.ApplyVisualProfile(profile);

        for (int i = 0; i < _runtimeMaterials.Count; i++)
        {
            Material m = _runtimeMaterials[i];
            if (m == null) continue;
            if (m.HasProperty("_CameraLightBlend"))
                m.SetFloat("_CameraLightBlend", profile.cameraLightBlend);
            if (i < _baseOutlineWidths.Count && _baseOutlineWidths[i] > 0f && m.HasProperty("_OutlineWidth"))
                m.SetFloat("_OutlineWidth", _baseOutlineWidths[i] * profile.outlineWidthScale);

            if (profile.overrideColors)
            {
                bool isHair = m.name.StartsWith("髪") || m.name.StartsWith("馬尾");
                bool isFace = m.name == "顏";
                if (isHair)
                {
                    if (m.HasProperty("_HueShift")) m.SetFloat("_HueShift", profile.hairHueShift);
                    if (m.HasProperty("_ValueScale")) m.SetFloat("_ValueScale", profile.hairBrightness);
                }
                if (isFace && m.HasProperty("_Warmth"))
                    m.SetFloat("_Warmth", profile.skinWarmth);
            }
        }

        if (rebuildRt && _overlayCamera != null && prevMsaa != GetEffectiveMsaaSamples() && _overlayWidth > 0 && _overlayHeight > 0)
            RebuildOverlayRT(_overlayWidth, _overlayHeight);
    }

    public void PlayExpression(string expressionName, float duration = 4.5f)
    {
        if (!IsReady) return;
        _expressionController?.PlayExpression(expressionName, duration);
    }

    public void PulseSpeaking(float duration = 1.2f)
    {
        if (!IsReady) return;
        _expressionController?.PulseSpeaking(duration);
    }

    public void SpeakText(string text, float durationOverride = -1f)
    {
        if (!IsReady) return;
        _expressionController?.SpeakText(text, durationOverride);
    }

    public bool PlayAction(string actionName, float durationOverride = -1f)
    {
        if (!IsReady || _motionDirector == null || !_motionDirector.PlayAction(actionName, durationOverride))
            return false;

        if (_motionDirector.NeedsGroundAnchor && _pet != null && (!_pet.onGround || _pet.isDragging))
        {
            StopAction(immediate: true);
            return false;
        }
        UpdateImportedMovementLock();
        return true;
    }

    public void StopAction(bool immediate = false)
    {
        _motionDirector?.StopAction(immediate);
        UpdateImportedMovementLock();
    }

    private void UpdateImportedMovementLock()
    {
        if (_pet == null) return;
        bool needsLock = _overlayOwnerActive && !_pet.isDragging
            && (DialogueOwnsAttention || (_motionDirector != null && _motionDirector.NeedsGroundAnchor));
        if (_ownsImportedMovementLock && !needsLock)
        {
            _pet.SetActionMovementLock(false);
            _ownsImportedMovementLock = false;
        }
        else if (needsLock && !_pet.IsActionMovementLocked)
        {
            _pet.SetActionMovementLock(true);
            _ownsImportedMovementLock = true;
        }
    }

    public string[] GetAvailableActions()
    {
        return _motionDirector != null ? _motionDirector.GetAvailableActions() : Array.Empty<string>();
    }

    public string GetActionDebugStatus()
    {
        return _motionDirector != null ? _motionDirector.GetDebugStatus() : "3dact: unavailable";
    }

    public void StartSnapshotBurst(string prefix, float durationSec, int fps)
    {
        if (!IsReady) return;
        string safePrefix = string.IsNullOrWhiteSpace(prefix) ? "burst" : prefix.Trim();
        float clampedDur = Mathf.Clamp(durationSec, 0.5f, 30f);
        int clampedFps = Mathf.Clamp(fps, 5, 30);
        StartCoroutine(RecordSnapshotBurstCoroutine(safePrefix, clampedDur, clampedFps));
    }

    private System.Collections.IEnumerator RecordSnapshotBurstCoroutine(string prefix, float durationSec, int fps)
    {
        string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures", prefix);
        System.IO.Directory.CreateDirectory(dir);
        float interval = 1f / fps;
        float startTime = Time.realtimeSinceStartup;
        float nextAt = startTime;
        int frameIndex = 0;

        Debug.Log($"[Model3DRenderer] 开始 3D 连拍录制: prefix={prefix}, dur={durationSec:F1}s, fps={fps}");
        while (Time.realtimeSinceStartup - startTime < durationSec)
        {
            yield return new WaitForEndOfFrame();
            float now = Time.realtimeSinceStartup;
            if (now + 0.002f < nextAt) continue;
            nextAt += interval;
            if (nextAt < now) nextAt = now + interval;

            byte[] png = CaptureModelSnapshot(cropToModelArea: false);
            if (png != null && png.Length > 0)
            {
                string path = System.IO.Path.Combine(dir, $"frame_{frameIndex:D4}.png");
                System.IO.File.WriteAllBytes(path, png);
                frameIndex++;
            }
        }
        Debug.Log($"[Model3DRenderer] 3D 连拍录制完成: prefix={prefix}, frames={frameIndex}, dir={dir}");
    }

    public byte[] CaptureModelSnapshot(bool cropToModelArea = true)
    {
        if (_overlayRT == null || !_overlayRT.IsCreated()) return null;
        RenderTexture saved = RenderTexture.active;
        Texture2D tex = null;
        try
        {
            int w = _overlayRT.width;
            int h = _overlayRT.height;
            RenderTexture.active = _overlayRT;
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);

            // The render target contains premultiplied RGB, while PNG readers expect straight alpha.
            var pixels = tex.GetRawTextureData<Color32>();
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 pixel = pixels[i];
                if (pixel.a == 0 || pixel.a == 255) continue;
                pixel.r = UnpremultiplyChannel(pixel.r, pixel.a);
                pixel.g = UnpremultiplyChannel(pixel.g, pixel.a);
                pixel.b = UnpremultiplyChannel(pixel.b, pixel.a);
                pixels[i] = pixel;
            }
            return tex.EncodeToPNG();
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[Model3DRenderer] 截图失败: {ex.Message}");
            return null;
        }
        finally
        {
            RenderTexture.active = saved;
            if (tex != null) Destroy(tex);
        }
    }

    private static byte UnpremultiplyChannel(byte channel, byte alpha)
    {
        return (byte)Mathf.Min(255, (channel * 255 + alpha / 2) / alpha);
    }

    public void OnPerformanceTierChanged(PerformanceTier tier)
    {
        Debug.Log($"[Model3DRenderer] 性能档位同步: {tier}");
    }

    private void RebuildOverlayRT(int width, int height)
    {
        _overlayWidth = Mathf.Max(64, width);
        _overlayHeight = Mathf.Max(64, height);
        _resolveOverlay.Clear();
        ReleaseOverlayTextures();

        _overlayRT = new RenderTexture(_overlayWidth, _overlayHeight, 0, RenderTextureFormat.ARGB32)
        {
            name = "FuXuan3DOverlayRT",
            useMipMap = false
        };
        _overlayRT.Create();

        // 4x 硬件 MSAA + 2x 超采样（等效 16x 覆盖），经预乘安全 Resolve Shader 缩回桌面像素，彻底消除发饰/描边锯齿且零黑边
        int msaaSamples = GetEffectiveMsaaSamples();
        _supersampledRT = new RenderTexture(_overlayWidth * SUPERSAMPLE_SCALE,
            _overlayHeight * SUPERSAMPLE_SCALE, 24, RenderTextureFormat.ARGB32)
        {
            name = "FuXuan3DSupersampledRT",
            antiAliasing = msaaSamples,
            filterMode = FilterMode.Bilinear,
            useMipMap = false
        };
        _supersampledRT.Create();
        _overlayCamera.targetTexture = _supersampledRT;
        _overlayCamera.allowMSAA = msaaSamples > 1;
        if (_resolveMaterial == null)
        {
            Shader resolveShader = Shader.Find("FuXuan/AnimeOverlayResolve");
            if (resolveShader != null)
                _resolveMaterial = new Material(resolveShader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (_resolveMaterial != null)
            _resolveOverlay.Blit(_supersampledRT, _overlayRT, _resolveMaterial);
        else
            _resolveOverlay.Blit(_supersampledRT, _overlayRT);
    }

    private void ReleaseOverlayTextures()
    {
        if (_overlayRT != null)
        {
            _overlayRT.Release();
            Destroy(_overlayRT);
            _overlayRT = null;
        }
        if (_supersampledRT != null)
        {
            _supersampledRT.Release();
            Destroy(_supersampledRT);
            _supersampledRT = null;
        }
    }

    private float GetRTScale()
    {
        var pm = _pet != null ? _pet.GetPerformanceMonitor() : null;
        return pm != null ? Mathf.Clamp(pm.rtResolutionScale, 0.5f, 1.0f) : 1.0f;
    }

    private static int QuantizeSize(int value)
    {
        int safe = Mathf.Max(OVERLAY_SIZE_QUANTUM, value);
        return ((safe + OVERLAY_SIZE_QUANTUM - 1) / OVERLAY_SIZE_QUANTUM) * OVERLAY_SIZE_QUANTUM;
    }

    private static void SetLayerRecursively(GameObject go, int layer)
    {
        if (go == null) return;
        go.layer = layer;
        foreach (Transform child in go.transform)
            SetLayerRecursively(child.gameObject, layer);
    }

#if UNITY_EDITOR
    private void OnGUI()
    {
        if (!_overlayOwnerActive || _overlayRT == null || !_overlayRT.IsCreated()) return;
        if (_overlayDrawRect.width <= 1f || _overlayDrawRect.height <= 1f) return;
        GUI.depth = 1;
        GUI.DrawTexture(_overlayDrawRect, _overlayRT, ScaleMode.StretchToFill, true);
    }
#endif

    private void OnDestroy()
    {
        HideDialogue();
        RevokeScreenRegion();
        FinishM12Locomotion();
        FinishM1LandingProbe();
        EndDesktopTravel();
        _desktopActions?.Dispose();
        _m0GrabProbe?.Dispose();
        _m0GrabProbe = null;
        _overlayOwnerActive = false;
        UpdateImportedMovementLock();
        foreach (Material m in _runtimeMaterials)
            if (m != null) Destroy(m);
        _runtimeMaterials.Clear();
        _baseMaterialAlphas.Clear();

        if (_resolveOverlay != null)
        {
            if (_overlayCamera != null)
                _overlayCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _resolveOverlay);
            _resolveOverlay.Release();
            _resolveOverlay = null;
        }
        if (_resolveMaterial != null)
        {
            Destroy(_resolveMaterial);
            _resolveMaterial = null;
        }
        ReleaseOverlayTextures();
        if (_overlayCamera != null)
        {
            Destroy(_overlayCamera.gameObject);
            _overlayCamera = null;
        }
        if (_modelRoot != null)
        {
            Destroy(_modelRoot);
            _modelRoot = null;
        }
    }

    #region IPetRenderer

    public void ShowDragPose()
    {
        InterruptDialogue("grab took control");
        StopAction();
        _proceduralMotion?.UpdateState(false, false, true, 0f);
        _expressionController?.PlayExpression("surprise", 1.8f);
    }

    public void ShowClickPose(Vector2 screenPos)
    {
        _proceduralMotion?.TriggerClick();
        _expressionController?.PlayExpression("smile", 2.8f);
    }

    public void ShowLandPose()
    {
        _proceduralMotion?.TriggerLand();
        _springBone?.AddExternalImpulse(Vector3.down * 0.18f);
    }

    public void ShowWalkPose()
    {
        _proceduralMotion?.UpdateState(true, true, false, 0f);
    }

    public void ShowStopPose(float lockSeconds)
    {
        _proceduralMotion?.UpdateState(false, true, false, 0f);
    }

    public void ShowWallHitPose(int direction)
    {
        _proceduralMotion?.TriggerWallHit(direction);
        _expressionController?.PlayExpression("confused", 1.8f);
    }

    private FuXuanPet.Core.M0.M0AttentionProbe _m0AttentionProbe;
    private FuXuanPet.Core.M0.M0GazeTurnView _m0GazeTurn;
    private FuXuanPet.Core.M0.M0GrabProbe _m0GrabProbe;
    private bool _m0ReportedRefusal;
    private Vector2 _m0MouseStart;
    private float _m0PixelsPerMeter;

    internal bool IsM0MouseGrabActive => _m0GrabProbe != null && _m0GrabProbe.IsMouse;

    internal bool UsesM0MouseGrab => _overlayOwnerActive && (_desktopActions != null || LegacyMouseProbe);

    private Vector3[] M0MouseAnchors()
    {
        Transform chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
        Transform left = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        Transform right = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Vector3 shoulder = left != null && right != null ? Vector3.Lerp(right.position, chest.position, landingProfile != null ? landingProfile.shoulderTowardsChest : .24f) : chest.position;
        Vector3 back = _modelRoot.transform.TransformDirection(_proceduralMotion.LocalCharacterForward);
        Vector3 collar = chest.position + Vector3.up * (landingProfile != null ? landingProfile.collarRise : .09f) -
            back * (landingProfile != null ? landingProfile.collarDepth : .045f);
        return new[] { shoulder, collar };
    }

    private Vector2 M0AnchorScreenPoint(Vector3 world)
    {
        Vector3 viewport = _overlayCamera.WorldToViewportPoint(world);
        return new Vector2(_overlayDrawRect.x + viewport.x * _overlayDrawRect.width,
            _overlayDrawRect.y + (1f - viewport.y) * _overlayDrawRect.height);
    }

    internal bool TryResolveM0MouseAnchor(Vector2 start, out Vector3 localAnchor)
    {
        localAnchor = Vector3.zero;
        if (!UsesM0MouseGrab || !IsReady || _m0GrabProbe != null || _m0AttentionProbe != null ||
            !FuXuanPet.Core.M0.M0GrabProbe.CanBind(_animator))
            return false;

        float radius = (landingProfile != null ? landingProfile.grabRadiusOfHeight : .036f) * BASE_PIXEL_HEIGHT * modelScale;
        foreach (Vector3 anchor in M0MouseAnchors())
        {
            if ((M0AnchorScreenPoint(anchor) - start).sqrMagnitude > radius * radius)
                continue;
            localAnchor = _modelRoot.transform.InverseTransformPoint(anchor);
            return true;
        }
        return false;
    }

    internal bool TryStartM0MouseGrab(Vector2 start, Vector3 localAnchor)
    {
        if (!UsesM0MouseGrab || !IsReady || _m0GrabProbe != null || _m0AttentionProbe != null)
            return false;

        if (!_pet.onGround && !LegacyMouseProbe) return false;
        EndDesktopTravel();
        _desktopGrab = _desktopActions != null && !LegacyMouseProbe;
        if (_desktopGrab) _desktopActions.BeginGrab();

        _m0MouseStart = start;
        _m0PixelsPerMeter = BASE_PIXEL_HEIGHT * Mathf.Max(0.25f, modelScale) / Mathf.Max(0.5f, _modelHeightMeters);
        _m0ReportedRefusal = false;
        _pet.isDragging = true;
        InterruptDialogue("grab took control");
        StartM0Grab(FuXuanPet.Core.M0.M0GrabProbe.Scenario.Mouse, _modelRoot.transform.TransformPoint(localAnchor));
        return true;
    }

    internal bool TryGetM0MouseReplay(bool limit, out Vector2 start, out Vector2 end)
    {
        start = end = Vector2.zero;
        if (!UsesM0MouseGrab || !IsReady || !FuXuanPet.Core.M0.M0GrabProbe.CanBind(_animator))
            return false;
        start = M0AnchorScreenPoint(M0MouseAnchors()[limit ? 1 : 0]);
        float pixelsPerMeter = BASE_PIXEL_HEIGHT * Mathf.Max(0.25f, modelScale) / Mathf.Max(0.5f, _modelHeightMeters);
        end = start + new Vector2(0.025f, limit ? -0.72f : -0.24f) * pixelsPerMeter;
        return true;
    }

    internal void MoveM0MouseGrab(Vector2 screen)
    {
        Vector2 delta = (screen - _m0MouseStart) / Mathf.Max(1f, _m0PixelsPerMeter);
        _m0GrabProbe?.MoveMouse(new Vector3(delta.x, -delta.y, 0f));
    }

    internal void ReleaseM0MouseGrab() => _m0GrabProbe?.ReleaseMouse();

    internal bool StartM0GrabProbe(string scenario)
    {
        if (!ChatManager.IsTestMode || !IsReady || _m0AttentionProbe != null || _m0GrabProbe != null ||
            !FuXuanPet.Core.M0.M0GrabProbe.CanBind(_animator) ||
            !System.Enum.TryParse(scenario, ignoreCase: true, out FuXuanPet.Core.M0.M0GrabProbe.Scenario mode) ||
            !System.Enum.IsDefined(typeof(FuXuanPet.Core.M0.M0GrabProbe.Scenario), mode))
            return false;

        if (mode == FuXuanPet.Core.M0.M0GrabProbe.Scenario.Mouse)
            return false;
        EndDesktopTravel();
        StartM0Grab(mode, null);
        return true;
    }

    private static readonly bool CaptureLiftExternally =
        System.Environment.GetEnvironmentVariable("FU_XUAN_M0_LIFT_EXTERNAL_CAPTURE") == "1";

    private void StartM0Grab(FuXuanPet.Core.M0.M0GrabProbe.Scenario mode, Vector3? mouseAnchor)
    {
        if (_desktopGrab)
        {
            Action<string> traceDesktopGrab = _ => { };
            if (_v1ReviewHold)
            {
                string path = System.IO.Path.Combine(DataPathConfig.DataRoot, "v1-grab.jsonl");
                traceDesktopGrab = row => System.IO.File.AppendAllText(path, row + System.Environment.NewLine);
            }
            _m0GrabProbe = new M0GrabProbe(_modelRoot.transform, _animator, mode,
                Time.realtimeSinceStartupAsDouble, traceDesktopGrab, mouseAnchor: mouseAnchor,
                mouseHeightLimit: landingProfile.maxMouseLift, mouseTiltLimit: landingProfile.maxMouseTilt);
            _m0GrabProbe.SnapshotCommitted += _desktopActions.Contact.Read;
            Debug.Log("[V1] desktop shoulder/collar grab engaged");
            StartCoroutine(RunM0GrabProbe());
            return;
        }

        string name = "m0-grab-" + mode.ToString().ToLowerInvariant() + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
        string directory = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures", name);
        System.IO.Directory.CreateDirectory(directory);
        string trace = System.IO.Path.Combine(directory, "trace.jsonl");
        _m0GrabProbe = new FuXuanPet.Core.M0.M0GrabProbe(_modelRoot.transform, _animator, mode,
            Time.realtimeSinceStartupAsDouble, line => System.IO.File.AppendAllText(trace, line + "\n"),
            line => System.IO.File.AppendAllText(System.IO.Path.Combine(directory, "pose.jsonl"), line + "\n"), mouseAnchor);
        if (_springBone != null)
        {
            string clothTrace = System.IO.Path.Combine(directory, "cloth.jsonl");
            _springBone.M0ClothMeasurement = line => System.IO.File.AppendAllText(clothTrace, line + "\n");
        }
        // Let the lift close-up be captured from the desktop without synchronous PNG readback.
        if (mode != FuXuanPet.Core.M0.M0GrabProbe.Scenario.Lift || !CaptureLiftExternally)
            StartSnapshotBurst(name, mode == FuXuanPet.Core.M0.M0GrabProbe.Scenario.Mouse ? 6f : 7.4f, 15);
        StartCoroutine(RunM0GrabProbe());
    }

    private System.Collections.IEnumerator RunM0GrabProbe()
    {
        Behaviour[] poseWriters = { _animator, _proceduralMotion, _lookAtController, _motionDirector };
        if (_springBone != null) _springBone.M0SkirtGuard = true;
        var prior = new bool[poseWriters.Length];
        for (int i = 0; i < poseWriters.Length; i++)
        {
            if (poseWriters[i] == null) continue;
            prior[i] = poseWriters[i].enabled;
            poseWriters[i].enabled = false;
        }

        try
        {
            // Keep the previous pose writers disabled until the last diagnostic frame.
            while (_m0GrabProbe != null)
                yield return null;
        }
        finally
        {
            if (_springBone != null)
            {
                _springBone.M0SkirtGuard = false;
                _springBone.M0ClothMeasurement = null;
            }
            for (int i = 0; i < poseWriters.Length; i++)
                if (poseWriters[i] != null) poseWriters[i].enabled = prior[i];
        }
    }

    internal bool StartM0AttentionProbe(bool interrupt)
    {
        if (!ChatManager.IsTestMode || !IsReady || _lookAtController == null ||
            _m0AttentionProbe != null || _m0GrabProbe != null)
            return false;

        EndDesktopTravel();
        string name = interrupt ? "m0-attention-interrupt" : "m0-attention-control";
        string directory = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures", name);
        if (System.IO.Directory.Exists(directory))
        {
            directory += "-" + System.Guid.NewGuid().ToString("N");
            name = System.IO.Path.GetFileName(directory);
        }
        System.IO.Directory.CreateDirectory(directory);
        string trace = System.IO.Path.Combine(directory, "trace.jsonl");
        var probe = new FuXuanPet.Core.M0.M0AttentionProbe(interrupt, Time.realtimeSinceStartupAsDouble,
            line => System.IO.File.AppendAllText(trace, line + "\n"));
        _m0AttentionProbe = probe;
        var stage = _modelRoot.AddComponent<FuXuanPet.Core.M0.M0GazeTurnView>();
        string spatialTrace = System.IO.Path.Combine(directory, "space.jsonl");
        if (stage.Initialize(_modelRoot.transform, _animator, _overlayCamera, _proceduralMotion.LocalCharacterForward,
            () => _m0AttentionProbe != null && _m0AttentionProbe.HasGaze, () => _overlayDrawRect.size,
            line => System.IO.File.AppendAllText(spatialTrace, line + "\n")))
            _m0GazeTurn = stage;
        else
            Destroy(stage);
        StartSnapshotBurst(name, 5.5f, 15);
        StartCoroutine(FinishM0AttentionProbe(probe));
        return true;
    }

    private System.Collections.IEnumerator FinishM0AttentionProbe(FuXuanPet.Core.M0.M0AttentionProbe probe)
    {
        while (!probe.Complete)
            yield return null;

        float stepDeadline = Time.realtimeSinceStartup + 1f;
        while (_m0GazeTurn != null && _m0GazeTurn.HasPendingStep && Time.realtimeSinceStartup < stepDeadline)
            yield return null;

        _m0AttentionProbe = null;
        if (_m0GazeTurn != null) Destroy(_m0GazeTurn);
        _m0GazeTurn = null;
        SetEyeTarget(null, null);
    }

    public void SetEyeTarget(float? targetX, float? targetY)
    {
        if (_m0AttentionProbe != null || _m0GrabProbe != null) return;
        if (_microLifeGaze || ScreenOwnsPose) return;
        _lookAtController?.SetGazeTarget(targetX, targetY);
        _expressionController?.SetEyeTarget(targetX, targetY);
    }

    public void OnDragPointer(Vector2 screenPosition, Vector2 delta)
    {
        _proceduralMotion?.ApplyDragDelta(delta);
    }

    public void OnPetUpdate(int petX, int petY, int petWidth, int petHeight,
                            int petVx, int petVy, bool onGround, bool isDragging, bool isPaused)
    {
        if (!IsReady) return;

        if (isPaused)
        {
            _proceduralMotion?.SetMotionKinematics(Vector2.zero, onGround, false);
            _proceduralMotion?.UpdateState(false, onGround, false, 0f);
            return;
        }
        if (isDragging)
        {
            _proceduralMotion?.SetMotionKinematics(new Vector2(petVx, petVy), false, true);
            _proceduralMotion?.UpdateState(false, false, true, 0f);
            return;
        }
        _proceduralMotion?.SetMotionKinematics(new Vector2(petVx, petVy), onGround, false);
        _proceduralMotion?.UpdateState(onGround && Mathf.Abs(petVx) > 0, onGround, false, 0f);
    }

    #endregion
}
