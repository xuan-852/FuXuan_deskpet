using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>
/// 桌面宠物 — 窗口透明化与置顶管理
///
/// 使用 DWM 玻璃层扩展 (DwmExtendFrameIntoClientArea) 使黑色像素透明，
/// 实现透明窗口效果，支持置顶、无边框、点击穿透。
///
/// Live2D 的逐像素 Alpha 内容由 NativeLive2DOverlay 独立窗口负责合成，
/// 不依赖色键抠图，避免抗锯齿边缘和 D3D11 swap chain 的兼容性问题。
///
/// 用法：
/// 1. 挂到任意 GameObject
/// 2. Main Camera 的 Background 设为纯黑 (R=0,G=0,B=0)
/// 3. 构建运行
/// 4. 需在 Project Settings 中：Graphics API = D3D11，取消勾选 DXGI flip model
/// </summary>
public class WindowOverlay : MonoBehaviour
{
    #region Win32 API

    private const uint WS_POPUP = 0x80000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_SYSMENU = 0x00080000;
    private const uint WS_MINIMIZEBOX = 0x00020000;
    private const uint WS_MAXIMIZEBOX = 0x00010000;

    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint WS_EX_APPWINDOW = 0x00040000;
    private const string EXTERNAL_CHAT_WINDOW_CLASS = "FuXuanChatWindowClass";

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int GWLP_WNDPROC = -4;
    private const uint WM_NCHITTEST = 0x0084;
    private const uint WM_QUERYENDSESSION = 0x0011;
    private const uint WM_ENDSESSION = 0x0016;
    private const int HTTRANSPARENT = -1;

    // 要移除的样式：标题栏、边框、系统菜单、最小/最大按钮
    private const uint STYLE_TO_REMOVE = WS_CAPTION | WS_THICKFRAME | WS_SYSMENU |
                                          WS_MINIMIZEBOX | WS_MAXIMIZEBOX;

    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_NOZORDER = 0x0004;
    private const int RGN_DIFF = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, uint dwNewLong);

    // x86 构建使用 SetWindowLongW；返回/参数用 IntPtr 以便安全保存 Unity 原窗口过程。
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr newLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallWindowProcW(IntPtr prevWndProc, IntPtr hWnd,
        uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowDC(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int CombineRgn(IntPtr destination, IntPtr source1, IntPtr source2, int mode);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest,
        int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, uint dwRop);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan,
        uint cScanLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

    private const uint SRCCOPY = 0x00CC0020;
    private const uint DIB_RGB_COLORS = 0;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int SW_SHOWNA = 8;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("Dwmapi.dll", SetLastError = true)]
    private static extern uint DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS margins);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref RECT pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const uint SPI_GETWORKAREA = 0x0030;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate IntPtr WindowProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left; public int Top;
        public int Right; public int Bottom;
    }

    #endregion

    [Header("窗口设置")]
    [Tooltip("窗口宽度（像素），0=全屏宽度")]
    public int width = 0;  // 0=全屏

    [Tooltip("窗口高度（像素），0=全屏高度")]
    public int height = 0; // 0=全屏

    [Tooltip("点击穿透：鼠标事件透过窗口传到桌面（默认 true=安全启动，DragHandler 每帧动态管理）")]
    public bool clickThrough = true;

    [Tooltip("重试次数")]
    public int maxRetries = 5;

    [Header("恢复设置")]
    [Tooltip("透明窗口设置失败后，后台重试间隔（秒），0=不重试")]
    public float backgroundRetryInterval = 30f;

    [Header("调试")]
    public bool debugLog = true;

    private IntPtr _hwnd = IntPtr.Zero;
    public System.IntPtr WindowHandle => _hwnd;
    private bool _applied = false;
    public bool RecoveringDisplay => _suspended && _rebuildPending;
    private bool _suspended = false;  // 睡眠挂起标记，阻止危险 Win32 调用
    private bool _rebuildPending = false; // 延迟重建已调度，防重复
    private int _origW;
    private int _origH;
    private WindowProcDelegate _windowProcDelegate;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowText(IntPtr window, string text);

    // Unity also creates a hidden helper of the same class. Only take the
    // embedded render surface belonging to this process, never that helper.
    private IntPtr _bootSurface;
    private bool _bootWaiting;

    // Available in ALL Windows Player builds (not only FX_DAILY): any launch
    // through FuXuan.exe (FX_BOOT_PARENT) adopts its hidden child surface and
    // keeps it hidden until ApplyNow finishes DWM transparency setup.
    private bool PrepareDailyWindow()
    {
        string value = Environment.GetEnvironmentVariable("FX_BOOT_PARENT");
        if (string.IsNullOrEmpty(value)) return true;
        Environment.SetEnvironmentVariable("FX_BOOT_PARENT", null);
        if (!long.TryParse(value, out long raw) || raw == 0) return false;
        IntPtr parent = new IntPtr(raw);
        IntPtr child = FindWindowEx(parent, IntPtr.Zero, "UnityWndClass", null);
        if (child == IntPtr.Zero) return false;
        GetWindowThreadProcessId(child, out uint pid);
        if (pid != (uint)Process.GetCurrentProcess().Id) return false;
        ShowWindow(child, 0); // keep hidden even after releasing the parent
        if (SetParent(child, IntPtr.Zero) != parent) return false;
        uint style = GetWindowLong(child, GWL_STYLE);
        SetWindowLong(child, GWL_STYLE, (style & ~(0x40000000u | WS_VISIBLE | STYLE_TO_REMOVE)) | WS_POPUP);
        SetWindowText(child, Application.productName);
        _bootSurface = child;
        _bootWaiting = true;
        Log("启动宿主已交接，等待透明帧");
        return true;
    }

#if FX_DAILY && !UNITY_EDITOR
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr GetDailyWindowLong(IntPtr hwnd, int index);
    private bool _dailyClosing;
    private int _dailyCloseRequested;

    private void OnApplicationQuit() => ReleaseDailyHook();
    private void OnDestroy() => ReleaseDailyHook();

    // The daily x86 player receives messages during native teardown,
    // after managed delegates may no longer be callable. Restore the former
    // procedure only while this instance is still the top subclass.
    private void ReleaseDailyHook()
    {
        if (IntPtr.Size != 4 || !DailyMotion.Enabled) return;
        _dailyClosing = true;
        if (_windowProcDelegate == null || _hookedHwnd == IntPtr.Zero ||
            _originalWndProc == IntPtr.Zero || !IsWindow(_hookedHwnd)) return;
        var installed = Marshal.GetFunctionPointerForDelegate(_windowProcDelegate);
        if (GetDailyWindowLong(_hookedHwnd, GWLP_WNDPROC) != installed) return;
        if (SetWindowLongPtrCompat(_hookedHwnd, GWLP_WNDPROC, _originalWndProc) == IntPtr.Zero)
        {
            UnityEngine.Debug.LogWarning("[M19] Could not restore window procedure " + Marshal.GetLastWin32Error());
            return;
        }
        _hookedHwnd = _originalWndProc = IntPtr.Zero;
        _windowProcDelegate = null;
        UnityEngine.Debug.Log("[M19] Restored window procedure.");
    }
#endif
    private IntPtr _originalWndProc = IntPtr.Zero;
    private IntPtr _hookedHwnd = IntPtr.Zero;
    private int _systemShutdownNotified;
    private bool _externalHoleApplied;
    private RECT _externalHoleRect;
    private float _nextTopMostRefreshRealtime = 0f;
    private const float TOPMOST_REFRESH_INTERVAL_SECONDS = 2f;

    /// <summary>
    /// Windows 会话结束确认后的退出通知。只在 WM_ENDSESSION(wParam != 0) 到达时触发，
    /// 不在 WM_QUERYENDSESSION 阶段提前销毁，避免用户取消关机后桌宠处于半退出状态。
    /// </summary>
    public event Action SystemShutdownRequested;

    private void Start()
    {
        if (!PrepareDailyWindow())
        {
            LogError("无法接管启动窗口，保持隐藏并退出");
            enabled = false;
            Application.Quit(1);
            return;
        }

        // 强制相机设置
        ForceCameraSettings();

        if (!Application.isEditor)
        {
            if (!"1".Equals(System.Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT")))
            {
                StartCoroutine(RetryApply());
                if (backgroundRetryInterval > 0f)
                    StartCoroutine(BackgroundRetryLoop());
            }
        }
    }

    /// <summary>
    /// 持续维护桌宠窗口的可见性与置顶层级。
    ///
    /// 外置聊天窗口、系统托盘恢复、显卡/DWM 重置都可能改变 Unity 窗口的
    /// Z 序或让旧句柄失效。这里使用不激活窗口的 SetWindowPos，避免桌宠
    /// 抢走用户当前输入焦点，同时把窗口重新放回最顶层。
    /// </summary>
    private void Update()
    {
#if FX_DAILY && !UNITY_EDITOR
        if (System.Threading.Interlocked.Exchange(ref _dailyCloseRequested, 0) != 0)
        {
            // Leave the native dispatch stack before Unity tears down the overlay.
            UnityEngine.Debug.Log("[M19] Deferred window close.");
            ReleaseDailyHook();
            Application.Quit();
            return;
        }
#endif
        if (System.Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT") == "1") return;
        if (_bootWaiting) return; // the watchdog must not reveal an unpainted surface
        if (Application.isEditor || _suspended || SystemTrayManager.LifeHidden) return;

        float now = Time.unscaledTime;
        if (now < _nextTopMostRefreshRealtime) return;
        _nextTopMostRefreshRealtime = now + TOPMOST_REFRESH_INTERVAL_SECONDS;
        EnsureTopMostAndVisible();
    }

    private void EnsureTopMostAndVisible()
    {
        if (_bootWaiting) return; // never reveal an unpainted boot surface from the watchdog
        if (System.Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT") == "1") return;
        if (_hwnd == IntPtr.Zero || !IsWindow(_hwnd))
        {
            IntPtr newHwnd = FindUnityWindow();
            if (newHwnd == IntPtr.Zero) return;

            _hwnd = newHwnd;
            if (ApplyNow())
                Log($"✅ 窗口句柄失效后已重新恢复置顶 (句柄={_hwnd.ToInt64():X8})");
            return;
        }

        if (!IsWindowVisible(_hwnd))
        {
            ShowWindow(_hwnd, SW_SHOWNA);
            Log("⚠️ 检测到桌宠窗口被隐藏，已恢复显示");
        }

        bool ok = SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        if (!ok)
            LogError($"置顶看门狗 SetWindowPos 失败, error={Marshal.GetLastWin32Error()}");
        else
            _applied = true;
    }

    /// <summary>
    /// 后台定时检测透明窗口状态，失败时自动恢复
    /// DWM 在驱动重置、系统负载高时可能暂时不可用，需持续重试
    /// </summary>
    private System.Collections.IEnumerator BackgroundRetryLoop()
    {
        // 先等初始重试完成
        yield return new WaitForSeconds(backgroundRetryInterval);

        while (backgroundRetryInterval > 0f)
        {
            // 已成功就绪，且窗口句柄有效 → 不需要恢复
            if (_applied && _hwnd != IntPtr.Zero && IsWindow(_hwnd))
            {
                yield return new WaitForSeconds(backgroundRetryInterval);
                continue;
            }

            // 重新查找窗口句柄（可能因为 DWM 重启、快速启动等原因窗口重建了句柄）
            IntPtr newHwnd = FindUnityWindow();
            if (newHwnd != IntPtr.Zero)
            {
                _hwnd = newHwnd;
                bool ok = ApplyNow();
                if (ok)
                {
                    Log($"✅ 后台自动恢复透明窗口成功 (句柄={_hwnd.ToInt64():X8})");
                }
                else
                {
                    Log($"⚠️ 后台自动恢复第尝试失败，{backgroundRetryInterval}s 后重试");
                }
            }
            else
            {
                Log($"⚠️ 后台恢复：未找到 Unity 窗口，{backgroundRetryInterval}s 后重试");
            }

            yield return new WaitForSeconds(backgroundRetryInterval);
        }
    }

    private void ForceCameraSettings()
    {
        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.allowHDR = false;
            cam.allowMSAA = false;
            Log("已强制相机背景为透明黑+关HDR");
        }
    }

    private System.Collections.IEnumerator RetryApply()
    {
        int initialFrames = _bootWaiting ? 1 : startupDelayFrames;
        for (int i = 0; i < initialFrames; i++)
            yield return null;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            Log($"第 {attempt}/{maxRetries} 次尝试...");

            // 每次重试前重新找窗口（窗口可能在延迟后才有正确标题）
            // Keep an adopted hidden boot handle: FindUnityWindow prefers _bootSurface,
            // and for direct launches the pre-hidden handle may have lost WS_VISIBLE.
            if (!_bootWaiting || _hwnd == IntPtr.Zero || !IsWindow(_hwnd))
                _hwnd = FindUnityWindow();

            if (_hwnd != IntPtr.Zero)
            {
                bool ok = ApplyNow(true);
                if (ok)
                {
                    Log($"✅ 第 {attempt} 次尝试成功");
                    yield break;
                }
            }

            // 等待一帧再重试
            yield return null;
        }

        // Fail-safe: never leave the user with an invisible pet stuck off-screen.
        LogError($"❌ 经过 {maxRetries} 次尝试仍无法完成透明窗口设置，安全兜底显示主窗并交由后台重试");
        _bootWaiting = false;
        if (_hwnd != IntPtr.Zero && IsWindow(_hwnd))
        {
            ShowWindow(_hwnd, SW_SHOWNA);
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    private int _startupDelayFrames = 5;
    private int startupDelayFrames => _startupDelayFrames;

    /// <summary>
    /// 是否启用多显示器虚拟桌面模式
    /// </summary>
    public bool isMultiMonitor { get; private set; } = false;

    /// <summary>
    /// 虚拟桌面原点 X（主屏不一定是左起时可能为负）
    /// </summary>
    public int virtualScreenX { get; private set; } = 0;
    public int virtualScreenY { get; private set; } = 0;

    /// <summary>
    /// 主显示器尺寸（始终以 (0,0) 为原点）
    /// </summary>
    public int primaryScreenWidth { get; private set; } = 0;
    public int primaryScreenHeight { get; private set; } = 0;

    /// <summary>
    /// 获取全屏尺寸 — 只在主显示器范围内（多显示器时窗口不跨屏）
    /// 使用 SM_CXSCREEN / SM_CYSCREEN 而非虚拟桌面尺寸，确保 Screen.width/height 始终等于主屏大小，
    /// 所有 UI 组件（悬浮球、气泡、面板等）自然定位正确，无需逐个适配多显示器。
    /// 同时用虚拟桌面指标（SM_CXVIRTUALSCREEN 等）检测是否多屏，供 AI 感知（P4.4）。
    /// </summary>
    private void GetFullScreenSize(out int w, out int h, out int originX, out int originY)
    {
        w = GetSystemMetrics(SM_CXSCREEN);
        h = GetSystemMetrics(SM_CYSCREEN);
        originX = 0;
        originY = 0;

        primaryScreenWidth = w;
        primaryScreenHeight = h;

        // P4.4: 真实多屏检测 — 虚拟桌面尺寸大于主屏则存在多显示器（原点可能为负）
        int virtualW = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int virtualH = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        virtualScreenX = GetSystemMetrics(SM_XVIRTUALSCREEN);
        virtualScreenY = GetSystemMetrics(SM_YVIRTUALSCREEN);

        isMultiMonitor = (virtualW > w || virtualH > h);

        Log($"主屏尺寸: {w}x{h}，虚拟桌面: {virtualW}x{virtualH}，原点: ({virtualScreenX},{virtualScreenY})，多屏: {isMultiMonitor}");
    }

    /// <summary>
    /// 应用透明窗口设置
    /// </summary>
    public bool ApplyNow(bool fromBootRetry = false)
    {
        // While a boot surface is hidden awaiting its first transparent frame, ONLY
        // RetryApply may reveal it. Watchdog / pause-resume / delayed rebuilds must wait.
        if (_bootWaiting && !fromBootRetry) return false;
        if (System.Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT") == "1") return false;
        if (SystemTrayManager.LifeHidden) return false;
        if (_hwnd == IntPtr.Zero)
        {
            LogError("ApplyNow: 窗口句柄为空");
            return false;
        }

        // 验证句柄有效性 — 避免操作 DWM 重启后的失效句柄导致系统崩溃
        if (!IsWindow(_hwnd))
        {
            LogError("ApplyNow: 句柄已失效，跳过");
            _applied = false;
            return false;
        }

        // ★ 整个操作包裹 try-catch：任何 Win32/DWM 操作失败不崩系统
        try
        {

        InstallHitTestHook();

        int screenW, screenH, screenX, screenY;
        GetFullScreenSize(out screenW, out screenH, out screenX, out screenY);

        // 读取窗口标题做诊断
        StringBuilder titleSb = new StringBuilder(256);
        int titleLen = (int)GetWindowTextW(_hwnd, titleSb, titleSb.Capacity);
        string title = titleLen > 0 ? titleSb.ToString().Trim() : "(空标题)";
        Log($"目标窗口: '{title}' ({_hwnd.ToInt64():X8})");

        if (GetWindowRect(_hwnd, out RECT rect))
        {
            _origW = rect.Right - rect.Left;
            _origH = rect.Bottom - rect.Top;
            Log($"原始窗口大小: {_origW}x{_origH}");
        }

        // ---- 步骤1: 设置扩展样式（必须先做！因为 WS_EX_LAYERED 必须存在） ----
        uint exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        Log($"旧扩展样式: 0x{exStyle:X8}");

        exStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TRANSPARENT;
        exStyle &= ~WS_EX_APPWINDOW;
        exStyle |= WS_EX_TOOLWINDOW;

        // A previously embedded Player legitimately has extended style zero.
        // SetWindowLong returns the *old* value. Verify the actual critical bits.
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle);
        const uint required = WS_EX_LAYERED | WS_EX_TRANSPARENT;
        if ((GetWindowLong(_hwnd, GWL_EXSTYLE) & required) != required)
        {
            LogError("窗口缺少透明或穿透样式，取消显示");
            return false;
        }
        else
        {
            Log($"已设置扩展样式: 0x{exStyle:X8}");
        }

        // ---- 步骤2: 移除标题栏和边框 ----
        uint style = GetWindowLong(_hwnd, GWL_STYLE);
        Log($"旧窗口样式: 0x{style:X8}");

        style &= ~STYLE_TO_REMOVE;
        style |= WS_POPUP;

        SetWindowLong(_hwnd, GWL_STYLE, style);
        if ((GetWindowLong(_hwnd, GWL_STYLE) & (STYLE_TO_REMOVE | WS_POPUP)) != WS_POPUP)
        {
            LogError("无法移除启动窗口边框，取消显示");
            return false;
        }
        else
        {
            Log($"已移除标题栏和边框: 0x{style:X8}");
        }

        // ---- 步骤3: 用 SetWindowPos 刷新窗口 ----
        int w = width > 0 ? width : screenW;
        int h = height > 0 ? height : screenH;
#if FX_DAILY && !UNITY_EDITOR
        // Windows can mark a screen-sized topmost host BUSY, even when
        // every pixel is transparent. Only inset the disposable input host.
        // The independent native character surface keeps its original scale.
        bool inset = DailyMotion.Enabled && w == screenW && h == screenH && w > 4;
        if (inset) w -= 3;
#endif

        // Never enlarge an opaque startup window over the desktop.
        MARGINS margins = new MARGINS { cxLeftWidth = -1 };
        uint dwmResult = DwmExtendFrameIntoClientArea(_hwnd, ref margins);
        if (dwmResult != 0)
        {
            LogError($"DwmExtendFrameIntoClientArea 失败, error={dwmResult}");
            return false;
        }
        bool posResult = SetWindowPos(_hwnd, HWND_TOPMOST,
            screenX, screenY, w, h,
            SWP_FRAMECHANGED | SWP_NOACTIVATE);
        if (!posResult)
        {
            int err = Marshal.GetLastWin32Error();
            LogError($"SetWindowPos 失败, error={err}");
            return false;
        }
        else
        {
            Log($"窗口已刷新: {w}x{h}");
        }

        bool wasBootWaiting = _bootWaiting;
        _bootWaiting = false;
        _applied = true;

        // ★ 启动时开启穿透，让桌面点击正常通过。
        SetClickThrough(true);

        // ★ 通知 DragHandler 强制重设穿透缓存
        DragHandler dragHandler = GetComponent<DragHandler>();
        if (dragHandler != null)
            dragHandler.ResetClickState();

        // ★★★ 显示窗口但绝不抢占夜间用户焦点（SW_SHOWNA + SWP_NOACTIVATE）
        ShowWindow(_hwnd, SW_SHOWNA);
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, w, h,
            SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW | SWP_NOACTIVATE);

        Log($"✅ 透明窗口已就绪: {w}x{h}, 句柄={_hwnd.ToInt64():X8}, 标题='{title}'");
        if (wasBootWaiting) Log("[WindowOverlay] 启动首窗已在透明就绪后显示（无白屏交接、无焦点抢占）");
        return true;

        }
        catch (Exception ex)
        {
            LogError($"ApplyNow 异常（已安全捕获，跳过窗口重建）: {ex.GetType().Name}: {ex.Message}");
            _applied = false;
            return false;
        }
    }

    private static IntPtr FindCurrentProductWindow()
    {
        if (string.IsNullOrEmpty(Application.productName)) return IntPtr.Zero;
        IntPtr candidate = FindWindow(null, Application.productName);
        if (candidate == IntPtr.Zero || !IsWindow(candidate)) return IntPtr.Zero;
        GetWindowThreadProcessId(candidate, out uint pid);
        return pid == (uint)Process.GetCurrentProcess().Id ? candidate : IntPtr.Zero;
    }

    /// <summary>
    /// 查找 Unity 主窗口句柄
    /// </summary>
    private IntPtr FindUnityWindow()
    {
        if (StartupWindowGuard.ShieldedChildHandle != IntPtr.Zero && IsWindow(StartupWindowGuard.ShieldedChildHandle))
            return StartupWindowGuard.ShieldedChildHandle;
        if (_bootSurface != IntPtr.Zero && IsWindow(_bootSurface))
        {
            GetWindowThreadProcessId(_bootSurface, out uint owner);
            if (owner == (uint)Process.GetCurrentProcess().Id) return _bootSurface;
        }
        uint currentPid = (uint)Process.GetCurrentProcess().Id;
        string productName = Application.productName;

        Log($"本进程 PID={currentPid}, productName='{productName}'");

        // Unity 启动早期 MainWindowHandle 可能暂时为零，且透明层尚未设为可见；
        // 先按产品标题直查主窗口，避免后续五次尝试都错过初始化窗口。
        if (!string.IsNullOrEmpty(productName))
        {
            IntPtr titled = FindCurrentProductWindow();
            if (titled != IntPtr.Zero && IsWindow(titled) && !IsExternalChatWindow(titled))
            {
                Log($"FindWindow(productName) → {titled.ToInt64():X8}");
                return titled;
            }
        }

        // ★ 方法1: 用 Process.MainWindowHandle — 最简单可靠
        try
        {
            IntPtr mainHwnd = Process.GetCurrentProcess().MainWindowHandle;
            if (mainHwnd != IntPtr.Zero)
            {
                StringBuilder sb = new StringBuilder(256);
                int len = (int)GetWindowTextW(mainHwnd, sb, sb.Capacity);
                string title = len > 0 ? sb.ToString().Trim() : "(空标题)";
                Log($"Process.MainWindowHandle → '{title}' ({mainHwnd.ToInt64():X8})");
                if (IsExternalChatWindow(mainHwnd))
                {
                    Log($"跳过外置对话窗口 ({mainHwnd.ToInt64():X8})，继续查找 Unity 主窗口");
                }
                else if (len > 0)
                {
                    Log($"匹配窗口: '{title}' ({mainHwnd.ToInt64():X8})");
                    return mainHwnd;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Process.MainWindowHandle 失败: {ex.Message}");
        }

        // ★ 方法2: 枚举窗口，但更严格地跳过非主窗口。
        // 冒烟测试会以隐藏窗口方式启动独立进程；此时 Unity 主窗口仍存在，
        // 却不会通过 IsWindowVisible。只把同进程且类名明确为 Unity 的隐藏窗口
        // 作为最后回退，避免误认外置对话窗口或其它内部窗口。
        Log($"回退: 枚举进程窗口...");
        IntPtr found = IntPtr.Zero;
        IntPtr hiddenUnityWindow = IntPtr.Zero;

        EnumWindows((hWnd, lParam) =>
        {
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid != currentPid) return true;

            if (IsExternalChatWindow(hWnd))
            {
                Log($"  跳过外置对话窗口: {hWnd.ToInt64():X8}");
                return true;
            }

            StringBuilder sb = new StringBuilder(256);
            int len = (int)GetWindowTextW(hWnd, sb, sb.Capacity);
            string title = len > 0 ? sb.ToString().Trim() : "(空标题)";
            bool visible = IsWindowVisible(hWnd);

            StringBuilder className = new StringBuilder(256);
            int classLen = GetClassNameW(hWnd, className, className.Capacity);
            string windowClass = classLen > 0 ? className.ToString() : string.Empty;
            Log($"  窗口: {hWnd.ToInt64():X8} 标题='{title}', 类='{windowClass}', 可见={visible}");

            if (!visible)
            {
                if (hiddenUnityWindow == IntPtr.Zero &&
                    windowClass.IndexOf("Unity", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hiddenUnityWindow = hWnd;
                    Log($"  记录隐藏 Unity 主窗口候选: {hWnd.ToInt64():X8}");
                }
                return true;
            }

            if (len > 0 && !string.IsNullOrEmpty(title))
            {
                // 跳过所有已知的内部窗口 — 尤其警惕单字符标题！
                if (title.StartsWith("Unity_") || title.StartsWith("UMP_") ||
                    title.StartsWith("D3D") || title.Contains("GfxPlugin") ||
                    title == "UnityWindowClass" || title == "UnityChildWindow" ||
                    title.Length <= 2)  // ★ 单/双字符标题几乎肯定是内部窗口
                    return true;

                // 优先精确匹配 productName
                if (!string.IsNullOrEmpty(productName) &&
                    title.Equals(productName, StringComparison.OrdinalIgnoreCase))
                {
                    Log($"  → 精确匹配 productName");
                    found = hWnd;
                    return false;
                }

                // 包含 productName
                if (!string.IsNullOrEmpty(productName) &&
                    title.IndexOf(productName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Log($"  → 包含 productName");
                    found = hWnd;
                    return false;
                }

                // 特征匹配 — 必须有明确的关键词
                if (title.Contains("Unity") || title.Contains("Player") ||
                    title.IndexOf("desktop", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Log($"  → 特征匹配");
                    found = hWnd;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero && hiddenUnityWindow != IntPtr.Zero)
        {
            Log($"使用隐藏 Unity 主窗口候选: {hiddenUnityWindow.ToInt64():X8}");
            found = hiddenUnityWindow;
        }

        if (found != IntPtr.Zero)
        {
            StringBuilder sb = new StringBuilder(256);
            int len = (int)GetWindowTextW(found, sb, sb.Capacity);
            Log($"匹配窗口: '{sb.ToString().Trim()}' ({found.ToInt64():X8})");
        }

        return found;
    }

    private static bool IsExternalChatWindow(IntPtr hWnd)
    {
        StringBuilder className = new StringBuilder(256);
        int len = GetClassNameW(hWnd, className, className.Capacity);
        return len > 0 && className.ToString().Equals(EXTERNAL_CHAT_WINDOW_CLASS, StringComparison.Ordinal);
    }

    /// <summary>
    /// 刷新独立窗口层级关系。
    ///
    /// 独立聊天窗口必须保持普通 Windows 窗口等级；桌宠 Live2D 所在的 Unity
    /// 透明层则始终保持 TOPMOST。旧实现会给 Unity 置顶层挖出聊天窗口矩形，
    /// 结果是聊天窗口在该区域反过来压住 Live2D，因此这里不再挖洞。
    /// 黑色透明像素仍会让聊天窗口正常可见，WM_NCHITTEST/WS_EX_TRANSPARENT
    /// 继续负责输入穿透。
    /// </summary>
    public void RefreshExternalWindowHole(bool enabled = true)
    {
        if (_hwnd == IntPtr.Zero || !_applied || _suspended || SystemTrayManager.LifeHidden || !IsWindow(_hwnd)) return;

        // 兼容旧版本运行时可能已经设置过的 region：进入/退出外置模式都清掉。
        if (_externalHoleApplied || !enabled)
        {
            SetWindowRgn(_hwnd, IntPtr.Zero, true);
            _externalHoleApplied = false;
        }

        // 再次明确声明 Unity 桌宠层为 TOPMOST。独立聊天窗口不调用 TOPMOST，
        // 因此它仍是普通窗口，但 Live2D 永远位于普通窗口之上。
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void SetClickThrough(bool enabled)
    {
        if (_hwnd == IntPtr.Zero || !_applied || _suspended) return;
        // ★★★ 运行时句柄有效性验证：睡眠唤醒后句柄可能已失效（DWM 重启），
        //     操作失效句柄可致 DWM 崩溃进而系统重启。
        if (!IsWindow(_hwnd))
        {
            UnityEngine.Debug.LogWarning("[WindowOverlay] SetClickThrough: 句柄已失效，跳过");
            _applied = false;
            _hwnd = IntPtr.Zero;
            return;
        }
        // ★ 睡眠后不再调 SetWindowLong/SetWindowPos — DWM 可能未就绪，操作失效句柄可致系统崩溃
        uint ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        if (enabled) ex |= WS_EX_TRANSPARENT;
        else ex &= ~WS_EX_TRANSPARENT;
        SetWindowLong(_hwnd, GWL_EXSTYLE, ex);
        clickThrough = enabled;

        // ★★★ 关键：SetWindowLong 改完 WS_EX_TRANSPARENT 后，DWM 可能不会立即重新命中测试。
        //     连续两次 SetWindowPos 强制 DWM 刷新窗口区域和命中测试状态。
        //     第一次刷帧，第二次确保生效（有用户反馈单次 SWP_FRAMECHANGED 在某些 Win11 版本不够）。
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    /// <summary>
    /// 请求透明 Unity 窗口尽快派发一次重绘事件。
    /// 透明窗口在没有鼠标/窗口消息时可能停留在上一帧，测试截图和外置 RT 需要显式唤醒。
    /// </summary>
    public bool RequestRepaint()
    {
        if (_suspended) return false;
        IntPtr hwnd = _hwnd;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            try { hwnd = Process.GetCurrentProcess().MainWindowHandle; }
            catch { hwnd = IntPtr.Zero; }
        }
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            hwnd = FindCurrentProductWindow();
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        InvalidateRect(hwnd, IntPtr.Zero, false);
        UpdateWindow(hwnd);
        return true;
    }

    /// <summary>
    /// 读取屏幕上的指定区域，返回 Unity Texture2D 可消费的 BGRA 原始像素。
    /// 仅作为透明窗口 backbuffer 不可读时的面板区域兜底，不读取整桌面。
    /// </summary>
    public static bool TryCaptureScreenRegion(int x, int y, int width, int height, out byte[] bgra)
    {
        bgra = null;
        if (width <= 0 || height <= 0) return false;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        IntPtr memoryDc = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            memoryDc = CreateCompatibleDC(screenDc);
            bitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (memoryDc == IntPtr.Zero || bitmap == IntPtr.Zero) return false;
            oldBitmap = SelectObject(memoryDc, bitmap);
            if (oldBitmap == IntPtr.Zero) return false;
            if (!BitBlt(memoryDc, 0, 0, width, height, screenDc, x, y, SRCCOPY)) return false;

            bgra = new byte[width * height * 4];
            BITMAPINFO info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                    biWidth = width,
                    biHeight = height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                    biSizeImage = (uint)bgra.Length
                }
            };
            int lines = GetDIBits(memoryDc, bitmap, 0, (uint)height, bgra, ref info, DIB_RGB_COLORS);
            if (lines != height)
            {
                bgra = null;
                return false;
            }
            return true;
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && memoryDc != IntPtr.Zero)
                SelectObject(memoryDc, oldBitmap);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>
    /// 从 Unity 窗口自身取图并裁剪面板区域。透明/分层窗口通过桌面 DC 回读时，
    /// Windows 可能只返回其下方窗口；PrintWindow 能优先读取窗口自己的绘制结果。
    /// 坐标原点为窗口左上角，输出仍保持 GetDIBits 的底部向上 BGRA 排列。
    /// </summary>
    public static bool TryCaptureWindowRegion(IntPtr hwnd, int x, int y, int width, int height, out byte[] bgra)
    {
        bgra = null;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || width <= 0 || height <= 0) return false;
        RECT rect;
        if (!GetWindowRect(hwnd, out rect)) return false;
        int fullWidth = rect.Right - rect.Left;
        int fullHeight = rect.Bottom - rect.Top;
        if (fullWidth <= 0 || fullHeight <= 0 || x < 0 || y < 0 || x + width > fullWidth || y + height > fullHeight)
            return false;

        IntPtr windowDc = GetWindowDC(hwnd);
        IntPtr memoryDc = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            if (windowDc == IntPtr.Zero) return false;
            memoryDc = CreateCompatibleDC(windowDc);
            bitmap = CreateCompatibleBitmap(windowDc, fullWidth, fullHeight);
            if (memoryDc == IntPtr.Zero || bitmap == IntPtr.Zero) return false;
            oldBitmap = SelectObject(memoryDc, bitmap);
            if (oldBitmap == IntPtr.Zero) return false;

            bool captured = PrintWindow(hwnd, memoryDc, 2u);
            if (!captured) captured = BitBlt(memoryDc, 0, 0, fullWidth, fullHeight, windowDc, 0, 0, SRCCOPY);
            if (!captured) return false;

            byte[] fullBgra = new byte[fullWidth * fullHeight * 4];
            BITMAPINFO info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                    biWidth = fullWidth,
                    biHeight = fullHeight,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                    biSizeImage = (uint)fullBgra.Length
                }
            };
            int lines = GetDIBits(memoryDc, bitmap, 0, (uint)fullHeight, fullBgra, ref info, DIB_RGB_COLORS);
            if (lines != fullHeight) return false;

            bgra = new byte[width * height * 4];
            int rowBytes = width * 4;
            for (int row = 0; row < height; row++)
            {
                int sourceRow = fullHeight - y - height + row;
                Buffer.BlockCopy(fullBgra, (sourceRow * fullWidth + x) * 4, bgra, row * rowBytes, rowBytes);
            }
            return true;
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && memoryDc != IntPtr.Zero) SelectObject(memoryDc, oldBitmap);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
            ReleaseDC(hwnd, windowDc);
        }
    }

    public bool TryGetWindowBounds(out int x, out int y, out int width, out int height)
    {
        x = 0;
        y = 0;
        width = 0;
        height = 0;
        IntPtr hwnd = _hwnd;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            try { hwnd = Process.GetCurrentProcess().MainWindowHandle; }
            catch { hwnd = IntPtr.Zero; }
        }
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            hwnd = FindCurrentProductWindow();
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) hwnd = FindUnityWindow();
        RECT rect;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !GetWindowRect(hwnd, out rect)) return false;
        x = rect.Left;
        y = rect.Top;
        width = Mathf.Max(1, rect.Right - rect.Left);
        height = Mathf.Max(1, rect.Bottom - rect.Top);
        return true;
    }

    /// <summary>
    /// 给 Unity 全屏透明层安装最小命中测试代理。
    /// WS_EX_TRANSPARENT 主要影响绘制顺序，不保证跨线程窗口的鼠标命中；
    /// 外置窗口是独立线程，返回 HTTRANSPARENT 才能稳定把非宠物区域交给下层窗口。
    /// </summary>
    private void InstallHitTestHook()
    {
#if FX_DAILY && !UNITY_EDITOR
        if (_dailyClosing) return;
#endif
        if (_hwnd == IntPtr.Zero || _hookedHwnd == _hwnd || !IsWindow(_hwnd)) return;
        _windowProcDelegate = WindowProc;
        IntPtr previous = SetWindowLongPtrCompat(_hwnd, GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_windowProcDelegate));
        if (previous == IntPtr.Zero)
        {
            LogError($"安装透明层命中代理失败, error={Marshal.GetLastWin32Error()}");
            return;
        }
        _originalWndProc = previous;
        _hookedHwnd = _hwnd;
        Log("已安装透明层 WM_NCHITTEST 代理");
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
#if FX_DAILY && !UNITY_EDITOR
        // Do not destroy the HWND while USER32 is still inside our managed hook.
        if (msg == 0x0010 && hWnd == _hookedHwnd && !_dailyClosing && R32Daily.Enabled)
        {
            System.Threading.Interlocked.Exchange(ref _dailyCloseRequested, 1);
            return IntPtr.Zero;
        }
#endif
        if (msg == WM_NCHITTEST && clickThrough)
            return new IntPtr(HTTRANSPARENT);
        // 系统关机/注销前 Windows 会先询问所有顶层窗口。必须明确同意，
        // 否则无边框/透明窗口的自定义 WndProc 可能让会话结束流程等待超时。
        if (msg == WM_QUERYENDSESSION)
            return new IntPtr(1);

        // WM_ENDSESSION 表示关机/注销已确认。Unity 通常随后会触发
        // OnApplicationQuit，但这里额外通知统一退出链，覆盖透明窗口/托盘场景
        // 下 OnApplicationQuit 来不及进入的情况。
        if (msg == WM_ENDSESSION && wParam != IntPtr.Zero)
            NotifySystemShutdown();
        if (_originalWndProc != IntPtr.Zero)
            return CallWindowProcW(_originalWndProc, hWnd, msg, wParam, lParam);
        return IntPtr.Zero;
    }

    private void NotifySystemShutdown()
    {
        if (Interlocked.Exchange(ref _systemShutdownNotified, 1) != 0)
            return;

        try
        {
            UnityEngine.Debug.Log("[WindowOverlay] 收到 Windows 会话结束通知，进入优雅退出链");
            SystemShutdownRequested?.Invoke();
        }
        catch (Exception ex)
        {
            UnityEngine.Debug.LogError($"[WindowOverlay] 系统关机退出通知处理失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 系统挂起（睡眠/Sleep）时标记，阻止危险 Win32 调用。
    /// 唤醒后延迟重建窗口透明设置（避免 DWM/GPU 未恢复时直接操作导致系统崩溃）。
    /// </summary>
    private void OnApplicationPause(bool pause)
    {
        if (pause)
        {
            _suspended = true;
            UnityEngine.Debug.Log("[WindowOverlay] ⏸ 系统挂起（睡眠），暂停 Win32 操作");
        }
        else
        {
            UnityEngine.Debug.Log("[WindowOverlay] ▶ 系统唤醒（OnApplicationPause），延迟2s重建窗口");

            // ★ 安全模式检查：连续异常后延迟恢复 DWM，避免唤醒阶段直接操作 GPU
            if (UnityEngine.PlayerPrefs.GetString("_skip_dwm_rebuild", "") == "1")
            {
                // 安全模式也必须走延迟重建。睡眠/显卡恢复后，分层窗口可能
                // 保留 alpha=0；直接 return 会导致进程还在但桌宠完全不可见。
                UnityEngine.Debug.Log("[WindowOverlay] 🛡 安全模式：延迟恢复 DWM 玻璃层（唤醒）");
            }

            // ★ 不立即恢复，走延迟重建路径（与 OnResumeFromSleep 一致）
            //   保持 _suspended=true 防止 SetClickThrough 等在 DWM 未就绪时调用 Win32 API
            RebuildAfterDelay();
        }
    }

    /// <summary>
    /// 延迟 2 秒重建窗口设置（DWM 玻璃层 + 样式），等待 DWM/GPU 驱动完全恢复。
    /// 重建完成后恢复 _suspended = false，允许正常 Win32 调用。
    /// _rebuildPending 防止并发调度双重重建。
    /// </summary>
    private void RebuildAfterDelay()
    {
        if (_rebuildPending)
        {
            UnityEngine.Debug.Log("[WindowOverlay] 延迟重建已在调度中，跳过重复请求");
            return;
        }
        _rebuildPending = true;

        if (_hwnd != IntPtr.Zero)
        {
            RunAfterDelay(2f, () =>
            {
                _rebuildPending = false;
                if (_hwnd == IntPtr.Zero) return;
                UnityEngine.Debug.Log("[WindowOverlay] 延迟重建：验证窗口句柄");
                if (!IsWindow(_hwnd))
                {
                    _hwnd = FindUnityWindow();
                    if (_hwnd == IntPtr.Zero)
                    {
                        UnityEngine.Debug.LogError("[WindowOverlay] 重建时无法找到窗口");
                        _applied = false;
                        _suspended = false;
                        return;
                    }
                }
                ApplyNow(); // 重建 DWM 玻璃层
                _suspended = false;

                // ★ 恢复 DesktopPet 运行（只恢复暂停，不强制重置落地状态）
                //   注意：DesktopPet.OnApplicationPause(false) 或 OnResumeFromSleep
                //   已经（或即将）处理 onGround=false 和行走任务链。
                //   这里如果强制 onGround=false 会打断已经开始的行走，导致唤醒后不走动。
                DesktopPet pet = GetComponent<DesktopPet>();
                if (pet != null)
                {
                    pet.isPaused = false;
                    UnityEngine.Debug.Log("[WindowOverlay] ✅ 已恢复 DesktopPet 运行");
                }

                UnityEngine.Debug.Log("[WindowOverlay] ✅ 唤醒恢复完成，Win32 调用已恢复");
            });
        }
        else
        {
            _rebuildPending = false;
            _applied = false;
            _suspended = false;
        }
    }

    /// <summary>
    /// 外部调用的唤醒恢复入口（由时间间隙检测触发，弥补 OnApplicationPause 不可靠问题）。
    /// 委托给 RebuildAfterDelay 做延迟重建。
    /// </summary>
    public void OnResumeFromSleep()
    {
        if (!_suspended) return; // 可能已被 OnApplicationPause 处理过

        // ★ 安全模式：延迟恢复 DWM 玻璃层，不让分层窗口停留在全透明状态
        if (UnityEngine.PlayerPrefs.GetString("_skip_dwm_rebuild", "") == "1")
        {
            // 安全模式只调整重建时序，不跳过重建本身，避免透明层失效。
            UnityEngine.Debug.Log("[WindowOverlay] 🛡 安全模式：延迟恢复 DWM 玻璃层");
        }

        UnityEngine.Debug.Log("[WindowOverlay] ▶ 时间间隙触发唤醒恢复，委托 RebuildAfterDelay");
        RebuildAfterDelay();
    }

    /// <summary>
    /// 协程延迟执行（Unity 主线程安全）
    /// </summary>
    private void RunAfterDelay(float seconds, Action action)
    {
        StartCoroutine(_DelayedAction(seconds, action));
    }

    private System.Collections.IEnumerator _DelayedAction(float seconds, Action action)
    {
        yield return new UnityEngine.WaitForSecondsRealtime(seconds);
        action?.Invoke();
    }

    private void Log(string msg)
    {
        if (debugLog)
            UnityEngine.Debug.Log($"[WindowOverlay] {msg}");
    }

    private void LogError(string msg)
    {
        UnityEngine.Debug.LogError($"[WindowOverlay] {msg}");
    }
}
