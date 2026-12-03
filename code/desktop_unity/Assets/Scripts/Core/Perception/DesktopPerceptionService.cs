using System;
using System.Diagnostics;
using System.Threading;

namespace FuXuanPet.Core.Perception
{
    // This worker never references Unity objects. The latest publication is replaced, not queued.
    internal sealed partial class DesktopPerceptionService : IDisposable
    {
        private sealed class Request
        {
            public readonly int Width, Height;
            public readonly bool Consent;
            public Request(int width, int height, bool consent) { Width = width; Height = height; Consent = consent; }
        }

        private sealed class Publication
        {
            public readonly Request Request;
            public readonly WorldStateSnapshot Snapshot;
            public Publication(Request request, WorldStateSnapshot snapshot) { Request = request; Snapshot = snapshot; }
        }

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private Request _request;
        private Publication _latest;
        private double _assistantUntil;

        public DesktopPerceptionService(int width, int height, bool consent)
        {
            _request = new Request(width, height, consent);
            var thread = new Thread(Run) { IsBackground = true, Name = "Fu Xuan desktop perception" };
            thread.Start();
        }

        public WorldStateSnapshot Latest
        {
            get
            {
                Publication ready = Volatile.Read(ref _latest);
                if (ready == null || !ReferenceEquals(ready.Request, Volatile.Read(ref _request))) return null;
                var snapshot = ready.Snapshot;
                if (snapshot.FocusRoiSummary == null) return snapshot;
                return snapshot.FocusRoiSummary == _focusRoi.ReadSummary(snapshot.ForegroundWindow, _clock.Elapsed.TotalSeconds,
                    snapshot.PrivacyProtected || snapshot.RadarPaused) ? snapshot : snapshot.WithoutFocusSummary();
            }
        }

        public void SetViewport(int width, int height, bool consent)
        {
            Request current = Volatile.Read(ref _request);
            if (current == null || (width == current.Width && height == current.Height && consent == current.Consent)) return;
            RevokeFocusRoi();
            Volatile.Write(ref _request, new Request(width, height, consent));
        }

        public void RequestAssistant()
        {
            RevokeFocusRoi();
            Volatile.Write(ref _assistantUntil, _clock.Elapsed.TotalSeconds + 2.0);
        }
        public bool IsRecent(RadarHotspot hotspot) => _clock.Elapsed.TotalSeconds - hotspot.At <= 1.2;

        public void Dispose()
        {
            Interlocked.Exchange(ref _request, null);
            RevokeFocusRoi();
        }

        private void Run()
        {
            IntPtr dpi = IntPtr.Zero;
            try
            {
                dpi = WindowsDesktopState.UsePhysicalCoordinates();
                RunSensors();
            }
            catch (Exception)
            {
                // Native failure closes the channel. No synchronized call back to the render thread.
                Volatile.Write(ref _latest, null);
            }
            finally { WindowsDesktopState.RestoreCoordinates(dpi); }
        }

        private void RunSensors()
        {
            var desktop = new WindowsDesktopState();
            var aperture = new AttentionAperture();
            var radar = new ChangeRadar();
            using var miniature = new GdiDesktopMiniature();
            var gray = new byte[ChangeRadar.PixelCount];
            DesktopDuplicationCapture duplication = null;
            DesktopReading state = null;
            DesktopRect captureDesktop = default, captureStage = default;
            Request applied = null;
            double nextGeometry = 0, nextCapture = 0, nextDuplication = 0, protectedUntil = 0, handledAssistant = 0;
            RadarHotspot[] transitions = Array.Empty<RadarHotspot>();
            try
            {
                while (Volatile.Read(ref _request) is Request request)
                {
                    double now = _clock.Elapsed.TotalSeconds;
                    if (!ReferenceEquals(applied, request))
                    {
                        applied = request;
                        nextGeometry = nextCapture = nextDuplication = protectedUntil = 0;
                        ResetCapture();
                    }

                    aperture.Advance(now);
                    double assistantUntil = Volatile.Read(ref _assistantUntil);
                    if (assistantUntil > now && assistantUntil != handledAssistant)
                    {
                        handledAssistant = assistantUntil;
                        aperture.RequestAssistant(now, assistantUntil - now);
                    }
                    if (now >= nextGeometry)
                    {
                        state = desktop.ReadDesktop(request.Width, request.Height);
                        nextGeometry = now + .5;
                    }

                    bool privacy = state.PrivacyProtected || now < protectedUntil;
                    if (request.Consent && !privacy && !state.HostPaused && _focusRoi.IsPending(now))
                        aperture.RequestCuriosity(now, .3);
                    InputRhythm input = privacy ? default : desktop.ReadInput(now);
                    bool radarAllowed = aperture.AllowsRadar(request.Consent, privacy, state.HostPaused);
                    if (!radarAllowed)
                    {
                        if (privacy || state.HostPaused) aperture.Close();
                        ResetCapture();
                    }
                    else if (now >= nextCapture)
                    {
                        nextCapture = now + .5;
                        Capture();
                    }

                    if (input.InFlow || (transitions.Length > 0 && now - transitions[0].At > 1.2))
                        transitions = Array.Empty<RadarHotspot>();
                    Publish(applied, state, aperture.Mode, input, transitions,
                        state.PrivacyProtected || now < protectedUntil, !radarAllowed);
                    Thread.Sleep(125);

                    void Capture()
                    {
                        // Check gates immediately before acquiring, even between scheduled metadata polls.
                        state = desktop.ReadDesktop(request.Width, request.Height, refreshCpu: false);
                        if (!aperture.AllowsRadar(request.Consent, state.PrivacyProtected, state.HostPaused))
                        {
                            radarAllowed = false;
                            aperture.Close();
                            ResetCapture();
                            return;
                        }

                        if (!captureDesktop.Equals(state.VirtualDesktop) || !captureStage.Equals(state.Geometry.PhysicalStage))
                        {
                            ResetCapture();
                            captureDesktop = state.VirtualDesktop;
                            captureStage = state.Geometry.PhysicalStage;
                            nextDuplication = 0;
                        }
                        if (!ReferenceEquals(request, Volatile.Read(ref _request))) return;

                        DesktopFrameStatus status = DesktopFrameStatus.Unavailable;
                        if (duplication == null && now >= nextDuplication)
                        {
                            var candidate = new DesktopDuplicationCapture();
                            status = candidate.Open();
                            if (status == DesktopFrameStatus.Idle) duplication = candidate;
                            else candidate.Dispose();
                            nextDuplication = now + 5;
                        }
                        try
                        {
                            if (duplication != null) status = duplication.Sample(state.VirtualDesktop, gray);
                            if (status == DesktopFrameStatus.Protected || status == DesktopFrameStatus.Restart)
                            {
                                // A secure surface or desktop switch must not be bypassed with GDI.
                                if (status == DesktopFrameStatus.Protected) protectedUntil = now + 5;
                                nextDuplication = nextCapture = now + 1;
                                radarAllowed = false;
                                aperture.Close();
                                ResetCapture();
                                return;
                            }
                            if (status == DesktopFrameStatus.Idle) { radar.ForgetQuiet(now); return; }
                            if (status == DesktopFrameStatus.Unavailable)
                            {
                                if (duplication != null) { ResetCapture(); nextDuplication = now + 5; }
                                nextCapture = now + 1;
                                if (!ReferenceEquals(request, Volatile.Read(ref _request))) return;
                                if (!miniature.Sample(state.VirtualDesktop, gray)) { radarAllowed = false; ResetCapture(); return; }
                            }
                            DesktopReading after = desktop.ReadDesktop(request.Width, request.Height, refreshCpu: false);
                            if (after.PrivacyProtected || after.HostPaused || !state.VirtualDesktop.Equals(after.VirtualDesktop) ||
                                !ReferenceEquals(request, Volatile.Read(ref _request)))
                            {
                                state = after;
                                radarAllowed = false;
                                aperture.Close();
                                ResetCapture();
                                return;
                            }
                            var masks = new DesktopRect[state.SelfMasks.Length + after.SelfMasks.Length];
                            state.SelfMasks.CopyTo(masks, 0);
                            after.SelfMasks.CopyTo(masks, state.SelfMasks.Length);
                            RadarHotspot[] changes = radar.Compare(gray, state.VirtualDesktop, masks, now);
                            state = after;
                            if (changes.Length > 0)
                            {
                                transitions = changes;
                                foreach (var change in changes)
                                    if (change.Transition == RadarTransition.Appeared && !input.InFlow)
                                    { aperture.RequestCuriosity(now, 1.2); break; }
                            }
                        }
                        finally { Array.Clear(gray, 0, gray.Length); }
                    }
                }
            }
            finally
            {
                ResetCapture();
                Array.Clear(gray, 0, gray.Length);
            }

            void ResetCapture()
            {
                duplication?.Dispose();
                duplication = null;
                miniature.Dispose();
                radar.Reset();
                transitions = Array.Empty<RadarHotspot>();
            }
        }

        private void Publish(Request request, DesktopReading state, ApertureMode mode, InputRhythm input,
            RadarHotspot[] hotspots, bool privacy, bool radarPaused)
        {
            if (!ReferenceEquals(request, Volatile.Read(ref _request))) return;
            string summary = _focusRoi.ReadSummary(state.ForegroundWindow, _clock.Elapsed.TotalSeconds, privacy || radarPaused);
            var snapshot = new WorldStateSnapshot(DateTime.UtcNow, privacy, mode, state.App, state.Windows,
                state.Taskbar, input, hotspots, state.Geometry, radarPaused, summary, state.ForegroundWindow);
            Volatile.Write(ref _latest, new Publication(request, snapshot));
        }
    }
}
