using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FuXuanPet.Core.Perception
{
    internal sealed class DesktopReading
    {
        public readonly DesktopGeometry Geometry;
        public readonly DesktopRect VirtualDesktop, Taskbar;
        public readonly ForegroundApp? App;
        public readonly VisibleDesktopWindow[] Windows;
        public readonly DesktopRect[] SelfMasks;
        public readonly bool PrivacyProtected, HostPaused;
        public readonly HostPauseCause PauseCause;
        public readonly IntPtr ForegroundWindow;

        public DesktopReading(DesktopGeometry geometry, DesktopRect virtualDesktop, DesktopRect taskbar,
            ForegroundApp? app, VisibleDesktopWindow[] windows, DesktopRect[] masks, bool privacy, bool paused,
            IntPtr foregroundWindow = default, HostPauseCause cause = HostPauseCause.None)
        {
            Geometry = geometry; VirtualDesktop = virtualDesktop; Taskbar = taskbar; App = app;
            Windows = windows; SelfMasks = masks; PrivacyProtected = privacy; HostPaused = paused;
            ForegroundWindow = foregroundWindow;
            PauseCause = paused && !privacy ? cause : HostPauseCause.None;
        }
    }

    internal sealed class WindowsDesktopState
    {
        private const string SelfOverlayClass = "FuXuanNativeLive2DOverlay";
        private const int ExtendedFrameBounds = 9, Cloaked = 14;
        private readonly InputRhythmMeter _rhythm = new InputRhythmMeter();
        private readonly uint _pid = GetCurrentProcessId();
        private readonly StringBuilder _buffer = new StringBuilder(2048);
        private int _buttons;
        private long _used, _total;
        private double _cpuLoad;

        public static IntPtr UsePhysicalCoordinates() => SetThreadDpiAwarenessContext(new IntPtr(-4));
        public static void RestoreCoordinates(IntPtr previous)
        {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }

        // Independent Win32 geometry read. Window state and rectangles do not establish compositor visibility.
        internal static G0NativeLines ReadG0NativeLines()
        {
            IntPtr previous = IntPtr.Zero;
            try
            {
                previous = UsePhysicalCoordinates();
                if (previous == IntPtr.Zero) return G0NativeLines.Unknown(G0Reason.DpiContextUnavailable);
                if (!IsInteractiveDesktop() || GetSystemMetrics(80) != 1)
                    return G0NativeLines.Unknown(G0Reason.UnsupportedDesktop);

                var primary = MonitorFromPoint(default, 1);
                var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (primary == IntPtr.Zero || !GetMonitorInfoW(primary, ref monitor) ||
                    (monitor.Flags & 1) == 0 || !monitor.Bounds.Valid)
                    return G0NativeLines.Unknown(G0Reason.MonitorUnavailable);

                var bounds = monitor.Bounds;
                return new G0NativeLines(primary, bounds, G0PixelLine.Horizontal(bounds.Left, bounds.Right, bounds.Bottom),
                    ReadG0TaskbarTop(primary, monitor));
            }
            catch (DllNotFoundException) { return G0NativeLines.Unknown(G0Reason.NativeUnavailable); }
            catch (EntryPointNotFoundException) { return G0NativeLines.Unknown(G0Reason.NativeUnavailable); }
            finally { RestoreCoordinates(previous); }
        }

        private static G0PixelLine ReadG0TaskbarTop(IntPtr primary, MonitorInfo monitor)
        {
            var hwnd = FindWindowW("Shell_TrayWnd", null);
            if (hwnd == IntPtr.Zero) return G0PixelLine.Unknown(G0Reason.TaskbarNotFound);
            if (MonitorFromWindow(hwnd, 0) != primary)
                return G0PixelLine.Unknown(G0Reason.TaskbarMonitorMismatch);
            if (DwmGetWindowAttribute(hwnd, Cloaked, out int cloak, sizeof(int)) != 0)
                return G0PixelLine.Unknown(G0Reason.DwmUnavailable);
            if (cloak != 0 || IsIconic(hwnd) || !IsWindowVisible(hwnd))
                return G0PixelLine.Absent(G0Reason.TaskbarHidden);

            var appBar = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
            if ((SHAppBarMessage(4, ref appBar).ToUInt64() & 1) != 0)
                return G0PixelLine.Unknown(G0Reason.AutoHideUnconfirmed);
            if (DwmGetWindowAttribute(hwnd, ExtendedFrameBounds, out DesktopRect frame, Marshal.SizeOf<DesktopRect>()) != 0)
                return G0PixelLine.Unknown(G0Reason.DwmUnavailable);
            if (!GetWindowRect(hwnd, out var rect) || !rect.Valid || !rect.Equals(frame))
                return G0PixelLine.Unknown(G0Reason.TaskbarGeometryUnconfirmed);

            var screen = monitor.Bounds;
            if (rect.Left != screen.Left || rect.Right != screen.Right || rect.Bottom != screen.Bottom ||
                rect.Top <= screen.Top || !monitor.Work.Valid || monitor.Work.Bottom != rect.Top ||
                FindWindowW("Shell_TrayWnd", null) != hwnd)
                return G0PixelLine.Unknown(G0Reason.TaskbarGeometryUnconfirmed);

            return G0PixelLine.Horizontal(rect.Left, rect.Right, rect.Top);
        }

        public InputRhythm ReadInput(double now)
        {
            GetPhysicalCursorPos(out Point cursor);
            var input = new LastInput { Size = 8 };
            GetLastInputInfo(ref input);
            int buttons = (GetAsyncKeyState(1) & 0x8000) | ((GetAsyncKeyState(2) & 0x8000) << 1) |
                ((GetAsyncKeyState(4) & 0x8000) << 2);
            bool changed = buttons != _buttons;
            _buttons = buttons;
            return _rhythm.Update(now, cursor.X, cursor.Y, changed, input.Ticks, GetClipboardSequenceNumber());
        }

        public DesktopReading ReadDesktop(int stageWidth, int stageHeight, bool refreshCpu = true)
        {
            var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            IntPtr primary = MonitorFromPoint(default, 1);
            int left = GetSystemMetrics(76), top = GetSystemMetrics(77);
            var virtualDesktop = new DesktopRect(left, top, left + GetSystemMetrics(78), top + GetSystemMetrics(79));
            bool interactive = IsInteractiveDesktop() && GetMonitorInfoW(primary, ref monitor);
            var geometry = new DesktopGeometry(monitor.Bounds, stageWidth, stageHeight);
            if (!interactive || !geometry.Valid || !virtualDesktop.Valid)
                return new DesktopReading(geometry, virtualDesktop, default, null, null, null, true, true);

            int notify = SHQueryUserNotificationState(out int state) >= 0 ? state : 0;
            if (refreshCpu) UpdateCpuLoad();
            IntPtr foreground = GetForegroundWindow();
            bool fullscreen = IsFullscreen(foreground);
            var cause = HostRadarGate.Causes(interactive, notify, _cpuLoad, fullscreen);
            if (notify == 1) return new DesktopReading(geometry, virtualDesktop, default, null, null, null, true, true);

            var names = new Dictionary<uint, string>();
            var masks = new List<DesktopRect>(4);
            var windows = new List<VisibleDesktopWindow>(WorldStateSnapshot.MaxWindows);
            ForegroundApp? app = null;
            bool sensitive = false;
            bool enumerated = EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd) ||
                    (DwmGetWindowAttribute(hwnd, Cloaked, out int cloak, 4) >= 0 && cloak != 0)) return true;
                if (!TryBounds(hwnd, out DesktopRect bounds) || !bounds.Intersects(virtualDesktop)) return true;
                GetWindowThreadProcessId(hwnd, out uint pid);
                string windowClass = WindowClass(hwnd);
                if (windowClass == SelfOverlayClass)
                {
                    masks.Add(bounds);
                    return true;
                }
                if (pid == _pid || IsDesktopShell(windowClass)) return true;

                if (!names.TryGetValue(pid, out string process)) names[pid] = process = ProcessName(pid);
                _buffer.Clear();
                GetWindowTextW(hwnd, _buffer, _buffer.Capacity);
                string title = _buffer.ToString();
                if (PerceptionPrivacy.IsSensitive(process, title)) { sensitive = true; return false; }
                if (hwnd == foreground) app = new ForegroundApp(process, title);
                if (windows.Count < WorldStateSnapshot.MaxWindows && bounds.Width >= 40 && bounds.Height >= 30 &&
                    (!string.IsNullOrEmpty(title) || hwnd == foreground))
                    windows.Add(new VisibleDesktopWindow(bounds, geometry));
                return true;
            }, IntPtr.Zero);
            if (sensitive || !enumerated)
                return new DesktopReading(geometry, virtualDesktop, default, null, null, null, true, true);

            TryBounds(FindWindowW("Shell_TrayWnd", null), out DesktopRect taskbar);
            return new DesktopReading(geometry, virtualDesktop, taskbar, app, windows.ToArray(), masks.ToArray(),
                false, cause != HostPauseCause.None, foreground, cause);
        }

        private string WindowClass(IntPtr hwnd)
        {
            _buffer.Clear();
            GetClassNameW(hwnd, _buffer, _buffer.Capacity);
            return _buffer.ToString();
        }

        private bool IsFullscreen(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || IsDesktopShell(WindowClass(hwnd)) || !TryBounds(hwnd, out DesktopRect window)) return false;
            var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(MonitorFromWindow(hwnd, 2), ref screen)) return false;
            return window.Left <= screen.Bounds.Left + 2 && window.Top <= screen.Bounds.Top + 2 &&
                window.Right >= screen.Bounds.Right - 2 && window.Bottom >= screen.Bounds.Bottom - 2;
        }

        private static bool IsDesktopShell(string name) => name == "Progman" || name == "WorkerW" ||
            name == "Shell_TrayWnd" || name == "Shell_SecondaryTrayWnd";

        private static string ProcessName(uint pid)
        {
            if (pid == 0) return string.Empty;
            try { using var process = Process.GetProcessById((int)pid); return process.ProcessName; }
            catch (ArgumentException) { return string.Empty; }
            catch (InvalidOperationException) { return string.Empty; }
            catch (System.ComponentModel.Win32Exception) { return string.Empty; }
        }

        private static bool TryBounds(IntPtr hwnd, out DesktopRect rect)
        {
            rect = default;
            return hwnd != IntPtr.Zero &&
                ((DwmGetWindowAttribute(hwnd, ExtendedFrameBounds, out rect, 16) >= 0 && rect.Valid) ||
                 (GetWindowRect(hwnd, out rect) && rect.Valid));
        }

        private static bool IsInteractiveDesktop()
        {
            IntPtr desktop = OpenInputDesktop(0, false, 1);
            if (desktop == IntPtr.Zero) return false;
            try
            {
                var name = new StringBuilder(64);
                return GetUserObjectInformationW(desktop, 2, name, name.Capacity * sizeof(char), out _) &&
                    name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseDesktop(desktop); }
        }

        private void UpdateCpuLoad()
        {
            if (!GetSystemTimes(out long idle, out long kernel, out long user)) return;
            long total = kernel + user, used = total - idle;
            if (_total > 0 && total > _total) _cpuLoad = (double)(used - _used) / (total - _total);
            _used = used; _total = total;
        }

        [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct LastInput { public int Size; public uint Ticks; }
        [StructLayout(LayoutKind.Sequential)] private struct AppBarData
        {
            public int Size;
            public IntPtr Window;
            public uint Callback, Edge;
            public DesktopRect Bounds;
            public IntPtr Parameter;
        }
        [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public DesktopRect Bounds, Work; public uint Flags; }
        private delegate bool EnumCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out DesktopRect rect);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern IntPtr FindWindowW(string windowClass, string title);
        [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder name, int size, out int needed);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attr, out int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attr, out DesktopRect value, int size);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    }
}
