using System;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.Perception;
using UnityEngine;

public partial class Model3DRenderer
{
    private DesktopPerceptionService _desktopPerception;
    private bool _ambientOptIn, _ambientObserving, _pointerGazeActive;
    private long _lastAmbientHotspot;
    private string _lastForegroundSignature;
    private double _nextWindowNoticeAt;
    private double _mediumLoopNextTick;
    private float _perceptionStimulusPulse;
    private int _lastStimulusCursorX, _lastStimulusCursorY;
    private Vector2 _focusStagePoint;
    private ScreenHotspot? _phase1aSynthetic;
    private double _phase1aSyntheticUntil;

    internal float PerceptionStimulusPulse => _perceptionStimulusPulse;

    private GazeDwell _ambientDwell;
    private int _ambientAimFrame = -1;
    private long _ambientAimEpoch;
    private Vector2 _ambientAim;
    private BodyPoseCommit _ambientPoseOwner;

    private void BeginAmbientDwell(bool ambient)
    {
        if (_ambientPoseOwner != null) _ambientPoseOwner.PoseCommitted -= ObserveAmbientPose;
        _ambientDwell = default;
        _ambientAimFrame = -1;
        _ambientPoseOwner = ambient ? _bodyPoseCommit : null;
        if (_ambientPoseOwner == null) return;
        _ambientAimEpoch = _screenAttention.CurrentControl.Epoch;
        _ambientPoseOwner.PoseCommitted += ObserveAmbientPose;
    }

    private bool AmbientStillOwned() => _ambientObserving && _screenAttention != null &&
        _screenAttention.Observing && _screenAttention.CurrentControl.Epoch == _ambientAimEpoch &&
        _screenAttention.CurrentControl.Authority == FuXuanPet.Core.M0.ControlAuthority.Autonomous &&
        _pet != null && _pet.onGround && !_pet.isDragging && !_pet.isPaused && !_desktopGrab &&
        !DialogueOwnsAttention && _overlayOwnerActive;

    private void ObserveAmbientPose(IPoseSource owner)
    {
        if (!AmbientStillOwned()) { BeginAmbientDwell(false); return; }
        if (_ambientAimFrame != Time.frameCount || owner != _motion || _lookAtController == null ||
            !_lookAtController.isActiveAndEnabled || !_lookAtController.HasExternalTarget ||
            _lookAtController.BenchmarkEyeOwned)
        {
            _ambientDwell = default;
            return;
        }
        _ambientDwell.Commit(Time.realtimeSinceStartupAsDouble, _ambientAim,
            _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg,
            _screenAttention.Mode != FuXuanPet.Core.M0.ObservationMode.Glance);
    }

    private bool ConsumeAmbientDwell(WorldStateSnapshot state)
    {
        if (_ambientPoseOwner == null) return false;
        if (!AmbientStillOwned() || !CanObserveNonRadar(state))
        {
            BeginAmbientDwell(false);
            return false;
        }
        if (!_ambientDwell.TryConsume(Time.realtimeSinceStartupAsDouble)) return false;
        BeginAmbientDwell(false);
        return true;
    }

    private void PollDesktopPerception()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        bool allowRadar = _ambientOptIn && !ScreenRegionAuthorized && !SelectingScreenRegion && !ChatManager.IsTestMode;
        if (_desktopPerception == null)
            _desktopPerception = new DesktopPerceptionService(Screen.width, Screen.height, allowRadar);
        else
            _desktopPerception.SetViewport(Screen.width, Screen.height, allowRadar);

        _perceptionStimulusPulse = Mathf.MoveTowards(_perceptionStimulusPulse, 0f, Mathf.Min(0.1f, Time.deltaTime) * 0.35f);
        double now = Time.realtimeSinceStartupAsDouble;
        WorldStateSnapshot world = _desktopPerception.Latest;
        var bridge = BridgeRuntime.Instance;
        bridge?.ObserveGrab(_pet.isDragging);

        // RTOS Task 2 (Medium Loop, 4 Hz): sample desktop snapshot, filter user busy/flow, and emit stimulus pulse.
        if (now >= _mediumLoopNextTick)
        {
            _mediumLoopNextTick = now + 0.25;
            bridge?.Offer(world, _ambientOptIn);

            if (world != null && !ChatManager.IsTestMode)
            {
                UpdateAmbientPointerGaze(world);
                bool userBusy = world.PrivacyProtected || world.InputRhythm.InFlow || world.InputRhythm.KeyboardPerSecond >= 2;
                if (!userBusy)
                {
                    int dx = world.InputRhythm.CursorX - _lastStimulusCursorX;
                    int dy = world.InputRhythm.CursorY - _lastStimulusCursorY;
                    if (dx * dx + dy * dy > 1600)
                    {
                        _lastStimulusCursorX = world.InputRhythm.CursorX;
                        _lastStimulusCursorY = world.InputRhythm.CursorY;
                        _perceptionStimulusPulse = Mathf.Max(_perceptionStimulusPulse, 0.55f);
                    }
                    if (world.ForegroundApp.HasValue)
                    {
                        string sig = $"{world.ForegroundApp.Value.Process}|{world.ForegroundApp.Value.Title}";
                        if (_lastForegroundSignature != null && sig != _lastForegroundSignature)
                            _perceptionStimulusPulse = Mathf.Max(_perceptionStimulusPulse, 0.85f);
                    }
                }
            }
        }

        if (!_ambientObserving) return;
        if (!_screenAttention.Observing) { _ambientObserving = false; return; }
        if (ChatManager.IsTestMode && now < _phase1aSyntheticUntil) return;
        if ((!allowRadar && _lastForegroundSignature == null) || !CanObserveNonRadar(world))
            CancelAmbientObservation("local perception opportunity closed");
#endif
    }

    private void UpdateAmbientPointerGaze(WorldStateSnapshot world)
    {
        if (_lookAtController == null || _screenAttention == null) return;
#if UNITY_EDITOR || FX_DAILY
        // The daily resident owns cue selection. A parallel direct pointer
        // writer would keep following even after the resident looked away.
        if (R32WorkspaceActive)
        {
            if (_pointerGazeActive && !_m18Gaze && !_screenAttention.Busy && !DialogueOwnsAttention &&
                !(_motion?.HasPhysicalControl ?? false))
                _lookAtController.SetGazeTarget(null, null);
            _pointerGazeActive = false;
            return;
        }
#endif
        bool busyOrPrivate = world.PrivacyProtected || world.InputRhythm.InFlow ||
            world.InputRhythm.KeyboardPerSecond >= 2 || world.InputRhythm.DwellMs >= 2600;
        bool bodyOwned = _screenAttention.Busy || DialogueOwnsAttention || (_motion != null && _motion.HasPhysicalControl);
        if (busyOrPrivate || bodyOwned)
        {
            if (_pointerGazeActive && !bodyOwned)
            {
                _lookAtController.SetGazeTarget(null, null);
                _pointerGazeActive = false;
            }
            return;
        }
        if (!world.Geometry.Valid) return;

        // 3号鼠标节律（零像素元数据）：仅在用户非打字/非心流且鼠标近期有活动时轻柔跟随，超时自动释放回自然待机
        var cursorCell = new DesktopRect(
            world.InputRhythm.CursorX, world.InputRhythm.CursorY,
            world.InputRhythm.CursorX + 1, world.InputRhythm.CursorY + 1);
        if (world.Geometry.TryStageCenter(cursorCell, out int sx, out int sy))
        {
            float headX = _overlayDrawRect.width > 1f ? _overlayDrawRect.x + _overlayDrawRect.width * 0.5f : StageCenter;
            float headY = _overlayDrawRect.height > 1f ? _overlayDrawRect.y + _overlayDrawRect.height * 0.24f : (_pet.petY + _pet.petHeight * 0.24f);
            float spanX = Mathf.Max(220f, Screen.width * 0.35f);
            float spanY = Mathf.Max(180f, Screen.height * 0.35f);
            float nx = Mathf.Clamp((sx - headX) / spanX, -1f, 1f);
            // FuXuanLookAtController convention: targetY > 0 looks down.
            float ny = Mathf.Clamp((sy - headY) / spanY, -1f, 1f);
            _lookAtController.SetGazeTarget(nx, ny);
            _pointerGazeActive = true;
        }
    }

    private static bool CanObserveNonRadar(WorldStateSnapshot state) => state != null && !state.PrivacyProtected &&
        !state.InputRhythm.InFlow && state.InputRhythm.KeyboardPerSecond == 0 && state.InputRhythm.MousePerSecond <= 2 &&
        (DateTime.UtcNow - state.TimestampUtc).TotalSeconds <= 1.5;

    private static bool CanObserveAmbient(WorldStateSnapshot state) => state != null && !state.PrivacyProtected &&
        !state.RadarPaused && !state.InputRhythm.InFlow && (DateTime.UtcNow - state.TimestampUtc).TotalSeconds <= 1;

    private bool TryConsumeAmbientHotspot(bool canObserve, double now, out ScreenHotspot hit)
    {
        hit = default;
        if (_phase1aSynthetic.HasValue)
        {
            ScreenHotspot synthetic = _phase1aSynthetic.Value;
            _phase1aSynthetic = null;
            if (canObserve && now < synthetic.ExpiresAt) { hit = synthetic; return true; }
        }
        WorldStateSnapshot state = _desktopPerception?.Latest;
        if (state == null) return false;

        // 1号前台窗口切换跃迁（无需按 F7 也能自然看一眼新切出的窗口）
        bool dailyWindows=false;
#if UNITY_EDITOR || FX_DAILY
        dailyWindows=_desktopLook!=null && M17Active;
#endif
        if (!dailyWindows && state.ForegroundApp.HasValue)
        {
            string sig = $"{state.ForegroundApp.Value.Process}|{state.ForegroundApp.Value.Title}";
            if (_lastForegroundSignature != null && sig != _lastForegroundSignature &&
                canObserve && CanObserveNonRadar(state) && now >= _nextWindowNoticeAt &&
                state.VisibleWindows.Count > 0)
            {
                _lastForegroundSignature = sig;
                _nextWindowNoticeAt = now + 4.5;
                DesktopRect win = state.VisibleWindows[0].Stage;
                if (win.Width > 0 && win.Height > 0)
                {
                    int wx = Mathf.Clamp((win.Left + win.Right) / 2, 0, Mathf.Max(1, Screen.width - 1));
                    int wy = Mathf.Clamp((win.Top + win.Bottom) / 2, 0, Mathf.Max(1, Screen.height - 1));
                    hit = MakeAmbientHotspot(wx, wy, 0.35, now);
                    return true;
                }
            }
            _lastForegroundSignature = sig;
        }

        if (!_ambientOptIn) return false;
        long newest = _lastAmbientHotspot;
        double greatestArea = 0;
        foreach (var hotspot in state.RadarHotspots)
        {
            newest = Math.Max(newest, hotspot.Id);
            if (!canObserve || !CanObserveAmbient(state) || state.InputRhythm.DwellMs < 550 ||
                hotspot.Id <= _lastAmbientHotspot || hotspot.Transition != RadarTransition.Appeared ||
                !_desktopPerception.IsRecent(hotspot) || hotspot.AreaRatio <= greatestArea ||
                !state.Geometry.TryStageCenter(hotspot.Region, out int x, out int y)) continue;
            greatestArea = hotspot.AreaRatio;
            hit = MakeAmbientHotspot(x, y, hotspot.AreaRatio, now);
        }
        _lastAmbientHotspot = newest;
        return greatestArea > 0;
    }

    private static ScreenHotspot MakeAmbientHotspot(int x, int y, double area, double now) =>
        new ScreenHotspot(new Vector2(x, y), Mathf.Clamp((float)(area * 8), .25f, .8f), now, now + 1.65);

    private void ToggleAmbientPerception()
    {
        if (ChatManager.IsTestMode) return;
        if (_ambientOptIn) { RevokeAmbientPerception(); return; }
        _ambientOptIn = true;
        Debug.Log("[DesktopPerception] Ambient radar authorized for this session");
    }

    private void RevokeAmbientPerception()
    {
        _desktopPerception?.RevokeFocusRoi();
        if (!_ambientOptIn) return;
        _ambientOptIn = false;
#if UNITY_EDITOR || FX_DAILY
        if (_desktopAmbient && (_desktopHit.HasValue || _desktopLook?.Visual==true))
            ClearDesktopLook();
#endif
        BridgeRuntime.Instance?.Control("privacy_revoked");
        _desktopPerception?.SetViewport(Screen.width, Screen.height, false);
        CancelAmbientObservation("local radar authorization revoked");
        Debug.Log("[DesktopPerception] Ambient radar revoked");
    }

    private void RequestFocusRoi()
    {
        if (!_ambientOptIn || ChatManager.IsTestMode || SelectingScreenRegion || ScreenRegionAuthorized ||
            _pet.isDragging || DialogueOwnsAttention) return;
        WorldStateSnapshot state = _desktopPerception?.Latest;
        if (state == null || state.PrivacyProtected || !state.Geometry.Valid) return;
        int x = state.InputRhythm.CursorX, y = state.InputRhythm.CursorY;
        if (_screenAttention.Observing)
        {
            int stageX = Mathf.RoundToInt(_focusStagePoint.x), stageY = Mathf.RoundToInt(_focusStagePoint.y);
            var physical = state.Geometry.ToPhysical(new DesktopRect(stageX, stageY, stageX + 1, stageY + 1));
            x = physical.Left;
            y = physical.Top;
        }
        if (_desktopPerception.RequestFocusRoi(FocusRoiAuthorization.Around(x, y, state.Geometry.PhysicalStage)))
            Debug.Log("[DesktopPerception] One local focus read authorized");
    }

    private void CancelAmbientObservation(string reason)
    {
        if (!_ambientObserving) return;
        _ambientObserving = false;
        BeginAmbientDwell(false);
        _screenAttention.Cancel(Time.realtimeSinceStartupAsDouble, reason);
        _motion?.SetGaze(null, true);
    }

    private void StopDesktopPerception()
    {
        BeginAmbientDwell(false);
        RevokeAmbientPerception();
        _desktopPerception?.Dispose();
        _desktopPerception = null;
        _lastAmbientHotspot = 0;
        _phase1aSynthetic = null;
        _phase1aSyntheticUntil = 0;
    }

    internal bool RunPhase1APerceptionProbe(string command)
    {
        if (!ChatManager.IsTestMode || !IsReady || _screenAttention == null) return false;
        if (command == "status")
        {
            var state = _desktopPerception?.Latest;
            Debug.Log($"[Phase1A] snapshot={state != null} protected={state?.PrivacyProtected} authorized={_ambientOptIn} " +
                      $"observing={_ambientObserving && _screenAttention.Observing} mode={_screenAttention.Mode}");
            return true;
        }
        if (command != "synthetic" || _screenAttention.Busy || !_pet.onGround || _pet.isDragging) return false;

        var radar = new ChangeRadar();
        var pixels = new byte[ChangeRadar.PixelCount];
        var bounds = new DesktopRect(0, 0, Screen.width, Screen.height);
        double now = Time.realtimeSinceStartupAsDouble;
        radar.Compare(pixels, bounds, Array.Empty<DesktopRect>(), now);
        for (int y = 38; y < 56; y++)
        for (int x = 94; x < 120; x++) pixels[y * ChangeRadar.Width + x] = 160;
        var changes = radar.Compare(pixels, bounds, Array.Empty<DesktopRect>(), now);
        radar.Reset();
        if (changes.Length != 1 || !new DesktopGeometry(bounds, Screen.width, Screen.height)
                .TryStageCenter(changes[0].Region, out int stageX, out int stageY)) return false;
        _phase1aSynthetic = MakeAmbientHotspot(stageX, stageY, changes[0].AreaRatio, now);
        _phase1aSyntheticUntil = now + 2;
        return true;
    }
}
