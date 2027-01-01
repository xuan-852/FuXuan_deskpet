using System;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using UnityEngine;

public partial class Model3DRenderer
{
    internal FxServiceAuthority51 ServiceAuthority;

    [SerializeField] private ScreenPerceptionProfile screenPerceptionProfile;
    private IScreenChangeDetector _screenChanges;
    private bool _pixelCapturePaused;
    private int _pixelHitAccepted;
    private float _lastPixHitX = -1f, _lastPixHitY = -1f;
    private IScreenChangeDetector CreateScreenChangeDetector(ScreenPerceptionProfile profile)
    {
#if UNITY_EDITOR || FX_DAILY
        if (_r37Attention is global::FuXuanPet.Core.M4.IContextAttention37 ctx)
            return ctx.CreatePixelDetector(profile);
#endif
        return new ScreenChanges(profile);
    }
    private ScreenAttention _screenAttention;
    private WindowsScreenInput _screenInput;
    private ObservationFootSupport _screenFeet;
    private FuXuanPet.Core.M1.LocomotionProfile _screenLocomotion;
    private Vector2Int _authorizedDisplaySize;
    private double _nextScreenSample;
    private int _screenSpaceVersion;
    private string _screenTracePath;
#if UNITY_EDITOR || FX_DAILY
    private bool _desktopObservationRevoked;
#endif

    public bool ScreenRegionAuthorized => _screenChanges?.Region.HasValue ?? false;
    public bool SelectingScreenRegion => _screenInput?.Selecting ?? false;
    private bool ScreenOwnsPose => _screenAttention?.Busy ?? false;
    private int _pixFormalDrained;

    private void PollScreenPerception()
    {
        if (!IsReady || !_overlayOwnerActive || _lookAtController == null) return;
        if (_screenInput == null)
        {
            if (screenPerceptionProfile == null) screenPerceptionProfile = Resources.Load<ScreenPerceptionProfile>("M2/ScreenPerceptionProfile");
            if (screenPerceptionProfile == null) return;
            _screenInput = new WindowsScreenInput();
            _screenChanges = CreateScreenChangeDetector(screenPerceptionProfile);
            _screenAttention = new ScreenAttention(screenPerceptionProfile, WriteScreenTrace);
        }

        bool probePixels = false;
#if UNITY_EDITOR || FX_DAILY
        probePixels = CeilingProbe.Mode == "C" && CeilingProbe.IsPixelScenario;
        if (probePixels) PollCeilingPixelAuthorization();
#endif
        if (!probePixels)
        {
            if (LifeReview.Empty) return;
            _screenInput.PollShortcuts(AuthorizeScreenRegion, RevokeScreenRegion, () => TryScreenRecall("local shortcut"),
                ToggleAmbientPerception, RevokeAmbientPerception, RequestFocusRoi);
            PollDesktopPerception();
        }
        double now = Time.realtimeSinceStartupAsDouble;
        if (!ScreenRegionAuthorized)
        {
            _pixelCapturePaused = false;
            return;
        }
        if (probePixels)
        {
#if UNITY_EDITOR || FX_DAILY
            // Test source supplies only a stationary mouse fact into the real
            // MouseQuiet formula; formal consumption stays in UpdateScreenObservation.
            _screenInput.PollFixedCursorForIsolatedTest(now, screenPerceptionProfile, new Vector2Int(4, 4));
#endif
        }
        else _screenInput.PollActivity(now, screenPerceptionProfile);
        if (_authorizedDisplaySize != WindowsScreenInput.Size)
        {
            RevokeScreenRegion();
            return;
        }
        // Pre-capture privacy fuse: never capture or diff pixels while privacy
        // blacklist/host pause/suppression/revoke is active. Drop pending hotspots
        // and force fresh baseline so recovery never compares across the veto.
#if UNITY_EDITOR || FX_DAILY
        _pixelCapturePaused = _desktopObservationRevoked || _m17Sense == null || _m17Sense.IsSuppressed;
        if (_pixelCapturePaused)
        {
            _screenChanges.ResetBaseline();
            _desktopHit = null;
            _desktopFresh = false;
            return;
        }
#else
        _pixelCapturePaused = false;
#endif
        if (now < _nextScreenSample || !_screenChanges.TryBegin(out var ticket)) return;
        _nextScreenSample = now + 1d / Mathf.Clamp(screenPerceptionProfile.sampleHz, 0.1f, 2f);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        byte[] pixels;
        bool captured;
#if UNITY_EDITOR || FX_DAILY
        if (probePixels)
        {
            // Synthetic test-pattern frames only (never GDI screen capture on
            // private desktop). Sent through the same ScreenChanges.Submit.
            pixels = CeilingProbe.RenderPixelPattern(CeilingElapsed, ticket.Region.width, ticket.Region.height);
            captured = pixels != null;
            if (captured) _ceilingPixelSamples++;
        }
        else
#endif
        {
            captured = WindowOverlay.TryCaptureScreenRegion(ticket.Region.x, ticket.Region.y, ticket.Region.width, ticket.Region.height, out pixels);
        }
        if (captured) _screenChanges.Submit(ticket, pixels, Time.realtimeSinceStartupAsDouble);
        else if (pixels != null) Array.Clear(pixels, 0, pixels.Length);
#endif
    }

    private void AuthorizeScreenRegion(RectInt rect)
    {
        ClearScreenRegion();
        _authorizedDisplaySize = WindowsScreenInput.Size;
        if (!_screenChanges.Authorize(rect, _authorizedDisplaySize)) return;
#if UNITY_EDITOR || FX_DAILY
        _desktopObservationRevoked = false;
        _m17Sense?.ResumeAfterAuthorization();
#endif
        if (ChatManager.IsTestMode)
            Debug.Log($"[M2.1] region authorized ({rect.x},{rect.y},{rect.width},{rect.height})");
    }

    public void RevokeScreenRegion() => DeactivateScreenRegion(revoked: true);

    // Hiding an overlay also drops all observation history and pixel grants.
    // Unlike F10 it does not create a new user veto on the shared sampler.
    private void DeactivateScreenRegion(bool revoked = false)
    {
#if UNITY_EDITOR || FX_DAILY
        if (revoked)
        {
            _desktopObservationRevoked = true;
            _m17Sense?.RevokeObservation();
        }
        else _m17Sense?.ClearObservation();
#endif
        BridgeRuntime.Instance?.Control("privacy_revoked");
        ClearScreenRegion();
    }

    private void ClearScreenRegion()
    {
#if UNITY_EDITOR || FX_DAILY
        CancelM18();
#endif
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        _court?.Mind?.Clear();
#endif
        _screenInput?.ClearSelection();
        _screenChanges?.Revoke();
        _screenSpaceVersion++;
        _screenAttention?.Cancel(Time.realtimeSinceStartupAsDouble, "screen region authorization revoked");
        _motion?.SetGaze(null, true);
    }

    internal bool TryScreenRecall(string source)
    {
        if (SystemTrayManager.LifeHidden) return false;
        if (_screenAttention == null || _pet == null || _pet.isDragging || _m0GrabProbe != null) return false;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (_court?.Study==true) return CallInRoom();
#endif
        if (ServiceAuthority == null) BridgeRuntime.Instance?.Control("recall");
        double now = Time.realtimeSinceStartupAsDouble;
        bool preempted = _screenAttention.Call(now, source);
        bool returningFromEdge = _stageSide != StageSide.Inside;
#if UNITY_EDITOR || FX_DAILY
        if (ServiceAuthority == null && _m18 != null && M17Active) CancelM18();
#endif
        bool dialogueStarted = BeginDialogueRecall(now, source, preempted, returningFromEdge);
        bool accepted = preempted || dialogueStarted || returningFromEdge;
        if (!accepted) return false;
        if (ServiceAuthority?.InterruptsSession(source, accepted) == true)
            BridgeRuntime.Instance?.Control("recall");
#if UNITY_EDITOR || FX_DAILY
        if (ServiceAuthority != null && _m18 != null && M17Active) CancelM18();
#endif
        _desktopPerception?.RequestAssistant();
        if (_brain != null) _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
        RequestStageReturn();
        _motion?.SetGaze(Vector2.zero, true);
        return true;
    }

    internal void ApplyBridgeInterruption(string reason)
    {
#if UNITY_EDITOR || FX_DAILY
        CancelM18();
#endif
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        _court?.Mind?.Clear();
#endif
        InterruptDialogue(reason ?? "cross-client interruption");
        _screenAttention?.Cancel(Time.realtimeSinceStartupAsDouble, "cross-client interruption");
        _dialogueBubble?.Hide();
        _expressionController?.StopSpeaking();
        if (_pet == null || _pet.isDragging || _m0GrabProbe != null) return;
        _motion?.SetGaze(Vector2.zero, true);
        if (_brain != null) _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
    }

    private float UpdateScreenObservation(bool walking, float pixelsPerMeter, float dt, float ordinaryYaw)
    {
        if (_screenAttention == null || _lookAtController == null) return ordinaryYaw;
        double now = Time.realtimeSinceStartupAsDouble;
        float yaw = Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw);
        bool available = _overlayOwnerActive && _pet.onGround && !_pet.isDragging && !walking &&
            _m0AttentionProbe == null && _m0GrabProbe == null && _m1LandingDemo == null &&
            _m12Locomotion == null && !_microLifeInspection && !(_motionDirector?.IsPlayingAction ?? false);
        bool owned = ScreenOwnsPose;
        if (!available) _screenAttention.Cancel(now, "body occupied");
        _screenAttention.Tick(now, dt, _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg,
            yaw, available
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            , silentResponse: RoomListening
#endif
            );

        bool canObserve = available && !ScreenOwnsPose && !owned && !DialogueOwnsAttention;
#if UNITY_EDITOR || FX_DAILY
        if (_m18 != null && DailyUserActive) canObserve = false;
#endif
        if (owned || ScreenOwnsPose || !canObserve)
        {
            if (_screenChanges.TryConsume(now, out _)) _pixFormalDrained++;
        }
        ScreenHotspot hit;
        bool ambient = TryConsumeAmbientHotspot(canObserve, now, out hit);
        if (ambient || (canObserve && _screenInput.MouseQuiet && _screenChanges.TryConsume(now, out hit)))
        {
            Transform head = _animator != null && _animator.isHuman ? _animator.GetBoneTransform(HumanBodyBones.Head) : null;
#if UNITY_EDITOR || FX_DAILY
            if (ReceiveDesktopHit(hit,ambient)) head=null;
#endif
            if (head != null)
            {
                Vector3 viewport = _overlayCamera.WorldToViewportPoint(head.position);
                Vector2 anchor = new Vector2(_overlayDrawRect.x + viewport.x * _overlayDrawRect.width,
                    _overlayDrawRect.y + (1f - viewport.y) * _overlayDrawRect.height);
                Vector2 offset = (hit.Pixel - anchor) / pixelsPerMeter;
                var point = new StagePoint(head.position + new Vector3(offset.x, -offset.y, screenPerceptionProfile.screenDepthMeters),
                    _screenSpaceVersion);
                float interest = offset.magnitude + (_screenInput.ForegroundChanged ? .1f : 0f);
                if (_screenAttention.Offer(hit, point, Mathf.Clamp01(interest), now,
                    _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg, yaw,
                    ambient, upperBodyOnly: _motion?.SeatSupport == true))
                {
                    _stageObservationX = hit.Pixel.x;
                    _ambientObserving = ambient;
                    BeginAmbientDwell(ambient);
                    _focusStagePoint = hit.Pixel;
                }
            }
        }

        if (!ScreenOwnsPose || !available)
        {
            if (owned) _motion?.SetGaze(null, true);
#if UNITY_EDITOR || FX_DAILY
            if (_m18 != null && M17Active) PresentM18Gaze(available);
#endif
            if (_screenFeet != null && _screenFeet.enabled) _screenFeet.enabled = false;
            return ordinaryYaw;
        }

        if (!_screenAttention.Target.HasValue)
        {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (RoomListening)
            {
                _motion?.SetGaze(new Vector2(Mathf.Clamp(-yaw/25,-1,1),0),true);
                return _court.Mind.Carry.Yaw;
            }
#endif
            _motion?.SetGaze(Vector2.zero, true);
            return 0f;
        }

        Vector3 target = _screenAttention.Target.Value.Position;
        Transform eyes = _animator.GetBoneTransform(HumanBodyBones.Head);
        Vector3 toward = target - eyes.position;
        Vector3 horizontal = Vector3.ProjectOnPlane(toward, Vector3.up);
        float worldYaw = Vector3.SignedAngle(Vector3.back, horizontal, Vector3.up);
        float remainingYaw = Mathf.DeltaAngle(yaw, worldYaw);
        float pitch = -Mathf.Atan2(toward.y, horizontal.magnitude) * Mathf.Rad2Deg;
        var gaze = new Vector2(Mathf.Clamp(-remainingYaw / 28f, -1f, 1f), Mathf.Clamp(pitch / 29f, -1f, 1f));
        _ambientAim = ClampBoundaryGaze(gaze);
        _ambientAimFrame = _bodyPoseCommit != null && !_bodyPoseCommit.PresentingSeed ? Time.frameCount : -1;
        _motion?.SetGaze(_ambientAim, _screenAttention.Mode != ObservationMode.Glance);
        if (!_screenAttention.PinsFeet || now - _screenAttention.ObservationStartedAt < screenPerceptionProfile.turnDelaySeconds)
            return 0f;

        if (_brainActive) return Mathf.Clamp(worldYaw * .92f, -screenPerceptionProfile.maxBodyYaw, screenPerceptionProfile.maxBodyYaw);
        if (_screenFeet == null)
        {
            _screenFeet = FxAvatar.Add<ObservationFootSupport>(_modelRoot);
            _screenFeet.enabled = false;
            _bodyPoseCommit?.RegisterLayer(_screenFeet, FxPose.Role.FootSupport);
            _screenLocomotion = locomotionProfile != null ? locomotionProfile :
                Resources.Load<FuXuanPet.Core.M1.LocomotionProfile>("M1/LocomotionProfile");
        }
        _screenFeet.Begin(_animator, _proceduralMotion.LocalCharacterForward, _screenLocomotion);
        return Mathf.Clamp(worldYaw * .92f, -screenPerceptionProfile.maxBodyYaw, screenPerceptionProfile.maxBodyYaw);
    }

    private void WriteScreenTrace(string row)
    {
        if (_screenTracePath == null) return;
        try { File.AppendAllText(_screenTracePath, row + Environment.NewLine); }
        catch (IOException) { _screenTracePath = null; }
        catch (UnauthorizedAccessException) { _screenTracePath = null; }
    }
}
