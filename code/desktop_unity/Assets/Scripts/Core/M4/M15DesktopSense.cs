#if UNITY_EDITOR || FX_DAILY
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FuXuanPet.Core.Perception;

namespace FuXuanPet.Core.M4
{
    // Read only at M14's 4 Hz decision boundary. No hooks, button state or clipboard.
    public sealed class M15DesktopSense : IDesktopSense
    {
        float IDesktopSense.CellX => CellX;
        float IDesktopSense.CellY => CellY;
        string IDesktopSense.Gate => DiagnosticGate(Status,PauseCause);
        bool IDesktopSense.WorkspaceEnabled { set => WorkspaceEnabled = value; }
        R32Workspace.Sample IDesktopSense.TakeWorkspace() => TakeWorkspace();
        void IDesktopSense.ClearObservation() => ClearObservation();

        const int Columns = 64, Rows = 36;
        public const float CellX = 1f / (Columns - 1), CellY = 1f / (Rows - 1);
        readonly Stopwatch clock = Stopwatch.StartNew();
        InputRhythmMeter meter;
        int previousX, previousY;
        uint previousTick;
        double previousTime, pulseTime;
        float pulse, cue;
        bool disposed, observationRevoked;
        // The native desktop review can receive input on a second display.
        // Use only a change in last-input time, never a bearing off stage.
        internal bool ActivityOutsideStage { get; set; }
        internal StageSense49 StageWork { get; set; }
        internal bool WorkspaceEnabled { get; set; }
        // Opt-in for context37 only. Default false keeps baseline window pulses
        // identical; true retains coarse appear/resize/Gone geometry events.
        public bool RetainWindowTransitions { get; set; }
        R32Workspace.Sample workspace;
        internal R32Workspace.Sample TakeWorkspace()
        {
            var current=workspace;
            workspace=default;
            return current;
        }
        bool remote;
        double lastChange;

        LifeWindowMotion windowMotion;
        public LifeWindowPulse Window { get; private set; }
        public LifeWindowPulse ContinueWindow(float x, float y, float width, float height) =>
            windowMotion?.Continuation(x,y,width,height) ?? default;
        public bool ContainsWindow(float x, float y, float width, float height) =>
            windowMotion != null && windowMotion.Contains(x,y,width,height);

        public bool ObserveWindows
        {
            get => windowMotion != null;
            set
            {
                if (disposed || (observationRevoked && value) || value == ObserveWindows) return;
                ClearWindows();
                windowMotion = value ? new LifeWindowMotion() : null;
            }
        }

        void ClearWindows()
        {
            Window = default;
            windowMotion?.Reset();
        }

        public string Status { get; private set; } = "ready";
        // Current coarse cell, never a raw screen position or a cached target.
        public float CueY => Status == "active" ? previousY / (float)(Rows - 1) : .5f;
        public bool IsAway => Status == "away-quiet" || Status == "away-busy";
        public bool IsSuppressed => !IsAway && Status != "active" && Status != "quiet" && Status != "flow";
        public int Samples { get; private set; }
        public int ValidSamples { get; private set; }
        internal HostPauseCause PauseCause { get; private set; }

        // Never forward an arbitrary status string or a breakdown of a privacy veto.
        public static string DiagnosticGate(string status, HostPauseCause cause)
        {
            switch (status)
            {
                case "private": return "protected";
                case "paused": return "paused-" + (byte)cause;
                case "invalid-travel-fixture": return "fixture-rejected";
                case "quiet": return "quiet";
                default: return "other";
            }
        }
        public int Changes { get; private set; }

        public static bool H29Source(string expected, string current, string folder)
        {
            const string prefix = "FXPalm";
            return expected != null && expected == current && expected.StartsWith(prefix, StringComparison.Ordinal)
                && Guid.TryParseExact(expected.Substring(prefix.Length),"N",out _)
                && System.Text.RegularExpressions.Regex.IsMatch(folder ?? "",
                    @"\AE:\\FuXuanLab\\scratch\\20261228-H29-A\\host-h27-[a-z0-9]+\\data\z");
        }

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        static readonly string travelDesk = Environment.GetEnvironmentVariable("FX_H29_TRAVEL_DESKTOP");

        // This bounded test has no external input source. Never ask an inactive desktop
        // about windows or pointer activity. A mismatched launch must stay suppressed.
        static bool TravelFixture()
        {
            string dir = DailyMotion.Profile;
            if (!DailyMotion.ArrivalReview || !ChatManager.IsTestMode ||
                Environment.GetEnvironmentVariable("FX_H29_TRAVEL") != "1" ||
                Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") != "1" ||
                Environment.GetEnvironmentVariable("FX_R26_SECONDS") != "42") return false;
            var desktop = new System.Text.StringBuilder(64);
            if (!GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()),2,desktop,128,out _) ||
                !H29Source(travelDesk,desktop.ToString(),dir)) return false;
            foreach (var marker in new[]{".test_mode","MANIFEST.json","h27-opt-in","h29-travel"})
                if (!System.IO.File.Exists(System.IO.Path.Combine(dir,marker))) return false;
            return true;
        }
#endif

        uint fixtureTick;
        public M14Sense Read()
        {
            workspace=default;
            PauseCause = HostPauseCause.None;
            if (disposed || observationRevoked) return NoAccess();
            Samples++;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (CeilingProbe.Mode=="C")
            {
                float t=CeilingProbe.TimeSec;
                // An external monitor, then activity on that monitor, then a return.
                if (CeilingProbe.Scenario=="secondwork" && t<82)
                {
                    ++fixtureTick;
                    return ObserveAway(t,fixtureTick);
                }
                if (CeilingProbe.Scenario=="twoscreens" && t<28)
                {
                    if (t>=18 && t<23) fixtureTick++;
                    return ObserveAway(t,fixtureTick);
                }
                CeilingProbe.Input(t,ref fixtureTick,out int fx,out int fy,out float caret,
                    out var windows,out var stage);
                var sense=Observe(t,fixtureTick,fx,fy,stage,windows);
                if (workspace.Valid && caret>=0)
                    workspace=new R32Workspace.Sample(workspace.X,workspace.Y,workspace.StillMs,
                        workspace.Keys,workspace.Moves,workspace.Flow,caret,33.5f/36f,workspace.FreshInput);
                return sense;
            }
            if (travelDesk != null)
            {
                if (!TravelFixture()) return Suppress("invalid-travel-fixture");
                ClearWindows();
                Status = "quiet";
                return default;
            }
#endif
            if (LifeReview.Empty && (!LifeReview.Geometry || LifeReview.Threshold && !ObserveWindows))
            {
                // No external data or pointer clock in a no-input run.
                ClearWindows();
                Status = "quiet";
                return default;
            }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            IntPtr dpi = IntPtr.Zero;
            try
            {
                dpi = WindowsDesktopState.UsePhysicalCoordinates();
#if FX_DAILY && !UNITY_EDITOR
                if (LifeReview.Threshold && LifeReview.Geometry && privateDesktop!=null)
                    return LifeReview.Wings ? Suppress("conflicting-source") : ReadFixture();
#endif
                // Use the existing desktop-wide privacy check, never ReadInput (buttons,
                // clipboard). Keep window metadata and the native title buffer local.
                var desktop = new WindowsDesktopState().ReadDesktop(Columns, Rows, false);
                if (desktop.PrivacyProtected) return Suppress("private");
                if (desktop.HostPaused)
                {
                    PauseCause = desktop.PauseCause;
                    return Suppress("paused");
                }
                if (LifeReview.Geometry)
                    return Observe(clock.Elapsed.TotalSeconds,0,0,0,desktop.Geometry,desktop.Windows);
                var bounds = desktop.Geometry.PhysicalStage;
                var input = new LastInput { Size = Marshal.SizeOf<LastInput>() };
                if (!GetLastInputInfo(ref input)) return Suppress("no-input-clock");
                if (!GetCursorPos(out Point cursor)) return Suppress("no-pointer");
                if (!bounds.Contains(cursor.X,cursor.Y))
                {
                    if (!ActivityOutsideStage || !desktop.VirtualDesktop.Contains(cursor.X,cursor.Y))
                        return Suppress("unavailable");
                    float caretX=-1, caretY=-1;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                    if (StageWork!=null && WorkspaceEnabled && dpi!=IntPtr.Zero &&
                        desktop.App.HasValue && ObserveWindows && desktop.ForegroundWindow!=IntPtr.Zero)
                        ReadCaretCell(desktop.ForegroundWindow,bounds,out caretX,out caretY);
#endif
                    return ObserveAway(clock.Elapsed.TotalSeconds,input.Ticks,caretX,caretY);
                }
                int x = (cursor.X - bounds.Left) * Columns / bounds.Width;
                int y = (cursor.Y - bounds.Top) * Rows / bounds.Height;
                return Observe(clock.Elapsed.TotalSeconds, input.Ticks, x, y, desktop.Geometry, desktop.Windows,
                    dpi!=IntPtr.Zero && desktop.App.HasValue && ObserveWindows ? desktop.ForegroundWindow : IntPtr.Zero);
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException ||
                error is System.ComponentModel.Win32Exception || error is InvalidOperationException ||
                error is UnauthorizedAccessException)
            {
                return Suppress("unavailable");
            }
            finally { WindowsDesktopState.RestoreCoordinates(dpi); }
#else
            return Suppress("unavailable");
#endif
        }

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // The noninteractive test desktop has no active shell. Its exclusive
        // source is the one window owned by the harness. Never enumerate other
        // windows, query titles or fall back to the normal desktop in this mode.
        static readonly string privateDesktop = Environment.GetEnvironmentVariable("FX_R35_PRIVATE_DESKTOP");
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint tid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformationW(
            IntPtr handle,int index,System.Text.StringBuilder value,int size,out int needed);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowW(string cls,string title);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out DesktopRect bounds);

        M14Sense ReadFixture()
        {
            const string prefix="FXQuiet";
            var name=new System.Text.StringBuilder(64);
            if (!privateDesktop.StartsWith(prefix,StringComparison.Ordinal) ||
                !Guid.TryParseExact(privateDesktop.Substring(prefix.Length),"N",out _) ||
                !int.TryParse(Environment.GetEnvironmentVariable("FX_R26_SECONDS"),out int seconds) ||
                seconds<10 || seconds>60 || !GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()),
                    2,name,128,out _) || name.ToString()!=privateDesktop) return Suppress("invalid-fixture");
            var probe=FindWindowW("Landscape"+privateDesktop,null);
            var geom=new DesktopGeometry(new DesktopRect(0,0,GetSystemMetrics(0),GetSystemMetrics(1)),Columns,Rows);
            if (probe==IntPtr.Zero || !geom.Valid || !GetWindowRect(probe,out var box) || !box.Valid)
                return Suppress("missing-fixture");
            var samples=IsWindowVisible(probe)
                ? new[]{new VisibleDesktopWindow(box,geom)} : Array.Empty<VisibleDesktopWindow>();
            return Observe(clock.Elapsed.TotalSeconds,0,0,0,geom,samples);
        }
#endif

        M14Sense ObserveAway(double now, uint tick,float caretX=-1,float caretY=-1)
        {
            workspace=default;
            // A transition between monitors never creates a synthetic sweep.
            ClearWindows();
            meter = null;
            pulse = cue = 0;
            ValidSamples++;
            if (!remote || now < previousTime || now - previousTime > 1)
                lastChange = now;
            else if (previousTick != tick)
            {
                Changes++;
                lastChange = now;
            }
            remote = true;
            previousTick = tick;
            previousTime = now;
            if (StageWork!=null)
            {
                workspace=StageWork.Measure(now,tick,caretX,caretY);
                if (workspace.Valid)
                {
                    Status="flow";
                    return new M14Sense(true,0,0);
                }
            }
            bool busy = now - lastChange < 2;
            Status = busy ? "away-busy" : "away-quiet";
            return new M14Sense(busy,0,0);
        }

        M14Sense Observe(double now, uint tick, int x, int y, DesktopGeometry geometry,
            VisibleDesktopWindow[] windows, IntPtr foreground = default)
        {
            StageWork?.Clear();
            remote = false;
            ValidSamples++;
            // Do not connect two observations across a pause, lost focus or sleep.
            bool continuous = meter != null && now >= previousTime && now - previousTime <= 1;
            if (!continuous)
            {
                ClearWindows();
                meter = new InputRhythmMeter();
                pulse = cue = 0;
            }
            if (windowMotion != null) Window = windowMotion.Sample(geometry, windows);
            bool changed = continuous && tick != previousTick;
            if (changed) Changes++;
            // RhythmMeter's movement threshold is 3 units. Feed it cells only.
            var rhythm = meter.Update(now, x * 3, y * 3, false, tick, 0);
            int distance = Math.Max(Math.Abs(x - previousX), Math.Abs(y - previousY));
            workspace=default;
            if (WorkspaceEnabled)
            {
                float caretX=-1, caretY=-1;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (foreground!=IntPtr.Zero)
                    ReadCaretCell(foreground,geometry.PhysicalStage,out caretX,out caretY);
#endif
                workspace=new R32Workspace.Sample((x+.5f)/Columns,(y+.5f)/Rows,
                    rhythm.DwellMs,rhythm.KeyboardPerSecond,rhythm.MousePerSecond,rhythm.InFlow,caretX,caretY,
                    freshInput: changed && distance==0);
                // Opening or resizing alone isn't a moving subject. Keep the
                // matched box so a later trajectory can still earn a look.
                if (!RetainWindowTransitions &&
                    (Window.Appeared || !Window.Gone && Window.DX==0 && Window.DY==0)) Window=default;
            }
            previousX = x; previousY = y; previousTick = tick; previousTime = now;
            if (rhythm.InFlow)
            {
                pulse = cue = 0;
                Status = "flow";
                return new M14Sense(true, 0, 0);
            }

            // A timestamp alone is never a gaze target. Let a recent motion decay
            // instead of repeatedly promoting a parked cursor to a new event.
            if (changed && distance > 0)
            {
                cue = 1f - 2f * x / (Columns - 1);
                pulse = Math.Min(1f, distance / 10f);
                pulseTime = now;
            }
            float strength = pulse * Math.Max(0f, 1f - (float)(now - pulseTime) / 1.25f);
            Status = strength > 0 ? "active" : "quiet";
            return new M14Sense(false, strength > 0 ? cue : 0, strength);
        }

        M14Sense Suppress(string reason)
        {
            ClearWindows();
            remote = false;
            workspace=default;
            StageWork?.Clear();
            Status = reason;
            meter = null;
            previousX = previousY = 0;
            previousTick = 0;
            previousTime = pulseTime = lastChange = 0;
            pulse = cue = 0;
            return new M14Sense(true, 0, 0);
        }

        M14Sense NoAccess() => Suppress(disposed ? "disposed" : "revoked");

        // Revoking input and destroying a sensor are different operations.
        // Keep no evidence across a pause, even when the display is unchanged.
        internal void ClearObservation()
        {
            if (disposed) return;
            PauseCause = HostPauseCause.None;
            WorkspaceEnabled = false;
            ObserveWindows = false;
            Suppress(observationRevoked ? "revoked" : "ready");
        }

        public void RevokeObservation()
        {
            if (disposed) return;
            observationRevoked = true;
            ClearObservation();
        }

        public void ResumeAfterAuthorization()
        {
            if (disposed || !observationRevoked) return;
            observationRevoked = false;
            ClearObservation();
        }

        public void Dispose()
        {
            ObserveWindows = false;
            disposed = true;
            clock.Stop();
            Suppress("disposed");
        }

#if UNITY_EDITOR
        public R32Workspace.Sample TestTakeWorkspace() => TakeWorkspace();

        public M14Sense TestAway(double now, uint tick)
            => disposed || observationRevoked ? NoAccess() : ObserveAway(now,tick);

        // Deterministic coarse samples for EditMode. Absent from the review player.
        public M14Sense TestSample(double now, uint tick, int column, int row, bool privacy = false,
            DesktopGeometry geometry = default, VisibleDesktopWindow[] windows = null, bool workspaceEnabled = false)
        {
            if (disposed || observationRevoked) return NoAccess();
            WorkspaceEnabled=workspaceEnabled;
            Samples++;
            if (privacy) return Suppress("private");
            if (column < 0 || column >= Columns || row < 0 || row >= Rows) return Suppress("unavailable");
            return Observe(now, tick, column, row, geometry, windows);
        }
#endif
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential)]
        struct GuiThread
        {
            public uint Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public DesktopRect Rect;
        }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint id, ref GuiThread info);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        // Same privacy-checked foreground and DPI context as the pointer.
        // No UIA, text lookup, key hook, or cross-monitor fallback.
        static void ReadCaretCell(IntPtr foreground, DesktopRect bounds, out float x, out float y)
        {
            x=y=-1;
            var info=new GuiThread { Size=(uint)Marshal.SizeOf<GuiThread>() };
            if (GetForegroundWindow()!=foreground || !GetGUIThreadInfo(0,ref info) ||
                info.Active!=foreground || info.Caret==IntPtr.Zero || info.Focus!=info.Caret ||
                info.Rect.Height<=0 || info.Rect.Height>bounds.Height/4) return;
            var point=new Point { X=info.Rect.Left, Y=info.Rect.Top+info.Rect.Height/2 };
            if (!ClientToScreen(info.Caret,ref point) || !bounds.Contains(point.X,point.Y) ||
                GetForegroundWindow()!=foreground) return;
            x=((point.X-bounds.Left)*Columns/bounds.Width+.5f)/Columns;
            y=((point.Y-bounds.Top)*Rows/bounds.Height+.5f)/Rows;
        }
#endif
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Size; public uint Ticks; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
#endif
    }
}
#endif
