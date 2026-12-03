using UnityEngine;
using FuXuanPet.Core.M2;

/// <summary>
/// 聊天气泡 — 在模型上方显示浮动的 AI 对话气泡
/// OnGUI 绘制，圆角 + 小尾巴 + 淡入淡出动画
/// 参考 Live2DPet (Electron/HTML) 设计风格
///
/// ⚠️ 优先级系统（防抢话）：
///   High   = AI 主动回复（不可被低优先级覆盖）
///   Normal = 提醒、交互回应
///   Low    = 闲话、定时问候
/// 高优先级消息显示期间，低优先级消息会被忽略；
/// 同优先级消息总是可以覆盖当前消息。
/// </summary>
public class ChatBubble : MonoBehaviour
{
    /// <summary>消息优先级（数字越大越优先）</summary>
    public enum MsgPriority
    {
        Low = 0,     // 闲话、定时问候
        Normal = 1,  // 提醒、交互回应
        High = 2     // AI 回复（不可被低优覆盖）
    }

    [Header("显示设置")]
    public float displayDuration = 5f;
    public float fadeInDuration = 0.3f;
    public float fadeOutDuration = 0.5f;

    [Header("尺寸")]
    public float maxWidth = 250f;
    public float minWidth = 76f;
    public float cornerRadius = 10f;
    public float tailHeight = 7f;
    public float tailWidth = 12f;
    public float topOffset = 46f;     // 模型头顶到气泡的贴合间距
    public float shadowOffset = 2f;

    [Header("字体（留空自动选用清晰系统中文字体；放入 TTF/OTF 资产即可无缝替换）")]
    public Font customFont;
    [Min(12)] public int baseFontSize = 15;

    [Header("配色 — 符玄紫灰主题")]
    public Color bgColor = new Color(0.14f, 0.11f, 0.19f, 0.96f);      // 深紫灰高对比底色
    public Color borderColor = new Color(0.56f, 0.42f, 0.68f, 0.82f);  // 细雅紫金外框
    public Color accentColor = new Color(0.76f, 0.56f, 0.88f, 0.65f);  // 顶部柔紫装饰线
    public Color textColor = new Color(0.98f, 0.96f, 0.93f, 1.0f);     // 柔暖白高对比文字
    public Color shadowColor = new Color(0f, 0f, 0f, 0.24f);

    [Header("古风紫纹装饰")]
    public Color ornamentColor = new Color(0.72f, 0.54f, 0.84f, 0.24f); // 克制角饰色
    public Color starColor = new Color(0.86f, 0.74f, 0.95f, 0.26f);     // 克制低噪星点色
    public float ornamentSize = 15f;                                     // 精致角饰尺寸

    private static readonly string[] PreferredOsFonts =
    {
        "Microsoft YaHei UI",
        "Microsoft YaHei",
        "Noto Sans SC",
        "PingFang SC",
        "KaiTi",
        "SimHei"
    };

    // ============ 优先级系统 ============
    /// <summary>当前显示消息的优先级</summary>
    private MsgPriority _currentPriority = MsgPriority.Low;
    /// <summary>外部可查：当前是否在高优先级的 AI 回复中（供其他模块判断）</summary>
    public bool IsShowingHighPriority => _hasMessage && _currentPriority >= MsgPriority.High;

    private DesktopPet _pet;
    private Live2DRenderer _renderer;
    private Model3DRenderer _model3DRenderer;
    private string _currentText = "";
    private float _messageStartTime = -1f;
    private bool _hasMessage = false;

    // === 动画状态机 ===
    private enum BubbleState { Hidden, FadingIn, Showing, FadingOut }
    private BubbleState _state = BubbleState.Hidden;
    private float _animProgress = 0f;

    // === 缓存的气泡尺寸与排版 ===
    private float _bubbleWidth;
    private float _bubbleHeight;
    private float _textWidth;
    private float _textHeight;
    private float _padX = 18f;
    private float _padY = 11f;
    private float _resolvedCornerRadius = 12f;
    private float _resolvedTailWidth = 16f;
    private float _resolvedTailHeight = 10f;
    private float _resolvedOrnamentSize = 20f;
    private int _resolvedFontSize = 17;
    private bool _isMultiLine;
    private int _lastLayoutScreenWidth;
    private int _lastLayoutScreenHeight;
    private float _lastLayoutScale;

    // === 纹理 / 样式 / 字体 ===
    private Texture2D _bgTex;         // 抗锯齿圆角矩形（内背景）
    private Texture2D _borderTex;     // 抗锯齿圆角矩形（外框）
    private Texture2D _shadowTex;     // 抗锯齿圆角矩形（阴影）
    private Texture2D _tailTex;       // 抗锯齿带描边三角形小尾巴
    private Texture2D _accentTex;     // 1x1 紫色装饰条
    private Texture2D _ornamentTL;    // 左上角云纹
    private Texture2D _ornamentBR;    // 右下角云纹
    private Texture2D _starGlowTex;   // 单颗星发光点
    private Font _runtimeOsFont;
    private int _runtimeOsFontSize = -1;
    private GUIStyle _textStyle;
    private GUIStyle _shadowTextStyle;
    private int _holidayThemeRevision = -1;

    // 低干扰外围微星点：[x归一化, y归一化, 大小px, 闪烁速度, 相位偏移]（避开正中文字区）
    private static readonly float[][] _starData = new float[][] {
        new float[]{0.07f, 0.22f, 5f, 1.8f, 0.0f},
        new float[]{0.93f, 0.20f, 4.5f, 1.5f, 1.2f},
        new float[]{0.10f, 0.82f, 5f, 2.1f, 0.8f},
        new float[]{0.90f, 0.80f, 4.5f, 1.7f, 2.1f},
        new float[]{0.82f, 0.14f, 4f, 1.4f, 3.1f},
        new float[]{0.18f, 0.14f, 4f, 1.9f, 1.6f},
    };
    private bool _needsRebuild = true;
    private DialoguePerformance _dialogue;
    private ExpressionProfile _dialogueStyle;
    private Vector2 _dialogueAnchor;
    private string _dialogueLayoutText;
    private bool _usingDialogueLayout;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private NativeLive2DOverlay _bubblePresenter;
    private RenderTexture _bubbleTarget;
#endif
    private bool ShowingDialogue => _dialogue != null && _dialogue.Active && _dialogue.Opacity > 0f &&
        !IsShowingHighPriority;

    public void PresentDialogue(DialoguePerformance dialogue, ExpressionProfile style, Vector2 head)
    {
        _dialogue = dialogue;
        _dialogueStyle = style;
        _dialogueAnchor = head + new Vector2(style.headOffset.x, -style.headOffset.y);
    }

    public void ClearDialogue(DialoguePerformance dialogue)
    {
        if (_dialogue == dialogue) _dialogue = null;
    }

    void Start()
    {
        _pet = GetComponent<DesktopPet>();
        if (_pet == null) _pet = FindObjectOfType<DesktopPet>();
        _renderer = GetComponent<Live2DRenderer>();
        if (_renderer == null) _renderer = FindObjectOfType<Live2DRenderer>();
        _model3DRenderer = GetComponent<Model3DRenderer>();
        if (_model3DRenderer == null) _model3DRenderer = FindObjectOfType<Model3DRenderer>();
    }

    private void RefreshHolidayTheme()
    {
        int revision = HolidayThemeRuntime.Revision;
        if (_holidayThemeRevision == revision) return;
        _holidayThemeRevision = revision;

        HolidayThemeRuntime.ThemeSkin skin = HolidayThemeRuntime.Active.Skin;
        // 气泡也是完整皮肤的一部分：保持高可读性柔暖白文字与克制低噪装饰。
        bgColor = new Color(skin.BubbleFxBottom.r, skin.BubbleFxBottom.g, skin.BubbleFxBottom.b, 0.96f);
        borderColor = new Color(
            Mathf.Lerp(skin.BubbleFxBorder.r, skin.Accent.r, 0.38f),
            Mathf.Lerp(skin.BubbleFxBorder.g, skin.Accent.g, 0.38f),
            Mathf.Lerp(skin.BubbleFxBorder.b, skin.Accent.b, 0.38f),
            0.84f);
        accentColor = new Color(skin.Accent.r, skin.Accent.g, skin.Accent.b, 0.62f);
        // 将皮肤主字色向柔暖白微提，确保深底上高对比可读
        Color warmIvory = new Color(0.98f, 0.96f, 0.93f, 1f);
        textColor = Color.Lerp(skin.TextMain, warmIvory, 0.55f);
        textColor.a = 1f;
        ornamentColor = new Color(skin.DecorationSecondary.r, skin.DecorationSecondary.g, skin.DecorationSecondary.b, 0.24f);
        starColor = new Color(skin.StarTintB.r, skin.StarTintB.g, skin.StarTintB.b, 0.26f);
        _needsRebuild = true;
    }

    // ============================================================
    //  公开接口
    // ============================================================

    /// <summary>显示一条消息（优先级 Normal）。如果当前有高优先级消息则忽略。</summary>
    public void ShowMessage(string text, float duration = 5f)
    {
        ShowMessage(text, duration, MsgPriority.Normal);
    }

    /// <summary>显示一条消息（指定优先级）。高优消息不会被低优覆盖。</summary>
    public void ShowMessage(string text, float duration, MsgPriority priority)
    {
        // 低优先级消息不能覆盖高优先级
        if (_hasMessage && priority < _currentPriority)
            return;

        _currentText = text;
        displayDuration = duration;
        _messageStartTime = Time.time;
        _hasMessage = true;
        _state = BubbleState.FadingIn;
        _animProgress = 0f;
        _currentPriority = priority;
        _needsRebuild = true;
    }

    /// <summary>仅更新文本和尺寸（不重置淡入动画，不重置计时器）— 用于逐句切换</summary>
    public void UpdateText(string text)
    {
        _currentText = text;
        _needsRebuild = true;
    }

    /// <summary>延长当前消息的显示时间（用于长回复逐句播放）</summary>
    public void ExtendDuration(float extraSeconds)
    {
        if (_hasMessage)
        {
            _messageStartTime = Time.time;
            displayDuration = extraSeconds;
        }
    }

    /// <summary>立即隐藏气泡</summary>
    public void Hide()
    {
        if (_state == BubbleState.Hidden) return;
        _state = BubbleState.FadingOut;
        _animProgress = 0f;
    }

    /// <summary>气泡是否正在显示（含淡入/淡出动画过程中）</summary>
    public bool IsShowing
    {
        get { return ShowingDialogue || (_hasMessage && _state != BubbleState.Hidden); }
    }

    /// <summary>当前气泡文本（只读，供测试与终端核验）</summary>
    public string CurrentText => ShowingDialogue ? _dialogue.VisibleText : _currentText;

    /// <summary>当前气泡优先级（只读，供测试与终端核验）</summary>
    public MsgPriority CurrentPriority => _currentPriority;

    /// <summary>只读排版指标（供 EditMode 测试与实机诊断）</summary>
    public float BubbleWidth => _bubbleWidth;
    public float BubbleHeight => _bubbleHeight;
    public float TextBlockWidth => _textWidth;
    public float TextBlockHeight => _textHeight;
    public float PaddingX => _padX;
    public float PaddingY => _padY;
    public int ResolvedFontSize => _resolvedFontSize;
    public bool IsMultiLineLayout => _isMultiLine;

    /// <summary>导出当前 1:1 原像素气泡呈现纹理 PNG（供测试模式验图，不依赖桌面截屏权限）。</summary>
    public byte[] CaptureBubbleSnapshot()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (_bubbleTarget == null || !_bubbleTarget.IsCreated()) return null;
        int w = _bubbleTarget.width;
        int h = _bubbleTarget.height;
        if (w < 2 || h < 2) return null;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        RenderTexture prev = RenderTexture.active;
        try
        {
            RenderTexture.active = _bubbleTarget;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            tex.Apply(false, false);
            return tex.EncodeToPNG();
        }
        finally
        {
            RenderTexture.active = prev;
            SafeDestroy(tex);
        }
#else
        return null;
#endif
    }

    // ============================================================
    //  Update — 驱动动画状态机
    // ============================================================

    void Update()
    {
        RefreshHolidayTheme();
        if (!_hasMessage) return;

        switch (_state)
        {
            case BubbleState.FadingIn:
                _animProgress += Time.deltaTime / fadeInDuration;
                if (_animProgress >= 1f) { _animProgress = 1f; _state = BubbleState.Showing; }
                break;

            case BubbleState.Showing:
                if (Time.time - _messageStartTime > displayDuration) Hide();
                break;

            case BubbleState.FadingOut:
                _animProgress += Time.deltaTime / fadeOutDuration;
                if (_animProgress >= 1f)
                {
                    _state = BubbleState.Hidden;
                    _hasMessage = false;
                    _currentText = "";
                }
                break;
        }
    }

    // ============================================================
    //  OnGUI — 绘制气泡
    // ============================================================

    void OnGUI()
    {
        bool driven = ShowingDialogue;
        if (!driven && (!_hasMessage || _pet == null || _state == BubbleState.Hidden))
        {
            HideDesktopPresentation();
            return;
        }
        if (Event.current.type != EventType.Repaint) return;

        // ---- 计算动画值 ----
        float alpha = 1f;
        float scale = 1f;
        switch (_state)
        {
            case BubbleState.FadingIn:
                alpha = _animProgress;
                scale = Mathf.Lerp(0.92f, 1f, _animProgress);
                break;
            case BubbleState.FadingOut:
                alpha = 1f - _animProgress;
                scale = Mathf.Lerp(1f, 0.92f, _animProgress);
                break;
        }

        if (driven)
        {
            alpha = _dialogue.Opacity;
            scale = 1f;
        }

        string layoutText = driven ? _dialogue.FullText : _currentText;
        float currentScale = ComputeDisplayScale();
        bool viewportChanged = _lastLayoutScreenWidth != Screen.width
            || _lastLayoutScreenHeight != Screen.height
            || Mathf.Abs(_lastLayoutScale - currentScale) > 0.02f;
        if (_needsRebuild || viewportChanged || _usingDialogueLayout != driven || (driven && _dialogueLayoutText != layoutText))
        {
            _usingDialogueLayout = driven;
            _dialogueLayoutText = driven ? layoutText : null;
            RebuildTextures(layoutText, driven ? _dialogueStyle : null);
        }
        if (_bgTex == null) return;

        float centerX = _pet.petX + _pet.petWidth / 2f;
        float visualOffset = (_renderer != null) ? _renderer.verticalOffset : 0f;
        float bubbleBottom = Mathf.Max(_pet.petY + visualOffset - topOffset, 10f);
        if (driven)
        {
            centerX = _dialogueAnchor.x;
            bubbleBottom = _dialogueAnchor.y;
        }
        else if (_model3DRenderer != null && _model3DRenderer.TryGetHeadBubbleAnchor(out Vector2 headAnchor))
        {
            centerX = headAnchor.x;
            bubbleBottom = Mathf.Max(headAnchor.y - Mathf.Max(4f, topOffset * 0.25f), 10f);
        }
        float margin = driven ? _dialogueStyle.screenMargin : 8f;
        float xMargin = Mathf.Min(margin, Mathf.Max(0f, (Screen.width - _bubbleWidth) * 0.5f));
        float yMargin = Mathf.Min(margin, Mathf.Max(0f, (Screen.height - _bubbleHeight - _resolvedTailHeight) * 0.5f));
        float bx = Mathf.Clamp(centerX - _bubbleWidth / 2f, xMargin, Screen.width - _bubbleWidth - xMargin);
        float by = Mathf.Clamp(bubbleBottom - _bubbleHeight - _resolvedTailHeight, yMargin,
            Screen.height - _bubbleHeight - _resolvedTailHeight - yMargin);

        // 气泡中心 — 用于缩放
        float bubbleCenterX = bx + _bubbleWidth / 2f;
        float cx = bubbleCenterX;
        float cy = by + _bubbleHeight / 2f;

        // 尾巴水平偏移量：当气泡被屏幕边缘卡住时，尾巴独立指向角色头部
        // （角色 centerX 与气泡实际中心 bubbleCenterX 的差值，限制在圆角内安全范围）
        float tailSafeInset = Mathf.Max(_resolvedCornerRadius + _resolvedTailWidth * 0.5f, _resolvedTailWidth + 4f);
        float maxTailOffset = Mathf.Max(0f, _bubbleWidth * 0.5f - tailSafeInset);
        float tailOffsetX = Mathf.Clamp(centerX - bubbleCenterX, -maxTailOffset, maxTailOffset);

        float sw = Mathf.Round(_bubbleWidth * scale);
        float sh = Mathf.Round(_bubbleHeight * scale);
        Rect bgRect = new Rect(Mathf.Round(cx - sw / 2f), Mathf.Round(cy - sh / 2f), sw, sh);
        string visibleText = driven ? _dialogue.VisibleText : _currentText;
        float tailX = Mathf.Round(bubbleCenterX + tailOffsetX - _resolvedTailWidth / 2f);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        PresentDesktopBubble(bgRect, tailX, visibleText, alpha);
#else
        DrawBubble(bgRect, tailX, visibleText, alpha);
#endif
    }

    private void DrawBubble(Rect bgRect, float tailX, string visibleText, float alpha)
    {
        Color orig = GUI.color;

        // ——— 柔和外投影 ———
        GUI.color = new Color(0f, 0f, 0f, shadowColor.a * alpha);
        GUI.DrawTexture(new Rect(bgRect.x + shadowOffset, bgRect.y + shadowOffset, bgRect.width, bgRect.height), _shadowTex);

        // ——— 抗锯齿外框 ———
        GUI.color = new Color(borderColor.r, borderColor.g, borderColor.b, borderColor.a * alpha);
        GUI.DrawTexture(bgRect, _borderTex);

        // ——— 抗锯齿内背景（留出 1.5~2px 精致描边） ———
        float borderPx = Mathf.Clamp(Mathf.Round(1.5f * Mathf.Max(1f, _lastLayoutScale)), 1f, 3f);
        Rect innerRect = new Rect(bgRect.x + borderPx, bgRect.y + borderPx,
            Mathf.Max(2f, bgRect.width - borderPx * 2f), Mathf.Max(2f, bgRect.height - borderPx * 2f));
        GUI.color = new Color(bgColor.r, bgColor.g, bgColor.b, bgColor.a * alpha);
        GUI.DrawTexture(innerRect, _bgTex);

        // ——— 顶部细雅紫纹装饰线（严格缩进在圆角内） ———
        float accentInset = Mathf.Max(_resolvedCornerRadius * 0.85f, 10f);
        float accentW = bgRect.width - accentInset * 2f;
        if (accentW > 12f)
        {
            float accentOpacity = _isMultiLine ? 0.65f : 1f;
            GUI.color = new Color(accentColor.r, accentColor.g, accentColor.b, accentColor.a * alpha * accentOpacity);
            GUI.DrawTexture(new Rect(bgRect.x + accentInset, bgRect.y + borderPx + 1f, accentW, 2f), _accentTex);
        }

        // ——— 轻淡角落云纹（低对比不抢字） ———
        if (_ornamentTL != null)
        {
            GUI.color = new Color(ornamentColor.r, ornamentColor.g, ornamentColor.b, ornamentColor.a * alpha);
            GUI.DrawTexture(new Rect(bgRect.x + borderPx + 2f, bgRect.y + borderPx + 3f, _resolvedOrnamentSize, _resolvedOrnamentSize), _ornamentTL);
        }
        if (_ornamentBR != null)
        {
            GUI.color = new Color(ornamentColor.r, ornamentColor.g, ornamentColor.b, ornamentColor.a * alpha);
            GUI.DrawTexture(new Rect(bgRect.x + bgRect.width - borderPx - 2f - _resolvedOrnamentSize,
                bgRect.y + bgRect.height - borderPx - 2f - _resolvedOrnamentSize, _resolvedOrnamentSize, _resolvedOrnamentSize), _ornamentBR);
        }

        // ——— 低噪点外围微星（避开中心文字区，压低脉冲上限） ———
        if (_starGlowTex != null)
        {
            foreach (var s in _starData)
            {
                float sinVal = Mathf.Sin(Time.time * s[3] + s[4]);
                float pulse = sinVal * sinVal;
                float twinkle = Mathf.Lerp(0.18f, 0.72f, pulse);
                float starA = Mathf.Min(starColor.a, 0.28f) * alpha * twinkle;
                if (starA < 0.02f) continue;
                float starSz = s[2] * Mathf.Clamp(_lastLayoutScale, 1f, 1.5f);
                float px = bgRect.x + s[0] * bgRect.width - starSz / 2f;
                float py = bgRect.y + s[1] * bgRect.height - starSz / 2f;
                GUI.color = new Color(starColor.r, starColor.g, starColor.b, starA);
                GUI.DrawTexture(new Rect(px, py, starSz, starSz), _starGlowTex);
            }
        }

        // ——— 抗锯齿小尾巴（向上微叠 1px 消除底边接缝，比例随 DPI 自适应） ———
        float tailY = bgRect.y + bgRect.height - borderPx;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.DrawTexture(new Rect(tailX, tailY, _resolvedTailWidth, _resolvedTailHeight + borderPx), _tailTex);

        // ——— 文字（严格对称居中：单行水平垂直居中；多行整体垂直居中+左对齐，打字机零跳动） ———
        float contentX = Mathf.Round(bgRect.x + (bgRect.width - _textWidth) * 0.5f);
        float contentY = Mathf.Round(bgRect.y + (bgRect.height - _textHeight) * 0.5f - 1f);
        Rect textRect = new Rect(contentX, contentY, _textWidth, _textHeight);

        if (_shadowTextStyle != null)
        {
            GUI.color = new Color(0.03f, 0.02f, 0.06f, 0.65f * alpha);
            GUI.Label(new Rect(textRect.x, textRect.y + 1f, textRect.width, textRect.height), visibleText, _shadowTextStyle);
        }

        GUI.color = new Color(textColor.r, textColor.g, textColor.b, alpha);
        GUI.Label(textRect, visibleText, _textStyle);

        GUI.color = orig;
    }

    // ============================================================
    //  自适应缩放、字体解析与纹理生成
    // ============================================================

    internal float ComputeDisplayScale()
    {
        // 角色像素高度以物理像素 294px * modelScale 渲染，气泡以角色实际缩放为主轴，
        // 仅在高分屏上叠加克制的清晰度微调（+10%），避免高分屏下气泡相对人物过大失衡。
        float charScale = 1f;
        if (_model3DRenderer != null)
            charScale = Mathf.Clamp(_model3DRenderer.modelScale, 0.75f, 1.55f);
        else if (_pet != null && _pet.petHeight > 40)
            charScale = Mathf.Clamp(_pet.petHeight / FuXuan3DDefaults.BasePixelHeight, 0.75f, 1.55f);

        float dpiScale = Screen.dpi > 0f ? Mathf.Clamp(Screen.dpi / 96f, 1f, 2f) : 1f;
        float heightScale = Screen.height > 0 ? Mathf.Clamp(Screen.height / 1080f, 1f, 2f) : 1f;
        float displayFactor = Mathf.Max(dpiScale, heightScale);
        float highDpiClarityBoost = Mathf.Lerp(1f, 1.12f, Mathf.Clamp01((displayFactor - 1f) / 0.6f));
        return Mathf.Clamp(charScale * highDpiClarityBoost, 0.80f, 1.50f);
    }

    private float ResolveCharacterWidth(float uiScale)
    {
        if (_model3DRenderer != null && _model3DRenderer.TryGetInputBounds(out Rect bounds) && bounds.width > 40f)
            return bounds.width;
        if (_pet != null && _pet.petWidth > 40)
            return _pet.petWidth;
        return 165f * uiScale;
    }

    private Font ResolveBubbleFont(int fontSize)
    {
        if (customFont != null) return customFont;
        if (_runtimeOsFont != null && _runtimeOsFontSize == fontSize) return _runtimeOsFont;
        if (_runtimeOsFont != null)
        {
            SafeDestroy(_runtimeOsFont);
            _runtimeOsFont = null;
        }
        try
        {
            _runtimeOsFont = Font.CreateDynamicFontFromOSFont(PreferredOsFonts, fontSize);
            _runtimeOsFontSize = fontSize;
        }
        catch
        {
            _runtimeOsFont = null;
            _runtimeOsFontSize = -1;
        }
        return _runtimeOsFont;
    }

    /// <summary>
    /// 依据整句文本（无打字机跳动）预测量排版，生成自适应宽高与抗锯齿纹理。
    /// 供 OnGUI 与 EditMode 布局单测共同调用。
    /// </summary>
    public void RebuildTextures(string text, ExpressionProfile dialogueStyle)
    {
        _needsRebuild = false;
        string measureText = string.IsNullOrEmpty(text) ? " " : text;

        float uiScale = ComputeDisplayScale();
        _lastLayoutScreenWidth = Screen.width;
        _lastLayoutScreenHeight = Screen.height;
        _lastLayoutScale = uiScale;

        int logicalBaseFont = dialogueStyle != null ? Mathf.Clamp(dialogueStyle.fontSize, 13, 20) : Mathf.Clamp(baseFontSize, 13, 20);
        _resolvedFontSize = Mathf.Clamp(Mathf.RoundToInt(logicalBaseFont * uiScale), 14, 24);
        Font activeFont = ResolveBubbleFont(_resolvedFontSize);

        float scaleT = Mathf.Clamp01((uiScale - 0.9f) / 0.5f);
        _padX = Mathf.Round(Mathf.Lerp(12f, 15f, scaleT));
        _padY = Mathf.Round(Mathf.Lerp(7f, 9f, scaleT));
        _resolvedCornerRadius = Mathf.Round(Mathf.Clamp(cornerRadius * Mathf.Lerp(1f, 1.15f, scaleT), 8f, 14f));
        _resolvedTailWidth = Mathf.Round(Mathf.Clamp(tailWidth * Mathf.Lerp(1f, 1.15f, scaleT), 10f, 16f));
        _resolvedTailHeight = Mathf.Round(Mathf.Clamp(tailHeight * Mathf.Lerp(1f, 1.15f, scaleT), 6f, 10f));
        _resolvedOrnamentSize = Mathf.Round(Mathf.Clamp(ornamentSize * Mathf.Lerp(1f, 1.15f, scaleT), 12f, 20f));

        float margin = dialogueStyle != null ? dialogueStyle.screenMargin : 8f;
        float charWidth = ResolveCharacterWidth(uiScale);
        float characterCap = Mathf.Clamp(charWidth * 1.45f, 210f * uiScale, 255f * uiScale);
        float configuredCap = dialogueStyle != null
            ? Mathf.Max(dialogueStyle.bubbleWidth * uiScale, characterCap * 0.92f)
            : Mathf.Max(maxWidth * uiScale, characterCap * 0.92f);
        float maxBubbleW = Mathf.Min(characterCap, configuredCap);
        if (Screen.width > 80)
            maxBubbleW = Mathf.Min(maxBubbleW, Screen.width - margin * 2f);
        float minAdaptiveW = Mathf.Min(maxBubbleW, Mathf.Round(Mathf.Max(minWidth, 72f) * uiScale));
        float maxTextW = Mathf.Max(48f, maxBubbleW - _padX * 2f);

        bool allowRichText = dialogueStyle == null;
        GUIStyle measureSingleStyle = new GUIStyle
        {
            font = activeFont,
            fontSize = _resolvedFontSize,
            wordWrap = false,
            richText = allowRichText,
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };

        _textStyle = new GUIStyle
        {
            font = activeFont,
            normal = { textColor = textColor },
            fontSize = _resolvedFontSize,
            wordWrap = true,
            richText = allowRichText,
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };

        GUIContent content = new GUIContent(measureText);
        Vector2 singleLineSize = measureSingleStyle.CalcSize(content);
        float lineH = Mathf.Max(singleLineSize.y, _textStyle.lineHeight, _resolvedFontSize * 1.25f);
        _isMultiLine = measureText.IndexOf('\n') >= 0 || singleLineSize.x > maxTextW + 0.5f;

        if (!_isMultiLine)
        {
            float neededTextW = Mathf.Ceil(singleLineSize.x) + 4f;
            _bubbleWidth = Mathf.Clamp(Mathf.Ceil(neededTextW + _padX * 2f), minAdaptiveW, Mathf.Ceil(maxBubbleW));
            _textWidth = Mathf.Max(16f, _bubbleWidth - _padX * 2f);
            _textHeight = Mathf.Ceil(lineH);
            _textStyle.alignment = TextAnchor.MiddleCenter;
        }
        else
        {
            _textWidth = Mathf.Floor(maxTextW);
            float measuredH = _textStyle.CalcHeight(content, _textWidth);
            _textHeight = Mathf.Ceil(Mathf.Max(measuredH, lineH));
            _bubbleWidth = Mathf.Ceil(_textWidth + _padX * 2f);
            // 多行块本身在 DrawBubble 中已严格上下对称居中；块内用 UpperLeft 保证打字机逐行输出零跳动
            _textStyle.alignment = TextAnchor.UpperLeft;
        }

        _bubbleHeight = Mathf.Ceil(_textHeight + _padY * 2f);

        _shadowTextStyle = new GUIStyle(_textStyle)
        {
            normal = { textColor = new Color(0.03f, 0.02f, 0.06f, 0.75f) }
        };

        ReleaseTextures();

        // 2) 生成抗锯齿纹理
        int w = Mathf.Max(8, Mathf.RoundToInt(_bubbleWidth));
        int h = Mathf.Max(8, Mathf.RoundToInt(_bubbleHeight));
        int borderPx = Mathf.Clamp(Mathf.RoundToInt(1.5f * uiScale), 1, 3);
        int innerW = Mathf.Max(4, w - borderPx * 2);
        int innerH = Mathf.Max(4, h - borderPx * 2);
        float innerR = Mathf.Max(2f, _resolvedCornerRadius - borderPx);

        _bgTex = GenRoundedRect(innerW, innerH, innerR, Color.white);
        _borderTex = GenRoundedRect(w, h, _resolvedCornerRadius, Color.white);
        _shadowTex = GenRoundedRect(w, h, _resolvedCornerRadius, Color.white);
        _accentTex = MakeTex(1, 1, Color.white);
        _tailTex = GenTriangle(
            Mathf.RoundToInt(_resolvedTailWidth),
            Mathf.RoundToInt(_resolvedTailHeight + borderPx),
            bgColor, borderColor, borderPx);
        _ornamentTL = GenCornerOrnament(Mathf.RoundToInt(_resolvedOrnamentSize), Color.white, true);
        _ornamentBR = GenCornerOrnament(Mathf.RoundToInt(_resolvedOrnamentSize), Color.white, false);
        _starGlowTex = GenStarGlow(24, Color.white);
    }


#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private void PresentDesktopBubble(Rect screenBubble, float tailX, string text, float alpha)
    {
        if (_bubblePresenter == null) _bubblePresenter = gameObject.AddComponent<NativeLive2DOverlay>();
        int x = Mathf.RoundToInt(screenBubble.x);
        int y = Mathf.RoundToInt(screenBubble.y);
        int width = Mathf.CeilToInt(_bubbleWidth + shadowOffset) + 2;
        int height = Mathf.CeilToInt(_bubbleHeight + Mathf.Max(_resolvedTailHeight + 3f, shadowOffset)) + 2;

        if (_bubbleTarget == null || _bubbleTarget.width != width || _bubbleTarget.height != height)
        {
            ReleaseDesktopTarget();
            _bubbleTarget = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                name = "ChatBubble presentation",
                filterMode = FilterMode.Point
            };
            _bubbleTarget.Create();
        }

        var priorTarget = RenderTexture.active;
        var priorMatrix = GUI.matrix;
        try
        {
            RenderTexture.active = _bubbleTarget;
            GL.Clear(false, true, Color.clear);
            GUI.matrix = Matrix4x4.identity;
            var localBubble = new Rect(
                Mathf.Round(screenBubble.x - x),
                Mathf.Round(screenBubble.y - y),
                Mathf.Round(screenBubble.width),
                Mathf.Round(screenBubble.height));
            DrawBubble(localBubble, Mathf.Round(tailX - x), text, alpha);
        }
        finally
        {
            GUI.matrix = priorMatrix;
            RenderTexture.active = priorTarget;
        }
        _bubblePresenter.SetSource(_bubbleTarget, new Rect(x, y, width, height), premultipliedAlpha: true);
    }

    private void ReleaseDesktopTarget()
    {
        if (_bubbleTarget == null) return;
        _bubblePresenter?.SetSource(null, default);
        _bubbleTarget.Release();
        Destroy(_bubbleTarget);
        _bubbleTarget = null;
    }
#endif

    private void HideDesktopPresentation()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (_bubbleTarget == null) return;
        ReleaseDesktopTarget();
        _bubblePresenter?.DisposeOverlay();
#endif
    }

    private void OnDisable() => HideDesktopPresentation();

    private void OnDestroy()
    {
        HideDesktopPresentation();
        ReleaseTextures();
        if (_runtimeOsFont != null)
        {
            SafeDestroy(_runtimeOsFont);
            _runtimeOsFont = null;
        }
    }

    private void ReleaseTextures()
    {
        SafeDestroy(_bgTex);
        SafeDestroy(_borderTex);
        SafeDestroy(_shadowTex);
        SafeDestroy(_accentTex);
        SafeDestroy(_tailTex);
        SafeDestroy(_ornamentTL);
        SafeDestroy(_ornamentBR);
        SafeDestroy(_starGlowTex);
        _bgTex = _borderTex = _shadowTex = _accentTex = _tailTex = _ornamentTL = _ornamentBR = _starGlowTex = null;
    }

    private static void SafeDestroy(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    // ---------- 抗锯齿圆角矩形（SDF 平滑边缘） ----------

    private static Texture2D GenRoundedRect(int w, int h, float r, Color c)
    {
        var tex = new Texture2D(w, h, TextureFormat.ARGB32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        float halfW = w * 0.5f;
        float halfH = h * 0.5f;
        float rad = Mathf.Clamp(r, 1f, Mathf.Min(halfW, halfH));
        float innerHalfW = halfW - rad;
        float innerHalfH = halfH - rad;

        for (int y = 0; y < h; y++)
        {
            float dy = Mathf.Abs(y + 0.5f - halfH) - innerHalfH;
            for (int x = 0; x < w; x++)
            {
                float dx = Mathf.Abs(x + 0.5f - halfW) - innerHalfW;
                float outside = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f));
                float inside = Mathf.Min(Mathf.Max(dx, dy), 0f);
                float signedDist = outside + inside - rad;
                float aa = Mathf.Clamp01(0.5f - signedDist);
                tex.SetPixel(x, y, aa > 0.002f ? new Color(c.r, c.g, c.b, c.a * aa) : Color.clear);
            }
        }
        tex.Apply(false, false);
        return tex;
    }

    // ---------- 抗锯齿三角形小尾巴（带匹配外描边） ----------

    private static Texture2D GenTriangle(int w, int h, Color fill, Color border, float borderPx)
    {
        var tex = new Texture2D(w, h, TextureFormat.ARGB32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        float cx = w * 0.5f;
        float topHalfW = Mathf.Max(1f, w * 0.5f - 0.5f);
        float slopeLen = Mathf.Sqrt(topHalfW * topHalfW + h * h);
        float normalScale = h / Mathf.Max(1f, slopeLen);

        for (int y = 0; y < h; y++)
        {
            // Unity Texture2D y=0 在底部，GUI.DrawTexture 顶部对应 y=h-1
            float topDist = h - 1 - y + 0.5f;
            float progress = Mathf.Clamp01(topDist / Mathf.Max(1f, h));
            float halfW = (1f - progress) * topHalfW;
            for (int x = 0; x < w; x++)
            {
                float dx = Mathf.Abs(x + 0.5f - cx);
                float perpDist = (dx - halfW) * normalScale;
                float outerAlpha = Mathf.Clamp01(0.5f - perpDist);
                if (outerAlpha <= 0.002f)
                {
                    tex.SetPixel(x, y, Color.clear);
                    continue;
                }
                // 顶部接缝处保持填充色无缝衔接，斜边与尖端绘制柔和描边
                float innerAlpha = topDist <= borderPx * 1.1f
                    ? 1f
                    : Mathf.Clamp01(0.5f - (perpDist + borderPx));
                Color blended = Color.Lerp(border, fill, innerAlpha);
                blended.a *= outerAlpha;
                tex.SetPixel(x, y, blended);
            }
        }
        tex.Apply(false, false);
        return tex;
    }

    // ---------- 纯色 1×1 ----------

    private static Texture2D MakeTex(int w, int h, Color c)
    {
        var tex = new Texture2D(w, h, TextureFormat.ARGB32, false);
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                tex.SetPixel(x, y, c);
        tex.Apply();
        return tex;
    }

    // ---------- 角落云纹图案（古风卷草纹，加粗显眼版） ----------

    private static Texture2D GenCornerOrnament(int size, Color c, bool topLeft)
    {
        var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
        Color t = new Color(0, 0, 0, 0);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = topLeft ? x : (size - 1f - x);
                float py = topLeft ? y : (size - 1f - y);
                // 距离角落的归一化距离
                float d = Mathf.Sqrt((px * px + py * py) / (2f * (size - 1f) * (size - 1f)));
                float angle = Mathf.Atan2(py + 0.01f, px + 0.01f);
                // 螺旋卷草：粗线条 + 高对比
                float spiral = Mathf.Sin(angle * 3f + d * 10f) * 0.5f + 0.5f;
                float alphaMask = Mathf.Clamp01((1f - d) * 1.8f - 0.5f);
                float val = Mathf.Pow(spiral * alphaMask, 0.6f);
                // 降低阈值让更多像素显示，加粗线条
                bool draw = val > 0.20f && d < 0.85f;
                float a = draw ? Mathf.Clamp01(val * 1.5f) * c.a : 0f;
                tex.SetPixel(x, y, draw ? new Color(c.r, c.g, c.b, a) : t);
            }
        }
        tex.Apply();
        return tex;
    }

    // ---------- 单颗星发光点纹理（高斯光晕，亮核版） ----------

    private static Texture2D GenStarGlow(int size, Color c)
    {
        var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
        Color t = new Color(0, 0, 0, 0);
        float cx = (size - 1f) / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - cx) / cx;
                float dy = (y - cx) / cx;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float brightness = Mathf.Exp(-dist * dist * 2.5f);
                float a = Mathf.Clamp01(brightness) * c.a;
                tex.SetPixel(x, y, a > 0.01f ? new Color(c.r, c.g, c.b, a) : t);
            }
        }
        tex.Apply();
        return tex;
    }
}
