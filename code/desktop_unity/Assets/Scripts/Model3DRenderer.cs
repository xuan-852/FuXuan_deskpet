using System;
using System.Collections.Generic;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.Perception;
using UnityEngine;
using UnityEngine.Rendering;
using static FuXuan3DDefaults;

/// <summary>
/// 3D 符玄渲染器 — 暖调二次元赛璐璐官方模型渲染、贴底定位与表情/动作调度。
///
/// 渲染与透明窗设计：
/// - 独立使用 ModelLayer (Layer 30) 与局部 RenderTexture，从 Camera.main 剔除，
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
    private bool R32DailyActive => R32Daily.Enabled;

    private GameObject _modelRoot;
    private Animator _animator;
    private SkinnedMeshRenderer _meshRenderer;
    private FuXuanExpressionController _expressionController;
    private FuXuanProceduralMotion _proceduralMotion;
    private BodyPoseCommit _bodyPoseCommit;
    private CompanionBody _companionBody;
    internal string ResidentPhysics => _companionBody ? _companionBody.ResidentPhysics : "unbound";
    private MotionSynergyLayer _motionSynergy;
    private FuXuanLookAtController _lookAtController;
    private FuXuanMotionDirector _motionDirector;
    private bool _ownsImportedMovementLock;
    private FuXuanSpringBone _springBone;
    private Light _keyLight;

    // 局部叠加相机与 RT
    private Camera _overlayCamera;
    private RenderTexture _overlayRT;
    private RenderTexture _supersampledRT;
    private int _overlayTextureReadyFrame;
    private CommandBuffer _resolveOverlay;
    private Material _resolveMaterial;
    private int _overlayWidth;
    private int _overlayHeight;
    private Rect _overlayDrawRect;
    private Rect _inputBounds;
    private bool _overlayOwnerActive;
    private NativeLive2DOverlay _nativeOverlay;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private static long _g0Sequence, _g0CaptureSequence;
    private static readonly bool TraceG0 = Environment.GetEnvironmentVariable("FU_XUAN_TRACE_G0") == "1";
    private (int Frame, bool Seen, long Token, NativeLive2DOverlay Owner, int CameraId,
        RenderTexture Source, int Width, int Height, Matrix4x4 InverseViewProjection, Plane StageReferencePlane) _g0Capture;
    private G0StageObservation _g0Observation;
    private (NativeLive2DOverlay Owner, Camera Camera, RenderTexture Target) _g0ObservationSource;

    private void CaptureG0StageFrame(Camera camera)
    {
        if (camera == null || camera != _overlayCamera) return;

        int frame = Time.frameCount;
        if (_g0Capture.Seen && _g0Capture.Frame == frame)
        {
            _g0Capture.Token = 0;
            _nativeOverlay?.MarkG0RenderedSource(null, 0);
            return;
        }

        _g0Capture = default;
        _g0Capture.Frame = frame;
        _g0Capture.Seen = true;
        var source = _overlayRT;
        var renderTarget = _supersampledRT;
        // AfterEverything resolves the camera target into the RT read by the native overlay.
        if (!_overlayOwnerActive || _nativeOverlay == null || source == null || !source.IsCreated() ||
            renderTarget == null || camera.targetTexture != renderTarget || !renderTarget.IsCreated())
        {
            _nativeOverlay?.MarkG0RenderedSource(null, 0);
            return;
        }

        long token = System.Threading.Interlocked.Increment(ref _g0CaptureSequence);
        var inverseViewProjection = (camera.projectionMatrix * camera.worldToCameraMatrix).inverse;
        var stageReferencePlane = new Plane(Vector3.forward, isolatedWorldOrigin);
        _g0Capture = (frame, true, token, _nativeOverlay, camera.GetInstanceID(), source,
            source.width, source.height, inverseViewProjection, stageReferencePlane);
        _nativeOverlay.MarkG0RenderedSource(source, token);
    }

    private void ObserveG0StageLines(long token, DesktopRect window, DesktopRect region)
    {
        int frame = Time.frameCount;
        _g0ObservationSource = (_nativeOverlay, _overlayCamera, _overlayRT);
        var capture = _g0Capture;
        if (G0PresentationIdentity.Matches(capture.Token, token)) _g0Capture.Token = 0;

        G0Reason rejection = G0Reason.None;
        if (!_overlayOwnerActive || _nativeOverlay == null)
            rejection = G0Reason.NoOverlayOwner;
        else if (!G0PresentationIdentity.Matches(capture.Token, token) || !ReferenceEquals(capture.Owner, _nativeOverlay) ||
            _overlayCamera == null || capture.CameraId != _overlayCamera.GetInstanceID() ||
            capture.Source == null || !ReferenceEquals(capture.Source, _overlayRT) || !capture.Source.IsCreated() ||
            capture.Source.width != capture.Width || capture.Source.height != capture.Height)
            rejection = G0Reason.CaptureMismatch;
        else if (!window.Valid || window.Width != capture.Width || window.Height != capture.Height)
            rejection = G0Reason.InvalidPresentation;

        if (rejection != G0Reason.None)
        {
            _g0Observation = NewG0Unknown(frame, rejection);
            if (TraceG0) LogG0Presentation(token, _g0Observation);
            return;
        }

        var native = WindowsDesktopState.ReadG0NativeLines();
        var screen = native.MonitorBounds;
        var clip = G0PixelLine.Unknown(G0Reason.ClipUnconfirmed);
        if (screen.Valid && region.Valid)
        {
            int left = Math.Max(screen.Left, Math.Max(window.Left, region.Left));
            int right = Math.Min(screen.Right, Math.Min(window.Right, region.Right));
            int top = Math.Max(screen.Top, Math.Max(window.Top, region.Top));
            int bottom = Math.Min(screen.Bottom, Math.Min(window.Bottom, region.Bottom));
            if (left < right && top < bottom) clip = G0PixelLine.Horizontal(left, right, bottom);
        }

        var support = native.TaskbarTop.State == G0LineState.Absent
            ? G0PixelLine.Absent(native.TaskbarTop.Reason)
            : G0PixelLine.Unknown(native.TaskbarTop.State == G0LineState.Unknown
                ? native.TaskbarTop.Reason : G0Reason.OcclusionUnconfirmed);
        _g0Observation = new G0StageObservation(System.Threading.Interlocked.Increment(ref _g0Sequence),
            System.Diagnostics.Stopwatch.GetTimestamp(), frame, capture.Frame, capture.CameraId, native, clip, support,
            token, capture.Source.GetInstanceID(), window, region, capture.InverseViewProjection, capture.StageReferencePlane);
        if (TraceG0) LogG0Presentation(token, _g0Observation);
    }

    private static void LogG0Presentation(long token, G0StageObservation observation)
    {
        static string Line(G0PixelLine pixel, G0WorldLine world)
        {
            static string PixelPoint(Vector2Int? point) => point.HasValue
                ? FormattableString.Invariant($"({point.Value.x},{point.Value.y})") : "-";
            static string WorldPoint(Vector3? point) => point.HasValue
                ? FormattableString.Invariant($"({point.Value.x:R},{point.Value.y:R},{point.Value.z:R})") : "-";
            return $"2D={pixel.State}/{pixel.Reason}:{PixelPoint(pixel.Left)}..{PixelPoint(pixel.Right)} " +
                $"3D={world.State}/{world.Reason}:{WorldPoint(world.Left)}..{WorldPoint(world.Right)}";
        }

        Debug.Log(FormattableString.Invariant($"[G0] token={token} acceptedToken={observation.PresentationToken} stopwatchTicks={observation.StopwatchTicks} frame={observation.ObservationFrame} captureFrame={observation.CaptureFrame} camera={observation.CameraInstanceId} rt={observation.PresentedTextureInstanceId} planeSource=\"{observation.StageReferencePlaneSource ?? "unavailable"}\" support={observation.EffectiveSupport.State}/{observation.EffectiveSupport.Reason} occlusion={observation.Native.Occlusion} ground[{Line(observation.Native.ScreenBottom, observation.GroundWorld)}] seat[{Line(observation.Native.TaskbarTop, observation.SeatWorld)}] clip[{Line(observation.ClipBottom, observation.ClipWorld)}]"));
    }

    public G0StageObservation GetG0StageObservation()
    {
        int frame = Time.frameCount;
        if (!_overlayOwnerActive || _nativeOverlay == null)
            return NewG0Unknown(frame, G0Reason.NoOverlayOwner, published: false);

        if (_g0Observation.Sequence != 0 && _g0Observation.ObservationFrame == frame &&
            ReferenceEquals(_g0ObservationSource.Owner, _nativeOverlay) &&
            _g0ObservationSource.Camera == _overlayCamera && _g0ObservationSource.Target == _overlayRT &&
            (!_g0Observation.CaptureFrame.HasValue ||
                (_overlayCamera != null && _overlayRT != null && _overlayRT.IsCreated())))
            return _g0Observation;

        return NewG0Unknown(frame, G0Reason.NoCurrentPresentation, published: false);
    }

    private static G0StageObservation NewG0Unknown(int frame, G0Reason reason, bool published = true) =>
        new G0StageObservation(published ? System.Threading.Interlocked.Increment(ref _g0Sequence) : 0,
            published ? System.Diagnostics.Stopwatch.GetTimestamp() : 0, frame, null, null, G0NativeLines.Unknown(reason),
            G0PixelLine.Unknown(reason), G0PixelLine.Unknown(reason));

#endif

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

    protected void Start()
    {
        EnsureInitialized();
    }

    public virtual bool EnsureInitialized()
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
        cam.cullingMask &= ~(1 << ModelLayer);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
    }

    private void EnsureAnimeKeyLight()
    {
        // 3D 模型独占 Layer 30，避免受场景原有强俯射平行光干扰（把白袜和白裙压成暗灰）
        int modelMask = 1 << ModelLayer;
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

    private GameObject ResolveModelPrefab()
    {
#if UNITY_EDITOR || FX_DAILY
        var trial = TrialPrefab47();
        if (trial) return trial;
#endif
        if (modelPrefab == null)
            modelPrefab = Resources.Load<GameObject>(OfficialPrefabResourceName);

#if UNITY_EDITOR
        if (modelPrefab == null)
            modelPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(OfficialPrefabEditorPath);
#endif
        return modelPrefab;
    }

    private void TryLoadModel()
    {
        var source = ResolveModelPrefab();
        if (source == null)
        {
            Debug.LogWarning("[Model3DRenderer] 未找到官方 3D 符玄 Prefab，将允许回退 Live2D");
            return;
        }

        _modelRoot = Instantiate(source);
        _modelRoot.name = source == modelPrefab ? "FuXuan_3D_Instance" : source.name;
        _modelRoot.transform.position = isolatedWorldOrigin;
        _modelRoot.transform.localScale = Vector3.one;
        SetLayerRecursively(_modelRoot, ModelLayer);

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

#if UNITY_EDITOR || FX_DAILY
        BindTrial47();
#endif
        _companionBody = CompanionBody.Bind(_modelRoot, _animator, _characterAdaptation);
        _bodyPoseCommit = _companionBody.Commit;
        _proceduralMotion = _companionBody.Motion;

        // 根据校准到的本地前向量计算面向屏幕相机(-Z)所需 Yaw 角
        Vector3 localFwd = _proceduralMotion.LocalCharacterForward;
        _frontFacingYaw = Mathf.Atan2(-localFwd.x, -localFwd.z) * Mathf.Rad2Deg;
        _smoothYaw = _frontFacingYaw;
        _modelRoot.transform.rotation = Quaternion.Euler(0f, _smoothYaw, 0f);
        if (ChatManager.IsTestMode && FuXuanPet.Core.M0.M0GrabProbe.CanBind(_animator))
            _m12RestFeet = FuXuanPet.Core.M1.M1LocomotionDemo.CaptureRestFeet(_modelRoot.transform, _animator);

        _expressionController = FxAvatar.Add<FuXuanExpressionController>(_modelRoot);
        _expressionController.Initialize(_modelRoot);

            _lookAtController = FxAvatar.Add<FuXuanLookAtController>(_modelRoot);
            _lookAtController.Initialize(_modelRoot, _proceduralMotion);
#if UNITY_EDITOR || FX_DAILY
            if (_avatar47Slots != null) BindTrialGaze47();
#endif
            _bodyPoseCommit?.RegisterLayer(_lookAtController, FxPose.Role.Gaze);
        _expressionController.SetExternalLookAtActive(true);
        EnsureDialogue();
        var microProfile = microLifeProfile != null ? microLifeProfile :
            Resources.Load<MicroLifeProfile>("M1/MicroLifeProfile");
        var rigProfile = characterRigProfile != null ? characterRigProfile :
            Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        if (microProfile != null && rigProfile != null)
        {
            _microLife = FxAvatar.Add<MicroLifeLayer>(_modelRoot);
            _microLife.Initialize(microProfile, rigProfile, _animator, _meshRenderer,
                _expressionController, _lookAtController, localFwd, _proceduralMotion.LocalCharacterUp);
            _bodyPoseCommit?.RegisterLayer(_microLife, FxPose.Role.MicroLife);
        }

        _motionDirector = FxAvatar.Add<FuXuanMotionDirector>(_modelRoot);
        _motionDirector.Initialize(_modelRoot, _animator, _expressionController);
        _proceduralMotion.SetMotionDirector(_motionDirector);

        bool resident = CompanionBody.ResidentRequested;
        _springBone = _companionBody.InstallPhysics(resident);
        if (resident) _companionBody.EnableResidentPhysics();
        Debug.Log("[CompanionBody] desktop " + ResidentPhysics);

        InitializeStage();
        InitializeDesktopActions();
        if (_bodyPoseCommit != null)
        {
            _motion = FxAvatar.Create(_bodyPoseCommit, _proceduralMotion, _brain,
                _proceduralMotion.LocalCharacterForward, _frontFacingYaw, _lookAtController);
            _motion.BindDesktopChunks(_desktopActions);
            _motionSynergy = FxAvatar.Add<MotionSynergyLayer>(_modelRoot);
            _motionSynergy.Initialize(_modelRoot.transform, _proceduralMotion.LocalCharacterForward, _motion, _lookBackBenchmark);
            _bodyPoseCommit.RegisterLayer(_motionSynergy, FxPose.Role.Synergy);
            InitializeL2Realtime();
#if UNITY_EDITOR || FX_DAILY
            BindR32Acting();
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            StartR32Review();
#endif
            InitializeResidentRuntime();
#endif
        }
        _loaded = true;
        ApplyVisualProfile(FuXuanVisualProfile.LoadOrDefault(out bool loadedProfile, out _), rebuildRt: false);
        Debug.Log(
            $"[Model3DRenderer] {(source == modelPrefab ? "官方 3D 符玄" : source.name)}就绪 | height={_modelHeightMeters:F2}m | frontYaw={_frontFacingYaw:F1}° | " +
            $"mats={_runtimeMaterials.Count} | msaa={GetEffectiveMsaaSamples()}x | profileDisk={loadedProfile} | " +
            $"customClips={_motionDirector.CustomClipCount} | " +
            $"physSpec={_springBone.HasOfficialPhysicsSpec} " +
            $"cols={_springBone.ColliderCount} dyn={_springBone.DynamicNodeCount} xlinks={_springBone.CrossLinkCount}"
        );
#if UNITY_EDITOR || FX_DAILY
        StartSoulProbeIfRequested();
        StartSoulBridgeIfConfigured();
#endif
    }

    private void SetupOverlayRendering()
    {
        if (_modelRoot == null) return;

        float scale = GetRTScale();
        var camGo = new GameObject("FuXuan3D_OverlayCamera");
        camGo.transform.SetParent(transform, false);
        _overlayCamera = camGo.AddComponent<Camera>();
        _overlayCamera.cullingMask = 1 << ModelLayer;
        _overlayCamera.clearFlags = CameraClearFlags.SolidColor;
        _overlayCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        _overlayCamera.orthographic = false;
        _overlayCamera.fieldOfView = _visualProfile != null ? _visualProfile.cameraFov : TelephotoFovDeg;
        _overlayCamera.allowMSAA = true;
        _overlayCamera.nearClipPlane = 0.2f;
        _overlayCamera.farClipPlane = 40f;
        _overlayCamera.allowHDR = false;
        _overlayCamera.allowMSAA = false;
        _overlayCamera.enabled = _overlayOwnerActive;
        _resolveOverlay = new CommandBuffer { name = "Resolve FuXuan 3D overlay" };
        _overlayCamera.AddCommandBuffer(CameraEvent.AfterEverything, _resolveOverlay);
        RebuildOverlayRT(QuantizeSize(Mathf.CeilToInt(OverlayMinWidthPx * scale)),
            QuantizeSize(Mathf.CeilToInt(OverlayMinHeightPx * scale)));

#if !UNITY_EDITOR
        _nativeOverlay = gameObject.GetComponent<NativeLive2DOverlay>();
        if (_nativeOverlay == null)
            _nativeOverlay = FxAvatar.Add<NativeLive2DOverlay>(gameObject);
        if (Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT") == "1")
            _nativeOverlay.enabled = false;
#if UNITY_STANDALONE_WIN
        Camera.onPostRender += CaptureG0StageFrame;
        _nativeOverlay.G0SurfacePresented += ObserveG0StageLines;
#endif
#endif
    }

    public virtual void SetOverlayActive(bool active)
    {
        if (_overlayOwnerActive != active)
        {
            _hasScreenAnchor = false;
            _clothStageMotion = null;
        }
        _overlayOwnerActive = active;
        if (!active)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            _g0Capture = default;
            _g0Observation = default;
            _g0ObservationSource = default;
            _nativeOverlay?.MarkG0RenderedSource(null, 0);
#endif
            HideDialogue();
            EndDesktopTravel();
            if (_desktopGrab)
            {
                EndDesktopGrab();
                if (_pet != null) _pet.isDragging = false;
            }
            ResetStage();
#if !UNITY_EDITOR
            _nativeOverlay?.ClearDesktopClip();
#endif
            DeactivateScreenRegion();
            StopDesktopPerception();
            StopCompanionAutonomy();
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
                _nativeOverlay = gameObject.GetComponent<NativeLive2DOverlay>() ?? FxAvatar.Add<NativeLive2DOverlay>(gameObject);
            _nativeOverlay.SetSource(_overlayRT, _overlayDrawRect, premultipliedAlpha: true);
        }
#endif
    }

    public virtual void SetAlpha(float alpha)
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

    [SerializeField] private FuXuanPet.Core.M1.LocomotionProfile locomotionProfile;
    private FuXuanPet.Core.M1.M1LocomotionDemo _m12Locomotion;
    private Pose[] _m12RestFeet;
    private bool _m12PriorProcedural;
    private Color _m12PriorCameraColor;

    [Header("M1 micro-life")]
    [SerializeField] private MicroLifeProfile microLifeProfile;
    [SerializeField] private CharacterRigProfile characterRigProfile;
    private MicroLifeLayer _microLife;
    private bool _microLifeInspection;
    private bool _microLifeGaze;
    private Color _microLifePriorBackground;
    private bool _microLifePriorAutonomousIdle;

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
            IsL2RealtimeDrivingBody ||
            (_m12Locomotion != null && !_m12Locomotion.Finished) ||
            (_proceduralMotion != null && _proceduralMotion.enabled && _proceduralMotion.HasMicroLifeBodyMotion);
        MicroLifeOccupancy occupancy = MicroLifeOccupancy.Free;
#if UNITY_EDITOR || FX_DAILY
        if (M17Active) bodyBusy = true;
        if (M17Walking) vigorous = true;
#endif
        if (interacting || ScreenOwnsPose || DialogueOwnsAttention) occupancy |= MicroLifeOccupancy.Gaze;
        if (bodyBusy || ScreenOwnsPose) occupancy |= MicroLifeOccupancy.Body;
        if (vigorous) occupancy |= MicroLifeOccupancy.Vigorous;
        _microLife.SetOccupancy(occupancy);
    }

    private bool _lifeDisplayPaused;

    private void FixedUpdate()
    {
        if (SystemTrayManager.LifeHidden || _lifeDisplayPaused) return;
        StepDesktopActions();
        _m12Locomotion?.AdvanceFixed(Time.fixedDeltaTime);
    }

    private void Update()
    {
#if UNITY_EDITOR || FX_DAILY
        if (SystemTrayManager.LifeHidden)
        {
            if (!_lifeDisplayPaused)
            {
                // No observations, inferred steps or offstage performance
                // while hidden. The independent wall clock still runs.
                ReportHiddenStartup50();
                _lifeDisplayPaused = true;
                CancelM18();
                _life?.Pause(true);
                if (_overlayCamera != null) _overlayCamera.enabled = false;
            }
            return;
        }
        if (_lifeDisplayPaused)
        {
            _lifeDisplayPaused = false;
            _m17NextSense = 0;
            _lifeArrival = Time.realtimeSinceStartup;
            if (_overlayCamera != null) _overlayCamera.enabled = _overlayOwnerActive;
        }
#endif
        PollScreenPerception();
        AdvanceDialogue();
        UpdateCompanionAutonomy();
        PrepareMicroLifeFrame();
        _m1LandingBridge?.UpdatePose(Time.deltaTime);
        PresentDesktopActions();
        if (_m12Locomotion != null)
        {
            float remainder = Mathf.Clamp((float)(Time.timeAsDouble - Time.fixedTimeAsDouble), 0f, Time.fixedDeltaTime);
            _m12Locomotion.SetPresentationTime(remainder, Time.realtimeSinceStartupAsDouble);
        }
        UpdateDiagnosticPose();
    }

    private void LateUpdate()
    {
        if (!_loaded || _modelRoot == null || !_overlayOwnerActive || SystemTrayManager.LifeHidden) return;

        if (overrideShaderTuning)
            ApplyRuntimeColorTuning();

        UpdateImportedMovementLock();
        UpdateWorldPoseAndFraming();
        TickTrinityVisuals();
        RenderDialogueBubble();
    }

    private void UpdateWorldPoseAndFraming()
    {
        if (_pet == null || _overlayCamera == null) return;

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        float userScale = Mathf.Max(0.25f, modelScale) * (_microLifeInspection ? 1.18f : 1f);
        float targetHeightPx = BasePixelHeight * userScale;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        PlaceR32OnFirstFrame(targetHeightPx);
#endif
        float pixelsPerMeter = targetHeightPx / Mathf.Max(0.5f, _modelHeightMeters);

        // 显式表演/舞蹈期间锁定 DesktopPet 巡逻移动，防止中途被随机走路打断；表演结束自动归还移动权
        UpdateImportedMovementLock();

        // 平滑转身：表演/待机正对相机，行走时采用优雅 3/4 侧身朝向
        bool isWalking = RuleTravel ||
            (!_ownsImportedMovementLock && _pet.onGround && !_pet.isDragging && Mathf.Abs(_pet.petVx) > 0);
#if UNITY_EDITOR || FX_DAILY
        if (M17Active) isWalking = M17Walking;
#endif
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
        if (RuleTravel) _smoothYaw = _modelRoot.transform.eulerAngles.y;
        else if (!_brainActive && !_desktopGrab) _smoothYaw = Mathf.LerpAngle(_smoothYaw, targetYaw, dt * 8f);
        float yawRateTilt = Mathf.Clamp(Mathf.DeltaAngle(prevYaw, _smoothYaw) * 0.45f, -10f, 10f);

        _proceduralMotion?.UpdateState(isWalking, _pet.onGround, _pet.isDragging, yawRateTilt);
        if (!_brainActive || _pet.isDragging || !_pet.onGround || _desktopGrab ||
            !(_clothStageMotion?.Matches(StageCenter) ?? false))
            _clothStageMotion = null;
        if (_springBone != null) _springBone.IsWalking = _clothStageMotion?.Walking ?? isWalking;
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
                finished = false;
                _motion.PresentGrab(FixedFrameRemainder());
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
            if (finished) FinishPresentedGrab(pixelsPerMeter);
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
        else if (_brainActive || IsL2RealtimeDrivingBody)
        {
            _modelRoot.transform.SetPositionAndRotation(isolatedWorldOrigin + Vector3.up * _motion.GroundOffset,
                Quaternion.Euler(0f, _smoothYaw, 0f));
        }
        else if (!m12Active && !OwnsDesktopTravel)
        {
            _modelRoot.transform.position = isolatedWorldOrigin + worldRootXZ + Vector3.up * bounceM;
            _modelRoot.transform.rotation = Quaternion.Euler(0f, _smoothYaw, 0f);
        }
        UpdateL2Realtime(isWalking);
        _modelRoot.transform.localScale = Vector3.one;

        // 局部叠加相机尺寸：舞蹈/动作期间适当放宽左右边距，防止宽展挥手、踢腿与长飘带被 RT 裁切
        float danceFullFootWeight = (_motionDirector != null && _motionDirector.NeedsGroundAnchor)
            ? Mathf.Clamp01(_motionDirector.ExternalMotionWeight)
            : 0f;
        float calfSinkPx = targetHeightPx * CalfSinkRatio * (1f - danceFullFootWeight);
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
        float widthFactor = (m12Active || _microLifeInspection) ? 2.55f : (grabProbeActive || m1LandingActive || _m0GazeTurn != null || _perchProbeFraming ? 1.6f :
            ((_motionDirector != null && _motionDirector.IsPlayingAction) ? 1.48f : 0.96f));
        float cropWidthPx = Mathf.Max(OverlayMinWidthPx, targetHeightPx * widthFactor + OverlayPaddingPx * 2f);
        float cropHeightBasis = (m12Active || _microLifeInspection) ? visibleBodyHeightPx : targetHeightPx;
        float cropHeightPx = Mathf.Max(OverlayMinHeightPx, cropHeightBasis + FootBottomMarginPx + OverlayPaddingPx + 28f);
#if UNITY_EDITOR || FX_DAILY
        // Reserve a side stage for projected geometry without changing the input
        // region or moving the figure when the subject changes.
        bool projection = _reader?.Projects == true || _ink40 != null || (_ink41 != null && (_stage46 != null || _dailyInk46 == null));
        if (projection)
        {
            cropWidthPx = Mathf.Max(cropWidthPx, targetHeightPx * 2.32f);
            // Leave space for the observer on the far side, even on a short rig.
            if (_study41?.Bilateral == true) cropWidthPx = Mathf.Max(cropWidthPx, 3.52f * pixelsPerMeter);
            cropHeightPx = Mathf.Max(cropHeightPx, targetHeightPx * 1.47f);
        }
#endif

        float rtScale = GetRTScale();
        int texW = QuantizeSize(Mathf.CeilToInt(cropWidthPx * rtScale));
        int texH = QuantizeSize(Mathf.CeilToInt(cropHeightPx * rtScale));
        if (!(_pet.isDragging && _overlayRT != null) &&
            (_overlayWidth != texW || _overlayHeight != texH))
        {
            if (Mathf.Abs(texW - _overlayWidth) > OverlaySizeQuantum ||
                Mathf.Abs(texH - _overlayHeight) > OverlaySizeQuantum)
                RebuildOverlayRT(texW, texH);
        }

        float footScreenX = RuleTravel
            ? DesktopTravelScreenX(_desktopActions.Travel.DesktopVisualX(FixedFrameRemainder()))
            : _pet.petX + _pet.petWidth * 0.5f;
        // Only stage displacement drives inertia. Lean, inspection framing and
        // vertical layout offsets below are visual corrections.
        var stageAnchor = new Vector2(footScreenX, -(_pet.petY + _pet.petHeight));
        if (_brainActive && _stageSide != StageSide.Inside && _boundaryLean != null)
        {
            // Project the lean inward without moving the stage center across its boundary.
            float exposure = Mathf.Abs(_boundaryLean.Angle) / Mathf.Max(1f, BoundaryProfile.maxSpineLean);
            footScreenX += (_stageSide == StageSide.Left ? 1f : -1f) * targetHeightPx * .16f * exposure;
        }
        float footScreenY = _pet.petY + _pet.petHeight + verticalOffset;
#if UNITY_EDITOR || FX_DAILY
        if (_reader != null && !_pet.isDragging)
            _reader.Place(ref footScreenX, ref footScreenY, targetHeightPx);
#endif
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
        UpdateSpringBoneScreenMotion(stageAnchor, pixelsPerMeter, dt);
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
#if UNITY_EDITOR || FX_DAILY
        if (projection)
            drawX = Mathf.Clamp((_stage46?.RootX ?? (_study41 != null && _trial38 != null ? _trial38.RootX : footScreenX)) - actualCropW * FxExhibit49.CropAnchor(_study41?.Side ?? 1),
                0, Mathf.Max(0, Screen.width-actualCropW));
#endif
        float footBottomMargin = fullBodyInspection ? targetHeightPx * 0.15f : FootBottomMarginPx;
        float desiredFootY = footScreenY;
        float seatProjection = !_perchProbeFraming ? (_motion?.SeatProjection ?? 0) : 0;
        desiredFootY += seatProjection * pixelsPerMeter;
        if (m12Active || _microLifeInspection)
            desiredFootY += Mathf.Max(0f, Screen.height - _pet.GetGroundFloor()) + calfSinkPx;
        float idealDrawY = desiredFootY - actualCropH + footBottomMargin;
        float drawY = Mathf.Clamp(idealDrawY, 0f, Mathf.Max(0f, Screen.height - actualCropH));
        _overlayDrawRect = new Rect(drawX, drawY, actualCropW, actualCropH);

        float projectedFootY = drawY + actualCropH - footBottomMargin;
        if ((m12Active || seatProjection > 0) && idealDrawY >= 0f && desiredFootY >= Screen.height)
            projectedFootY = desiredFootY;
        float inputTop = Mathf.Max(0f, projectedFootY - targetHeightPx);
        float inputBottom = Mathf.Min(projectedFootY, Screen.height);
        float inputWidth = targetHeightPx * 0.5f;
        _inputBounds = new Rect(footScreenX - inputWidth * 0.5f, inputTop,
            inputWidth, Mathf.Max(0f, inputBottom - inputTop));

        float visibleWorldH = actualCropH / pixelsPerMeter;
        float activeFov = _overlayCamera != null ? _overlayCamera.fieldOfView : TelephotoFovDeg;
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
#if FX_DAILY
        _reader?.Tick(dt);
        TickStarArray(dt);
#endif
        if (_nativeOverlay != null && BoundaryProfile != null)
            _nativeOverlay.SetDesktopClip(StageSpace.Left, StageSpace.Right);
#if FX_DAILY && UNITY_STANDALONE_WIN
        if (PresentCourtyard(footScreenX, projectedFootY, targetHeightPx)) return;
        if (_r32Probing) ProbeR32Review(footScreenX, projectedFootY, targetHeightPx, seatProjection);
#endif
        // Native readback precedes camera rendering. Leave the last layered
        // image on screen until the replacement texture holds a rendered frame.
        if (Time.frameCount >= _overlayTextureReadyFrame)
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
        _springBone.TransfersSeatSupport = _motion?.SeatSupport == true && _motion.PosturePhase != PerchPhase.Loop;
        // The seated character hangs past the rail. Projected fabric can drape below its standing ground plane.
        _springBone.GroundHeight = isolatedWorldOrigin.y - (_motion?.SeatProjection ?? 0f);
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
        Vector2 measuredVelocity = ClothStageMotion.Measure(delta, dt, _clothStageMotion);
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

    private CharacterRigAdaptation _characterAdaptation;
    private ExternalModelLoadResult _lastExternalModelProbe;

    internal CharacterRigAdaptation CurrentAdaptation => _characterAdaptation;
    internal ExternalModelLoadResult LastExternalModelProbe => _lastExternalModelProbe;

    internal void ApplyCharacterAdaptation(CharacterPackEntry entry, int characterEpoch)
    {
        CharacterPackEntry effective = entry ?? CharacterPackLoader.Shared?.ActiveEntry ?? CharacterPackLoader.CreateBuiltinFuXuanEntry();
        CharacterRigAdaptation adapt = CharacterRigAdaptation.FromEntry(effective);
        _characterAdaptation = adapt;
        if (_companionBody) _companionBody.ApplyAdaptation(adapt);
        _lastExternalModelProbe = new ExternalCharacterModelRegistry().ResolveModel(effective);

        FuXuanVisualProfile profile = _visualProfile != null
            ? JsonUtility.FromJson<FuXuanVisualProfile>(JsonUtility.ToJson(_visualProfile))
            : FuXuanVisualProfile.LoadOrDefault(out _, out _);
        if (profile != null)
        {
            profile.modelScale = adapt.ModelScale;
            profile.verticalOffset = adapt.VerticalOffset;
            profile.cameraFov = adapt.CameraFov;
            profile.msaaLevel = adapt.MsaaLevel;
            profile.outlineWidthScale = adapt.OutlineWidthScale;
            profile.cameraLightBlend = adapt.CameraLightBlend;
            if (adapt.HeadScale != null && adapt.HeadScale.Length == 3)
            {
                profile.headScaleX = adapt.HeadScale[0];
                profile.headScaleY = adapt.HeadScale[1];
                profile.headScaleZ = adapt.HeadScale[2];
            }
            profile.legHeightScale = adapt.LegHeightScale;
            ApplyVisualProfile(profile, rebuildRt: IsReady);
        }

        ApplyBridgeInterruption("character_switch");
        Debug.Log($"[Model3DRenderer] 已应用角色适配 {adapt.PackId} (epoch={characterEpoch}, height={adapt.HeightMeters:F2}m, probe={_lastExternalModelProbe?.Status})");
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

    public virtual void PlayExpression(string expressionName, float duration = 4.5f)
    {
        if (!IsReady) return;
        _expressionController?.PlayExpression(expressionName, duration);
    }

    public virtual void PulseSpeaking(float duration = 1.2f)
    {
        if (!IsReady) return;
        _expressionController?.PulseSpeaking(duration);
    }

    public virtual void SpeakText(string text, float durationOverride = -1f)
    {
        if (!IsReady) return;
#if UNITY_EDITOR || FX_DAILY
        if (SoulBridgeEnabled) NotifySoulUtterance(text);
#endif
        _expressionController?.SpeakText(text, durationOverride);
    }

    public virtual bool PlayAction(string actionName, float durationOverride = -1f)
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

    public virtual void StopAction(bool immediate = false)
    {
        _motionDirector?.StopAction(immediate);
        UpdateImportedMovementLock();
    }

    private void UpdateImportedMovementLock()
    {
        if (_pet == null) return;
        bool needsLock = _overlayOwnerActive && !_pet.isDragging
            && ((DialogueOwnsAttention && _brain == null && _stageReturnSide == StageSide.Inside && !StageReturnInProgress) ||
                (_motionDirector != null && _motionDirector.NeedsGroundAnchor));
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

    public virtual void OnPerformanceTierChanged(PerformanceTier tier)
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
        _overlayTextureReadyFrame = Time.frameCount + 1;

        // 4x 硬件 MSAA + 2x 超采样（等效 16x 覆盖），经预乘安全 Resolve Shader 缩回桌面像素，彻底消除发饰/描边锯齿且零黑边
        int msaaSamples = GetEffectiveMsaaSamples();
        _supersampledRT = new RenderTexture(_overlayWidth * SupersampleScale,
            _overlayHeight * SupersampleScale, 24, RenderTextureFormat.ARGB32)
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
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (CourtyardRequested && (_court == null || _court.Open) && !_courtFailed)
            return Mathf.Clamp(CourtyardProjection.Width(Screen.width,Screen.height)*9f/16 *
                CourtyardProjection.Body / Mathf.Max(1,BasePixelHeight*modelScale),1f,1.55f);
#endif
        var pm = _pet != null ? _pet.GetPerformanceMonitor() : null;
        return pm != null ? Mathf.Clamp(pm.rtResolutionScale, 0.5f, 1.0f) : 1.0f;
    }

    private static int QuantizeSize(int value)
    {
        int safe = Mathf.Max(OverlaySizeQuantum, value);
        return ((safe + OverlaySizeQuantum - 1) / OverlaySizeQuantum) * OverlaySizeQuantum;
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

    protected void OnDestroy()
    {
        StopSoulRecording();
#if UNITY_EDITOR || FX_DAILY
        DisposeSoulBridge();
#endif
        DisposeTrinityVisuals();
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        EndR32Gait();
        CloseCourtyard();
#endif
#if UNITY_EDITOR || FX_DAILY
        _reader?.DisposeProjection();
        DisposeStarArray();
        EndM17(null, quitting: true);
        DisposeResidentRuntime();
#endif
        HideDialogue();
        RevokeScreenRegion();
        StopDesktopPerception();
        StopCompanionAutonomy();
        FinishM12Locomotion();
        FinishM1LandingProbe();
        EndDesktopTravel();
        CancelNeuralLoad();
        _neuralSource?.Dispose();
        if (_desktopGrab) EndDesktopGrab();
        DisposeL2Realtime();
        _motion?.Dispose();
        _desktopActions?.Dispose();
        _m0GrabProbe?.Dispose();
        _m0GrabProbe = null;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        Camera.onPostRender -= CaptureG0StageFrame;
        if (_nativeOverlay != null) _nativeOverlay.G0SurfacePresented -= ObserveG0StageLines;
#endif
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

    public virtual void ShowDragPose()
    {
        InterruptDialogue("grab took control");
        StopAction();
        _proceduralMotion?.UpdateState(false, false, true, 0f);
        _expressionController?.PlayExpression("surprise", 1.8f);
    }

    public virtual void ShowClickPose(Vector2 screenPos)
    {
        _proceduralMotion?.TriggerClick();
        _expressionController?.PlayExpression("smile", 2.8f);
    }

    public virtual void ShowLandPose()
    {
        _proceduralMotion?.TriggerLand();
        _springBone?.AddExternalImpulse(Vector3.down * 0.18f);
    }

    public virtual void ShowWalkPose()
    {
        _proceduralMotion?.UpdateState(true, true, false, 0f);
    }

    public virtual void ShowStopPose(float lockSeconds)
    {
        _proceduralMotion?.UpdateState(false, true, false, 0f);
    }

    public virtual void ShowWallHitPose(int direction)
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

        float radius = (landingProfile != null ? landingProfile.grabRadiusOfHeight : .105f) * BasePixelHeight * modelScale;
        float nearest = radius * radius;
        bool found = false;
        foreach (Vector3 anchor in M0MouseAnchors())
        {
            float distance = (M0AnchorScreenPoint(anchor) - start).sqrMagnitude;
            if (distance > nearest) continue;
            nearest = distance;
            localAnchor = _modelRoot.transform.InverseTransformPoint(anchor);
            found = true;
        }
        return found;
    }

    internal bool TryStartM0MouseGrab(Vector2 start, Vector3 localAnchor)
    {
        if (!UsesM0MouseGrab || !IsReady || _m0GrabProbe != null || _m0AttentionProbe != null)
            return false;

        if (!_pet.onGround && !LegacyMouseProbe) return false;
        EndCompanionRelocation();
        EndDesktopTravel();

        _m0MouseStart = start;
        _m0PixelsPerMeter = BasePixelHeight * Mathf.Max(0.25f, modelScale) / Mathf.Max(0.5f, _modelHeightMeters);
        _m0ReportedRefusal = false;
        _pet.isDragging = true;
        InterruptDialogue("grab took control");
        Vector3 anchor = _modelRoot.transform.TransformPoint(localAnchor);
        if (_desktopActions != null && _motion != null && !LegacyMouseProbe)
            StartDesktopGrab(anchor);
        else StartM0Grab(FuXuanPet.Core.M0.M0GrabProbe.Scenario.Mouse, anchor);
        return true;
    }

    internal void MoveM0MouseGrab(Vector2 screen)
    {
        Vector2 delta = (screen - _m0MouseStart) / Mathf.Max(1f, _m0PixelsPerMeter);
        _m0GrabProbe?.MoveMouse(new Vector3(delta.x, -delta.y, 0f));
    }

    internal void ReleaseM0MouseGrab() => _m0GrabProbe?.ReleaseMouse();

    private static readonly bool CaptureLiftExternally =
        System.Environment.GetEnvironmentVariable("FU_XUAN_M0_LIFT_EXTERNAL_CAPTURE") == "1";

    private void StartDesktopGrab(Vector3 anchor)
    {
        Action<string> trace = _ => { };
        if (_v1ReviewHold)
        {
            string path = System.IO.Path.Combine(DataPathConfig.DataRoot, "v1-grab.jsonl");
            trace = row => System.IO.File.AppendAllText(path, row + System.Environment.NewLine);
        }
        _m0GrabProbe = _motion.BeginGrab(anchor, Time.realtimeSinceStartupAsDouble, trace,
            landingProfile.maxMouseLift, landingProfile.maxMouseTilt);
        Debug.Log("[V1] desktop shoulder/collar grab engaged");
        StartCoroutine(RunM0GrabProbe());
    }

    private void StartM0Grab(FuXuanPet.Core.M0.M0GrabProbe.Scenario mode, Vector3? mouseAnchor)
    {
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
                if (poseWriters[i] != null && (poseWriters[i] != _proceduralMotion || !_brainActive))
                    poseWriters[i].enabled = prior[i];
        }
    }

    public virtual void SetEyeTarget(float? targetX, float? targetY)
    {
        if (_m0AttentionProbe != null || _m0GrabProbe != null) return;
        if (_microLifeGaze || ScreenOwnsPose) return;
        _motion?.SetPointerGaze(targetX, targetY);
        _expressionController?.SetEyeTarget(targetX, targetY);
    }

    public void OnDragPointer(Vector2 screenPosition, Vector2 delta)
    {
        _proceduralMotion?.ApplyDragDelta(delta);
    }

    public virtual void OnPetUpdate(int petX, int petY, int petWidth, int petHeight,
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
