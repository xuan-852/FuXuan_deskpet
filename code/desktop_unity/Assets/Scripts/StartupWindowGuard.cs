using System;
using System.Collections;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// In-process native boot shield for direct DesktopPet.exe launches on the Unity MAIN thread.
/// Rationale: Unity graphics-device init recreates/resets the top-level UnityWndClass around
/// ~0.7s, wiping early layered styles and showing ~1s of full-screen white (pixel-verified).
/// Parenting the main window into a never-shown HWND makes it physically uncomposable by DWM
/// regardless of Unity re-showing or re-styling it. All calls run on Unity's main thread (which
/// already pumps thread messages every frame), avoiding cross-thread SetParent deadlocks.
/// Reveal happens after two real WaitForEndOfFrame passes with alpha=0 camera clear, detaching
/// to top-level borderless DWM-transparent WS_POPUP and showing with SW_SHOWNA (no focus steal).
/// QuietStart (FX_BOOT_PARENT) and Probe builds skip this path. Escape: FU_XUAN_NO_BOOT_HIDE=1.
/// </summary>
internal static class StartupWindowGuard
{
    internal static IntPtr ShieldedChildHandle = IntPtr.Zero;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private const uint WS_POPUP = 0x80000000u;
    private const uint WS_VISIBLE = 0x10000000u;
    private const uint WS_CHILD = 0x40000000u;
    private const uint STYLE_TO_REMOVE = 0x00C00000u | 0x00040000u | 0x00080000u | 0x00020000u | 0x00010000u;
    private const uint WS_EX_LAYERED = 0x00080000u;
    private const uint WS_EX_TRANSPARENT = 0x00000020u;
    private const uint WS_EX_TOPMOST = 0x00000008u;
    private const uint WS_EX_TOOLWINDOW = 0x00000080u;
    private const uint WS_EX_NOACTIVATE = 0x08000000u;
    private const uint WS_EX_APPWINDOW = 0x00040000u;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const string ParentClassName = "FuXuanInProcessBootShieldParent";

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int cxLeftWidth, cxRightWidth, cyTopHeight, cyBottomHeight; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style;
        public WndProc lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string lpClassName, string lpWindowName, uint style, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern uint GetWindowLongW(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern uint SetWindowLongW(IntPtr hWnd, int nIndex, uint dwNewLong);
    [DllImport("dwmapi.dll")] private static extern uint DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandleW(string lpModuleName);

    private static IntPtr s_parentHwnd;
    private static WndProc s_parentProc;
    private static bool s_revealed;
    private static bool s_loggedAttach;

    private static bool ShouldShield()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FX_BOOT_PARENT"))) return false;
        if (Environment.GetEnvironmentVariable("FU_XUAN_NO_BOOT_HIDE") == "1") return false;
        if ((Application.productName ?? "").IndexOf("Probe", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        // 独立洞天壁纸 Player 需要自行接管桌面 WorkerW 子窗口层级，跳过浮窗遮罩的 WS_EX_LAYERED/玻璃边距注入
        if ((Application.productName ?? "").IndexOf("DongtianWallpaper", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    private static void ShieldAfterAssemblies()
    {
        if (!ShouldShield() || s_revealed) return;
        EnsureHiddenParent();
        AttachMainWindowToShield();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ShieldBeforeScene()
    {
        if (!ShouldShield() || s_revealed) return;
        EnsureHiddenParent();
        AttachMainWindowToShield();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void SpawnRevealRunner()
    {
        if (!ShouldShield() || s_revealed || s_parentHwnd == IntPtr.Zero) return;
        AttachMainWindowToShield();
        if (ShieldedChildHandle == IntPtr.Zero) return;
        var go = new GameObject("FuXuanStartupShieldRevealRunner");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.AddComponent<StartupShieldRevealRunner>();
    }

    private static void EnsureHiddenParent()
    {
        if (s_parentHwnd != IntPtr.Zero) return;
        s_parentProc = (hWnd, msg, wParam, lParam) => DefWindowProcW(hWnd, msg, wParam, lParam);
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX)),
            lpfnWndProc = s_parentProc,
            hInstance = GetModuleHandleW(null),
            lpszClassName = ParentClassName,
        };
        RegisterClassExW(ref wc);
        int screenW = GetSystemMetrics(0), screenH = GetSystemMetrics(1);
        s_parentHwnd = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, ParentClassName, "fu-shield",
            WS_POPUP /* never WS_VISIBLE */, 0, 0, Math.Max(64, screenW - 3), Math.Max(64, screenH),
            IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
    }

    private static IntPtr FindOwnTopLevelUnityWindow()
    {
        uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out uint owner);
            if (owner != myPid) return true;
            if ((GetWindowLongW(hWnd, GWL_STYLE) & WS_CHILD) != 0) return true;
            var cls = new StringBuilder(64);
            GetClassNameW(hWnd, cls, cls.Capacity);
            if (cls.ToString() == "UnityWndClass")
            {
                GetWindowRect(hWnd, out RECT r);
                if (r.Right - r.Left >= 200) { found = hWnd; return false; }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static void AttachMainWindowToShield()
    {
        if (s_revealed || s_parentHwnd == IntPtr.Zero) return;
        IntPtr child = ShieldedChildHandle != IntPtr.Zero && GetParent(ShieldedChildHandle) == s_parentHwnd
            ? ShieldedChildHandle : FindOwnTopLevelUnityWindow();
        if (child == IntPtr.Zero) return;

        ShowWindow(child, 0);
        if (GetParent(child) != s_parentHwnd) SetParent(child, s_parentHwnd);
        uint style = GetWindowLongW(child, GWL_STYLE);
        SetWindowLongW(child, GWL_STYLE, (style & ~WS_VISIBLE & ~WS_POPUP) | WS_CHILD);
        SetWindowPos(child, IntPtr.Zero, 0, 0, GetSystemMetrics(0), GetSystemMetrics(1),
            0x0004u | 0x0010u | 0x0080u | 0x0020u); // NOZORDER|NOACTIVATE|HIDEWINDOW|FRAMECHANGED
        ShowWindow(child, 0);
        ShieldedChildHandle = child;
        if (!s_loggedAttach)
        {
            s_loggedAttach = true;
            Debug.Log("[WindowOverlay] 启动遮罩已隐藏主窗（进程内隐藏父窗接管）");
        }
    }

    internal static void RevealShieldedWindowOnMainThread()
    {
        if (s_revealed) return;
        s_revealed = true;
        IntPtr child = ShieldedChildHandle;
        int screenW = GetSystemMetrics(0), screenH = GetSystemMetrics(1);

        if (child != IntPtr.Zero)
        {
            ShowWindow(child, 0);
            SetParent(child, IntPtr.Zero);
            uint exStyle = GetWindowLongW(child, GWL_EXSTYLE);
            exStyle = (exStyle & ~WS_EX_APPWINDOW) | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
            SetWindowLongW(child, GWL_EXSTYLE, exStyle);
            uint style = GetWindowLongW(child, GWL_STYLE);
            SetWindowLongW(child, GWL_STYLE, (style & ~(WS_VISIBLE | WS_CHILD | STYLE_TO_REMOVE)) | WS_POPUP);

            var margins = new MARGINS { cxLeftWidth = -1 };
            DwmExtendFrameIntoClientArea(child, ref margins);
            SetWindowPos(child, HWND_TOPMOST, 0, 0, screenW - 3, screenH,
                0x0020u | 0x0010u | 0x0080u); // FRAMECHANGED|NOACTIVATE|HIDEWINDOW
            ShowWindow(child, 8); // SW_SHOWNA
            SetWindowPos(child, HWND_TOPMOST, 0, 0, screenW - 3, screenH,
                0x0001u | 0x0002u | 0x0010u | 0x0040u); // NOMOVE|NOSIZE|NOACTIVATE|SHOWWINDOW
        }
        if (s_parentHwnd != IntPtr.Zero)
        {
            DestroyWindow(s_parentHwnd);
            s_parentHwnd = IntPtr.Zero;
        }
        ShieldedChildHandle = IntPtr.Zero;
        Debug.Log("[WindowOverlay] 启动首窗已在透明就绪后显示（无白屏交接、无焦点抢占）");
    }
#else
    internal static void RevealShieldedWindowOnMainThread() { }
#endif
}

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
internal sealed class StartupShieldRevealRunner : MonoBehaviour
{
    private float _startRealtime;

    private void Awake() => _startRealtime = Time.realtimeSinceStartup;

    private IEnumerator Start()
    {
        // Render two real frames with alpha=0 camera clear before revealing.
        for (int i = 0; i < 2; i++)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.allowHDR = false;
                cam.allowMSAA = false;
            }
            yield return new WaitForEndOfFrame();
        }
        StartupWindowGuard.RevealShieldedWindowOnMainThread();
        Destroy(gameObject);
    }

    private void Update()
    {
        // Fail-safe: never leave user with an invisible pet if frame pipeline stalls.
        if (Time.realtimeSinceStartup - _startRealtime > 5f)
        {
            StartupWindowGuard.RevealShieldedWindowOnMainThread();
            Destroy(gameObject);
        }
    }
}
#endif
