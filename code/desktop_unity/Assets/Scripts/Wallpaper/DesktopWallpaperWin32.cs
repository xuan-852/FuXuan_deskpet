using System;
using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;

namespace FuXuan.Wallpaper
{
    /// <summary>
    /// Windows 桌面壁纸窗口宿主：把独立壁纸 Player 挂到桌面图标层（WorkerW / DefView）之下，
    /// 鼠标穿透、无任务栏图标、不抢焦点、不强制置顶；可随时无损还原为普通预览窗口。
    /// </summary>
    public static class DesktopWallpaperWin32
    {
        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;

        private const long WS_POPUP = 0x80000000L;
        private const long WS_CAPTION = 0x00C00000L;
        private const long WS_THICKFRAME = 0x00040000L;
        private const long WS_OVERLAPPEDWINDOW = 0x00CF0000L;

        private const long WS_EX_TOOLWINDOW = 0x00000080L;
        private const long WS_EX_NOACTIVATE = 0x08000000L;
        private const long WS_EX_TRANSPARENT = 0x00000020L;
        private const long WS_EX_LAYERED = 0x00080000L;
        private const long WS_EX_APPWINDOW = 0x00040000L;
        private const long WS_EX_TOPMOST = 0x00000008L;

        private static readonly IntPtr HWND_TOP = IntPtr.Zero;
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_FRAMECHANGED = 0x0020;

        private const int SW_SHOW = 5;
        private const int SW_HIDE = 0;
        private const uint SMTO_NORMAL = 0x0000;
        private const uint WM_SYSCOMMAND = 0x0112;
        private const uint SC_CLOSE = 0xF060;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string windowName);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc enumProc, IntPtr lParam);

        private static IntPtr s_cachedOwnHwnd = IntPtr.Zero;

        private static bool OwnsWindowByPid(IntPtr h, uint pid)
        {
            if (h == IntPtr.Zero || !IsWindow(h)) return false;
            uint p;
            GetWindowThreadProcessId(h, out p);
            return p == pid;
        }

        public static IntPtr FindOwnMainWindow()
        {
            if (!IsWindows()) return IntPtr.Zero;
            uint pid = (uint)Process.GetCurrentProcess().Id;

            // 1. 已缓存句柄（即使挂到 WorkerW 下成为子窗口也依然有效）
            if (OwnsWindowByPid(s_cachedOwnHwnd, pid))
            {
                StringBuilder csb = new StringBuilder(64);
                GetClassName(s_cachedOwnHwnd, csb, csb.Capacity);
                if (csb.ToString() == "UnityWndClass") return s_cachedOwnHwnd;
            }

            // 2. 首次优先取 Unity 主窗口类名句柄
            IntPtr found = IntPtr.Zero;
            long bestArea = 0;
            EnumWindows((h, l) =>
            {
                if (OwnsWindowByPid(h, pid) && IsWindowVisible(h))
                {
                    StringBuilder sb = new StringBuilder(64);
                    GetClassName(h, sb, sb.Capacity);
                    RECT r; GetWindowRect(h, out r);
                    long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                    if (sb.ToString() == "UnityWndClass" && area > bestArea) { bestArea = area; found = h; }
                }
                return true;
            }, IntPtr.Zero);

            if (found == IntPtr.Zero)
            {
                EnumChildWindows(GetDesktopWindow(), (h, l) =>
                {
                    if (OwnsWindowByPid(h, pid))
                    {
                        StringBuilder sb = new StringBuilder(64);
                        GetClassName(h, sb, sb.Capacity);
                        if (sb.ToString() == "UnityWndClass") { found = h; return false; }
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (found != IntPtr.Zero) s_cachedOwnHwnd = found;
            return found;
        }

        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        private static bool IsUsableWallpaperWorker(IntPtr h)
        {
            if (!IsWindowVisible(h) || FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return false;
            RECT cr; GetClientRect(h, out cr);
            return cr.Right >= 800 && cr.Bottom >= 600;
        }

        private static bool s_sentWorkerWSpawnMsg;

        public static IntPtr FindWallpaperWorkerW()
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman == IntPtr.Zero) return IntPtr.Zero;
            if (!s_sentWorkerWSpawnMsg)
            {
                // 0x052C 只需发一次促使 Progman 准备壁纸 WorkerW；频繁发送会导致系统不断派生新 WorkerW。
                s_sentWorkerWSpawnMsg = true;
                IntPtr res;
                SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out res);
                SendMessageTimeout(progman, 0x052C, new IntPtr(1), IntPtr.Zero, SMTO_NORMAL, 1000, out res);
            }

            // 1. 优先查 Progman 的子级 WorkerW（Windows 11 + Wallpaper Engine 真实壁纸 WorkerW 位于此处）
            IntPtr worker = IntPtr.Zero;
            EnumChildWindows(progman, (h, l) =>
            {
                StringBuilder sb = new StringBuilder(32);
                GetClassName(h, sb, sb.Capacity);
                if (sb.ToString() == "WorkerW" && IsUsableWallpaperWorker(h)) { worker = h; return false; }
                return true;
            }, IntPtr.Zero);
            if (worker != IntPtr.Zero) return worker;

            // 2. 顶层可见全屏 WorkerW
            EnumWindows((h, l) =>
            {
                StringBuilder sb = new StringBuilder(32);
                GetClassName(h, sb, sb.Capacity);
                if (sb.ToString() == "WorkerW" && IsUsableWallpaperWorker(h)) { worker = h; return false; }
                return true;
            }, IntPtr.Zero);
            if (worker != IntPtr.Zero) return worker;

            // 3. 无独立 WorkerW 时回退到 Progman 并置于图标层之下
            return progman;
        }

        private static bool IsProgmanHwnd(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(32);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString() == "Progman";
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);
        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS { public int cxLeftWidth, cxRightWidth, cyTopHeight, cyBottomHeight; }

        private const long WS_CHILD = 0x40000000L;
        private const long WS_VISIBLE = 0x10000000L;
        private const long WS_CLIPSIBLINGS = 0x04000000L;

        // 0=workerw-plain(无TRANSPARENT) 1=workerw-trans 2=progman-below-defview(无TRANSPARENT) 3=progman-below-defview-trans
        public static int AttachMode = 0;

        public static void SetAttachModeByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            switch (name.Trim().ToLowerInvariant())
            {
                case "workerw-plain": AttachMode = 0; break;
                case "workerw-trans": AttachMode = 1; break;
                case "progman-below-defview": AttachMode = 2; break;
                case "progman-below-defview-trans": AttachMode = 3; break;
            }
        }

        private static IntPtr FindDefView()
        {
            IntPtr progman = FindWindow("Progman", null);
            return progman != IntPtr.Zero ? FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
        }

        public static void EnsureDesktopWallpaperStyle(IntPtr hwnd, IntPtr container, bool handFocusToDesktop)
        {
            if (!IsWindows() || hwnd == IntPtr.Zero) return;
            if (container == IntPtr.Zero)
            {
                container = (AttachMode == 2 || AttachMode == 3) ? FindWindow("Progman", null) : FindWallpaperWorkerW();
            }

            bool transparentEx = (AttachMode == 1 || AttachMode == 3);
            long style = GetWindowLongPtr(hwnd, GWL_STYLE);
            long wantStyle = (style & (WS_VISIBLE | WS_CLIPSIBLINGS)) | WS_CHILD;
            if (style != wantStyle)
            {
                SetWindowLongPtr(hwnd, GWL_STYLE, wantStyle);
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }

            if (GetParent(hwnd) != container)
            {
                SetParent(hwnd, container);
            }

            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            long wantEx = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | (transparentEx ? WS_EX_TRANSPARENT : 0);
            if (ex != wantEx) SetWindowLongPtr(hwnd, GWL_EXSTYLE, wantEx);

            // 清掉任何遗留的玻璃框边距与图层化缓存，确保 D3D 交换链按普通不透明子窗口合成
            var zeroMargins = new MARGINS { cxLeftWidth = 0, cxRightWidth = 0, cyTopHeight = 0, cyBottomHeight = 0 };
            DwmExtendFrameIntoClientArea(hwnd, ref zeroMargins);

            RECT pcr; GetClientRect(container, out pcr);
            int sw = MathfMax(640, pcr.Right), sh = MathfMax(480, pcr.Bottom);

            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (transparentEx) SetWindowLongPtr(hwnd, GWL_EXSTYLE, wantEx);

            if (IsProgmanHwnd(container))
            {
                if (AttachMode == 2 || AttachMode == 3)
                {
                    IntPtr dv = FindDefView();
                    IntPtr after = dv != IntPtr.Zero ? dv : HWND_BOTTOM;
                    SetWindowPos(hwnd, after, 0, 0, sw, sh, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
                }
                else
                {
                    SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, sw, sh, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
                }
            }
            else
            {
                SetWindowPos(hwnd, HWND_TOP, 0, 0, sw, sh, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
            }

            // 仅在首次挂载时做一次不抢焦点的 hide/show 以重建 DWM 窗口节点（看门狗每 0.5s 不闪窗）
            if (handFocusToDesktop)
            {
                ShowWindow(hwnd, 0); // SW_HIDE
                ShowWindow(hwnd, 4); // SW_SHOWNOACTIVATE
            }

            IntPtr fg = GetForegroundWindow();
            if (handFocusToDesktop && fg == hwnd)
            {
                SetForegroundWindow(container);
            }
        }

        public static bool AttachAsDesktopWallpaper(IntPtr hwnd, out string info)
        {
            info = "";
            if (!IsWindows() || hwnd == IntPtr.Zero) { info = "窗口句柄无效"; return false; }
            IntPtr worker = (AttachMode == 2 || AttachMode == 3) ? FindWindow("Progman", null) : FindWallpaperWorkerW();
            EnsureDesktopWallpaperStyle(hwnd, worker, true);

            IntPtr nowPar = GetParent(hwnd);
            RECT cr; GetClientRect(hwnd, out cr);
            StringBuilder sb = new StringBuilder(32);
            if (nowPar != IntPtr.Zero) GetClassName(nowPar, sb, sb.Capacity);
            long exNow = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            info = "desktop attached container=" + worker.ToString("X") + " nowParent=" + nowPar.ToString("X") +
                   "(" + sb.ToString() + ") ourClient=" + cr.Right + "x" + cr.Bottom +
                   " exstyle=" + exNow.ToString("X") + " visible=" + IsWindowVisible(hwnd);
            return nowPar == worker && IsWindowVisible(hwnd);
        }

        public static void DetachToWindow(IntPtr hwnd, int width, int height, bool topmost)
        {
            if (!IsWindows() || hwnd == IntPtr.Zero) return;
            // 先切回 WS_POPUP 顶层窗口样式再 SetParent(NULL)，避免父窗口被当成 owner 留在桌面子树
            long s0 = GetWindowLongPtr(hwnd, GWL_STYLE);
            SetWindowLongPtr(hwnd, GWL_STYLE, (s0 & ~WS_CHILD) | WS_POPUP);
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            SetParent(hwnd, IntPtr.Zero);

            long style = GetWindowLongPtr(hwnd, GWL_STYLE);
            style &= ~(WS_CHILD | WS_POPUP);
            style |= WS_OVERLAPPEDWINDOW;
            SetWindowLongPtr(hwnd, GWL_STYLE, style);

            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            ex &= ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_LAYERED);
            ex |= WS_EX_APPWINDOW;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, ex);

            int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
            int x = MathfMax(0, (sw - width) / 2), y = MathfMax(0, (sh - height) / 2);
            ShowWindow(hwnd, SW_SHOW);
            SetWindowPos(hwnd, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, x, y, width, height, SWP_SHOWWINDOW | SWP_FRAMECHANGED);
            SetForegroundWindow(hwnd);
        }

        public static void ConfigurePreviewWindow(IntPtr hwnd, int width, int height, bool borderlessFullScreen)
        {
            if (!IsWindows() || hwnd == IntPtr.Zero) return;
            if (GetParent(hwnd) != IntPtr.Zero)
            {
                long s0 = GetWindowLongPtr(hwnd, GWL_STYLE);
                SetWindowLongPtr(hwnd, GWL_STYLE, (s0 & ~WS_CHILD) | WS_POPUP);
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                SetParent(hwnd, IntPtr.Zero);
            }
            long ex = GetWindowLongPtr(hwnd, (int)GWL_EXSTYLE);
            ex &= ~(WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TOOLWINDOW);
            ex |= WS_EX_APPWINDOW;
            SetWindowLongPtr(hwnd, (int)GWL_EXSTYLE, ex);
            long style = GetWindowLongPtr(hwnd, (int)GWL_STYLE);
            if (borderlessFullScreen)
            {
                style = (style & ~(WS_CHILD | WS_CAPTION | WS_THICKFRAME)) | WS_POPUP;
                SetWindowLongPtr(hwnd, (int)GWL_STYLE, style);
                int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
                ShowWindow(hwnd, SW_SHOW);
                SetWindowPos(hwnd, HWND_TOP, 0, 0, sw, sh, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
            }
            else
            {
                style = (style & ~(WS_POPUP | WS_CHILD)) | WS_OVERLAPPEDWINDOW;
                SetWindowLongPtr(hwnd, (int)GWL_STYLE, style);
                int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
                int w = MathfMin(width, sw - 40), h = MathfMin(height, sh - 40);
                int x = MathfMax(0, (sw - w) / 2), y = MathfMax(0, (sh - h) / 2 - 20);
                ShowWindow(hwnd, SW_SHOW);
                SetWindowPos(hwnd, HWND_TOP, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
            }
            SetForegroundWindow(hwnd);
        }

        public static void PlaceWindow(IntPtr hwnd, int x, int y, int w, int h)
        {
            if (!IsWindows() || hwnd == IntPtr.Zero) return;
            long ex = GetWindowLongPtr(hwnd, (int)GWL_EXSTYLE);
            ex &= ~(WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
            SetWindowLongPtr(hwnd, (int)GWL_EXSTYLE, ex);
            ShowWindow(hwnd, SW_SHOW);
            SetWindowPos(hwnd, HWND_NOTOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
        }

        public static void RequestGracefulClose()
        {
            if (!IsWindows()) return;
            IntPtr hwnd = FindOwnMainWindow();
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, WM_SYSCOMMAND, new IntPtr((int)SC_CLOSE), IntPtr.Zero);
        }

        public static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

        public static bool IsWindows()
        {
            return Environment.OSVersion.Platform == PlatformID.Win32NT || Environment.OSVersion.Platform == PlatformID.Win32Windows;
        }

        public static void GetScreenSize(out int width, out int height)
        {
            if (IsWindows()) { width = GetSystemMetrics(0); height = GetSystemMetrics(1); }
            else { width = 1920; height = 1080; }
        }

        public static bool TryConsumeKey(ref bool prev, int vKey)
        {
            bool down = IsWindows() && IsKeyDown(vKey);
            bool pressed = down && !prev;
            prev = down;
            return pressed;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr hWnd);

        private static long GetWindowLongPtr(IntPtr h, int idx)
        {
            // GWL_STYLE / GWL_EXSTYLE 均为 32 位标志位，GetWindowLongW 在 x64 与 x86 上语义一致
            return unchecked((uint)GetWindowLong(h, idx));
        }
        private static void SetWindowLongPtr(IntPtr h, int idx, long val)
        {
            SetWindowLong(h, idx, unchecked((int)val));
        }
        private static int MathfMax(int a, int b) { return a > b ? a : b; }
        private static int MathfMin(int a, int b) { return a < b ? a : b; }
    }
}
