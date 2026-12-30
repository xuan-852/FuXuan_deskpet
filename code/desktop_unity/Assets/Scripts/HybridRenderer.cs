using UnityEngine;

/// <summary>
/// 混合渲染管理器 — 协调 3D 赛璐璐主线（Model3DRenderer）与 2D（Live2DRenderer）切换。
///
/// 当前策略：
/// - 若官方 3D 符玄 Prefab 就位，默认启用 Model3DRenderer 作为主渲染（按键盘 1/2 可随时切换 Live2D / 3D）；
/// - 若 3D 资源缺失，自动平滑降级到 Live2DRenderer，保证跨环境不报错；
/// - 统一向 ChatManager / VisualHeartbeat / RightPanel 提供 PlayExpression / CaptureModelSnapshot 接口。
/// </summary>
[RequireComponent(typeof(DesktopPet))]
public class HybridRenderer : MonoBehaviour, IPetRenderer
{
    [Header("渲染器引用")]
    public Live2DRenderer live2DRenderer;
    public Model3DRenderer model3DRenderer;

    [Header("模式与过渡设置")]
    [Tooltip("默认优先使用 3D 赛璐璐符玄（官方 3D 模型缺失时自动回退 Live2D）")]
    public bool prefer3D = true;

    [Tooltip("交叉淡入淡出时长（秒）")]
    public float crossFadeDuration = 0.25f;

    private enum Mode { Live2D, Model3D, Transitioning }
    private Mode _currentMode = Mode.Live2D;
    private Mode _targetMode = Mode.Live2D;
    private float _transitionTimer;
    private float _live2DAlpha = 1f;
    private float _model3DAlpha;
    private bool _shouldUse3D;
    private bool _initialized;

    public bool IsUsing3D => _currentMode == Mode.Model3D || (_currentMode == Mode.Transitioning && _targetMode == Mode.Model3D);

    internal bool R32StartingIn3D => R32Daily.Enabled && !_initialized && prefer3D && isActiveAndEnabled;

    private void Awake()
    {
        // ProductComposition can add this component from DesktopPet.Start.
        // The serialized 2D component would otherwise run its own Start before
        // we have picked a surface. Enable it normally if 3D cannot load, or
        // when the user chooses 2D. Unity defers that first Start until then.
        if (!R32StartingIn3D) return;
        var two = live2DRenderer != null ? live2DRenderer : GetComponent<Live2DRenderer>();
        if (two != null) two.enabled = false;
    }

    private void Start()
    {
        if (live2DRenderer == null) live2DRenderer = GetComponent<Live2DRenderer>();
        if (live2DRenderer == null)
        {
            live2DRenderer = gameObject.AddComponent<Live2DRenderer>();
            Debug.Log("[HybridRenderer] 自动添加了 Live2DRenderer");
        }

        if (model3DRenderer == null) model3DRenderer = GetComponent<Model3DRenderer>();
        if (model3DRenderer == null)
        {
            model3DRenderer = gameObject.AddComponent<Model3DRenderer>();
            Debug.Log("[HybridRenderer] 自动添加了 Model3DRenderer");
        }

        bool canUse3D = prefer3D && model3DRenderer.EnsureInitialized();
        if (canUse3D)
        {
            ApplyImmediateMode(use3D: true);
            Debug.Log("[HybridRenderer] 初始化完成，主渲染模式: 3D 赛璐璐符玄");
        }
        else
        {
            ApplyImmediateMode(use3D: false);
            Debug.Log("[HybridRenderer] 初始化完成，初始模式: Live2D");
        }
        _initialized = true;
    }

    private void ApplyImmediateMode(bool use3D)
    {
        _shouldUse3D = use3D;
        _currentMode = use3D ? Mode.Model3D : Mode.Live2D;
        _targetMode = _currentMode;
        _transitionTimer = 0f;

        if (use3D)
        {
            _live2DAlpha = 0f;
            _model3DAlpha = 1f;
            if (live2DRenderer != null)
            {
                live2DRenderer.SetAlpha(0f);
                live2DRenderer.enabled = false;
            }
            if (model3DRenderer != null)
            {
                model3DRenderer.enabled = true;
                model3DRenderer.SetOverlayActive(true);
                model3DRenderer.SetAlpha(1f);
            }
        }
        else
        {
            _live2DAlpha = 1f;
            _model3DAlpha = 0f;
            if (model3DRenderer != null)
            {
                model3DRenderer.SetAlpha(0f);
                model3DRenderer.SetOverlayActive(false);
                model3DRenderer.enabled = false;
            }
            if (live2DRenderer != null)
            {
                live2DRenderer.enabled = true;
                live2DRenderer.SetAlpha(1f);
            }
        }
    }

    public bool SwitchMode(bool use3D)
    {
        if (use3D && (model3DRenderer == null || !model3DRenderer.EnsureInitialized()))
            return false;
        prefer3D = use3D;
        ApplyImmediateMode(use3D);
        Debug.Log($"[HybridRenderer] 已切换主渲染: {(use3D ? "Model3D" : "Live2D")}");
        return true;
    }

    private void Update()
    {
        if (!_initialized) return;

        // 调试热键（1=Live2D, 2=3D）
        if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            SwitchMode(false);
            return;
        }
        if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            SwitchMode(true);
            return;
        }

        if (_currentMode == Mode.Transitioning)
        {
            _transitionTimer += Time.deltaTime;
            float t = Mathf.Clamp01(_transitionTimer / Mathf.Max(0.01f, crossFadeDuration));
            float eased = t * t * (3f - 2f * t);

            float targetL2D = (_targetMode == Mode.Live2D) ? 1f : 0f;
            float target3D = (_targetMode == Mode.Model3D) ? 1f : 0f;

            _live2DAlpha = Mathf.Lerp(_live2DAlpha, targetL2D, eased);
            _model3DAlpha = Mathf.Lerp(_model3DAlpha, target3D, eased);

            if (live2DRenderer != null) live2DRenderer.SetAlpha(_live2DAlpha);
            if (model3DRenderer != null) model3DRenderer.SetAlpha(_model3DAlpha);

            if (t >= 1f)
                ApplyImmediateMode(_targetMode == Mode.Model3D);
        }
    }

    private void RequestSwitch(bool use3D)
    {
        if (use3D && (model3DRenderer == null || !model3DRenderer.EnsureInitialized()))
            use3D = false;

        if (use3D == _shouldUse3D && _currentMode == (use3D ? Mode.Model3D : Mode.Live2D))
            return;

        _shouldUse3D = use3D;
        Mode newTarget = use3D ? Mode.Model3D : Mode.Live2D;
        if (newTarget == _currentMode) return;

        if (live2DRenderer != null && !live2DRenderer.enabled) live2DRenderer.enabled = true;
        if (model3DRenderer != null && !model3DRenderer.enabled)
        {
            model3DRenderer.enabled = true;
            model3DRenderer.SetOverlayActive(true);
        }

        _targetMode = newTarget;
        _currentMode = Mode.Transitioning;
        _transitionTimer = 0f;
    }

    public void PlayExpression(string expName)
    {
        if (IsUsing3D && model3DRenderer != null)
            model3DRenderer.PlayExpression(expName);
        else if (live2DRenderer != null)
            live2DRenderer.PlayExpression(expName);
    }

    public void PulseSpeaking(float duration = 1.2f)
    {
        if (IsUsing3D && model3DRenderer != null)
            model3DRenderer.PulseSpeaking(duration);
    }

    public void SpeakText(string text, float durationOverride = -1f)
    {
        if (IsUsing3D && model3DRenderer != null)
            model3DRenderer.SpeakText(text, durationOverride);
    }

    public bool PlayAction(string actionName, float durationOverride = -1f)
    {
        if (string.IsNullOrWhiteSpace(actionName)) return false;
        if (IsUsing3D && model3DRenderer != null)
            return model3DRenderer.PlayAction(actionName, durationOverride);
        if (live2DRenderer != null)
        {
            live2DRenderer.PlayAction(actionName);
            return true;
        }
        return false;
    }

    public void StopAllActions()
    {
        if (IsUsing3D && model3DRenderer != null)
            model3DRenderer.StopAction();
        else if (live2DRenderer != null)
            live2DRenderer.StopAllActionsAndExpressions();
    }

    public void ForceAction(string actionKey)
    {
        if (string.IsNullOrEmpty(actionKey)) return;
        if (IsUsing3D && model3DRenderer != null)
        {
            if (actionKey.StartsWith("exp:"))
                model3DRenderer.PlayExpression(actionKey.Substring(4));
            else if (!model3DRenderer.PlayAction(actionKey))
                model3DRenderer.PlayExpression(actionKey);
            return;
        }
        if (live2DRenderer != null)
            live2DRenderer.ForceAction(actionKey);
    }

    public byte[] CaptureModelSnapshot(bool cropToModelArea = true)
    {
        if (IsUsing3D && model3DRenderer != null)
            return model3DRenderer.CaptureModelSnapshot(cropToModelArea);
        return live2DRenderer != null ? live2DRenderer.CaptureModelSnapshot(cropToModelArea) : null;
    }

    public void PrepareForTestExit()
    {
        if (live2DRenderer != null)
            live2DRenderer.PrepareForTestExit();
    }

    public void OnPerformanceTierChanged(PerformanceTier tier)
    {
        if (IsUsing3D && model3DRenderer != null)
            model3DRenderer.OnPerformanceTierChanged(tier);
        else if (live2DRenderer != null)
            live2DRenderer.OnPerformanceTierChanged(tier);
    }

    #region IPetRenderer

    public void ShowDragPose()
    {
        if (IsUsing3D && model3DRenderer != null) model3DRenderer.ShowDragPose();
        else if (live2DRenderer != null) live2DRenderer.ShowDragPose();
    }

    public void ShowClickPose(Vector2 screenPos)
    {
        if (IsUsing3D && model3DRenderer != null) model3DRenderer.ShowClickPose(screenPos);
        else if (live2DRenderer != null) live2DRenderer.ShowClickPose(screenPos);
    }

    public void ShowLandPose()
    {
        if (IsUsing3D && model3DRenderer != null) model3DRenderer.ShowLandPose();
        else if (live2DRenderer != null) live2DRenderer.ShowLandPose();
    }

    public void ShowWalkPose()
    {
        if (IsUsing3D && model3DRenderer != null) model3DRenderer.ShowWalkPose();
        else if (live2DRenderer != null) live2DRenderer.ShowWalkPose();
    }

    public void ShowStopPose(float lockSeconds)
    {
        if (IsUsing3D && model3DRenderer != null) model3DRenderer.ShowStopPose(lockSeconds);
        else if (live2DRenderer != null) live2DRenderer.ShowStopPose(lockSeconds);
    }

    public void ShowWallHitPose(int direction)
    {
        if (IsUsing3D && model3DRenderer != null) model3DRenderer.ShowWallHitPose(direction);
        else if (live2DRenderer != null) live2DRenderer.ShowWallHitPose(direction);
    }

    public void SetEyeTarget(float? targetX, float? targetY)
    {
        if (IsUsing3D && model3DRenderer != null) model3DRenderer.SetEyeTarget(targetX, targetY);
        else if (live2DRenderer != null) live2DRenderer.SetEyeTarget(targetX, targetY);
    }

    public void OnPetUpdate(int petX, int petY, int petWidth, int petHeight,
                            int petVx, int petVy, bool onGround, bool isDragging, bool isPaused)
    {
        if (!_initialized) return;

        bool canUse3D = prefer3D && model3DRenderer != null && model3DRenderer.IsReady;
        RequestSwitch(canUse3D);

        if (live2DRenderer != null && live2DRenderer.enabled)
            live2DRenderer.OnPetUpdate(petX, petY, petWidth, petHeight, petVx, petVy, onGround, isDragging, isPaused);
        if (model3DRenderer != null && model3DRenderer.enabled)
            model3DRenderer.OnPetUpdate(petX, petY, petWidth, petHeight, petVx, petVy, onGround, isDragging, isPaused);
    }

    public void OnDragPointer(Vector2 screenPosition, Vector2 delta)
    {
        if (live2DRenderer != null && live2DRenderer.enabled)
            live2DRenderer.OnDragPointer(screenPosition, delta);
        if (model3DRenderer != null && model3DRenderer.enabled)
            model3DRenderer.OnDragPointer(screenPosition, delta);
    }

    #endregion
}
