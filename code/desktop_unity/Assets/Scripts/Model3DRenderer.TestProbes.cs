using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using UnityEngine;

public partial class Model3DRenderer
{
    internal bool StartM1LandingProbe()
    {
        if (!ChatManager.IsTestMode || !IsReady || !_overlayOwnerActive || _m1LandingDemo != null ||
            _m0GrabProbe != null || _m0AttentionProbe != null || _animator == null || !_animator.isHuman)
            return false;

        var profile = landingProfile != null ? landingProfile :
            Resources.Load<FuXuanPet.Core.M1.M1LandingProfile>("M1/LandingProfile");
        AnimationClip clip = profile != null ? profile.landingCushionClip : null;
        if (clip == null || clip.legacy || clip.length <= 0f)
            return false;

        EndDesktopTravel();
        _m1LandingFacing = _modelRoot.transform.rotation;
        _m1PriorCameraColor = _overlayCamera.backgroundColor;
        _overlayCamera.backgroundColor = new Color(0.12f, 0.105f, 0.145f, 1f);
        _m1RestoreProcedural = _proceduralMotion.enabled;
        _proceduralMotion.enabled = false;
        _m1LandingDemo = FuXuanPet.Core.M1.M1LandingDemo.Create();
        _m1LandingBridge = new FuXuanPet.Core.M1.M1AnimationBridge(_animator,
            _m1LandingDemo.Contact, clip, profile.fadeIn, profile.fadeOut, profile.blendCurve);
        return true;
    }

    internal bool StartM12Locomotion(bool fullBody)
    {
        if (!ChatManager.IsTestMode || !IsReady || !_overlayOwnerActive || _m12Locomotion != null ||
            _m1LandingDemo != null || _m0GrabProbe != null || _m0AttentionProbe != null ||
            _m12RestFeet == null)
            return false;

        var profile = locomotionProfile != null ? locomotionProfile :
            Resources.Load<FuXuanPet.Core.M1.LocomotionProfile>("M1/LocomotionProfile");
        if (profile == null || profile.turnLeftClip == null || profile.turnRightClip == null ||
            profile.walkStartClip == null || profile.walkLoopClip == null || profile.walkStopClip == null)
            return false;

        EndDesktopTravel();
        _m12PriorProcedural = _proceduralMotion.enabled;
        _m12PriorCameraColor = _overlayCamera.backgroundColor;
        _hasScreenAnchor = false;
        _proceduralMotion.enabled = false;
        if (fullBody) _overlayCamera.backgroundColor = new Color(0.12f, 0.105f, 0.145f, 1f);
        _m12Locomotion = new FuXuanPet.Core.M1.M1LocomotionDemo(_modelRoot.transform,
            _animator, profile, fullBody, _proceduralMotion.LocalCharacterForward, _m12RestFeet);
        return true;
    }

    internal bool StopM12Locomotion() => _m12Locomotion != null && _m12Locomotion.RequestStop();

    internal bool StartMicroLifeInspection(int seed)
    {
        if (!ChatManager.IsTestMode || !IsReady || !_overlayOwnerActive || _microLifeInspection ||
            _m0AttentionProbe != null || _m0GrabProbe != null || _m1LandingDemo != null || _m12Locomotion != null ||
            _microLife == null || !_microLife.ResetSignals(seed, true))
            return false;
        EndDesktopTravel();
        _microLifeInspection = true;
        if (_motionDirector != null)
        {
            _microLifePriorAutonomousIdle = _motionDirector.enableAutonomousIdle;
            _motionDirector.enableAutonomousIdle = false;
            StopAction(immediate: true);
        }
        _microLifePriorBackground = _overlayCamera.backgroundColor;
        _overlayCamera.backgroundColor = new Color(0.12f, 0.105f, 0.145f, 1f);
        _hasScreenAnchor = false;
        return true;
    }

    internal bool SetMicroLifeInspectionGaze(bool active)
    {
        if (!_microLifeInspection) return false;
        _microLifeGaze = active;
        _lookAtController.SetGazeTarget(active ? 0.82f : (float?)null, active ? -0.30f : (float?)null);
        return true;
    }

    internal bool EndMicroLifeInspection()
    {
        if (!_microLifeInspection) return false;
        SetMicroLifeInspectionGaze(false);
        FinishM12Locomotion();
        if (_motionDirector != null) _motionDirector.enableAutonomousIdle = _microLifePriorAutonomousIdle;
        _microLifeInspection = false;
        _overlayCamera.backgroundColor = _microLifePriorBackground;
        _hasScreenAnchor = false;
        return true;
    }

    internal bool FinishM12Locomotion()
    {
        if (_m12Locomotion == null) return false;
        _m12Locomotion.Dispose();
        _m12Locomotion = null;
        if (_proceduralMotion != null) _proceduralMotion.enabled = _m12PriorProcedural;
        if (_overlayCamera != null) _overlayCamera.backgroundColor = _m12PriorCameraColor;
        _hasScreenAnchor = false;
        return true;
    }

    private void FinishM1LandingProbe()
    {
        if (_m1LandingBridge == null && _m1LandingDemo == null) return;
        _m1LandingBridge?.Dispose();
        _m1LandingBridge = null;
        if (_overlayCamera != null) _overlayCamera.backgroundColor = _m1PriorCameraColor;
        if (_proceduralMotion != null)
            _proceduralMotion.enabled = _m1RestoreProcedural;
        if (_m1LandingDemo != null) Destroy(_m1LandingDemo.gameObject);
        _m1LandingDemo = null;
    }

    internal bool TryGetM0MouseReplay(bool limit, out Vector2 start, out Vector2 end)
    {
        start = end = Vector2.zero;
        if (!UsesM0MouseGrab || !IsReady || !FuXuanPet.Core.M0.M0GrabProbe.CanBind(_animator))
            return false;
        start = M0AnchorScreenPoint(M0MouseAnchors()[limit ? 1 : 0]);
        float pixelsPerMeter = FuXuan3DDefaults.BasePixelHeight * Mathf.Max(0.25f, modelScale) / Mathf.Max(0.5f, _modelHeightMeters);
        end = start + new Vector2(0.025f, limit ? -0.72f : -0.24f) * pixelsPerMeter;
        return true;
    }

    internal bool StartM0GrabProbe(string scenario)
    {
        if (!ChatManager.IsTestMode || !IsReady || _m0AttentionProbe != null || _m0GrabProbe != null ||
            !FuXuanPet.Core.M0.M0GrabProbe.CanBind(_animator) ||
            !System.Enum.TryParse(scenario, ignoreCase: true, out FuXuanPet.Core.M0.M0GrabProbe.Scenario mode) ||
            !System.Enum.IsDefined(typeof(FuXuanPet.Core.M0.M0GrabProbe.Scenario), mode))
            return false;

        if (mode == FuXuanPet.Core.M0.M0GrabProbe.Scenario.Mouse)
            return false;
        EndDesktopTravel();
        StartM0Grab(mode, null);
        return true;
    }

    internal bool StartM0AttentionProbe(bool interrupt)
    {
        if (!ChatManager.IsTestMode || !IsReady || _lookAtController == null ||
            _m0AttentionProbe != null || _m0GrabProbe != null)
            return false;

        EndDesktopTravel();
        string name = interrupt ? "m0-attention-interrupt" : "m0-attention-control";
        string directory = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures", name);
        if (System.IO.Directory.Exists(directory))
        {
            directory += "-" + System.Guid.NewGuid().ToString("N");
            name = System.IO.Path.GetFileName(directory);
        }
        System.IO.Directory.CreateDirectory(directory);
        string trace = System.IO.Path.Combine(directory, "trace.jsonl");
        var probe = new FuXuanPet.Core.M0.M0AttentionProbe(interrupt, Time.realtimeSinceStartupAsDouble,
            line => System.IO.File.AppendAllText(trace, line + "\n"));
        _m0AttentionProbe = probe;
        var stage = _modelRoot.AddComponent<FuXuanPet.Core.M0.M0GazeTurnView>();
        string spatialTrace = System.IO.Path.Combine(directory, "space.jsonl");
        if (stage.Initialize(_modelRoot.transform, _animator, _overlayCamera, _proceduralMotion.LocalCharacterForward,
            () => _m0AttentionProbe != null && _m0AttentionProbe.HasGaze, () => _overlayDrawRect.size,
            line => System.IO.File.AppendAllText(spatialTrace, line + "\n")))
        {
            _m0GazeTurn = stage;
            _bodyPoseCommit?.RegisterLayer(stage);
        }
        else
            Destroy(stage);
        StartSnapshotBurst(name, 5.5f, 15);
        StartCoroutine(FinishM0AttentionProbe(probe));
        return true;
    }

    private System.Collections.IEnumerator FinishM0AttentionProbe(FuXuanPet.Core.M0.M0AttentionProbe probe)
    {
        while (!probe.Complete)
            yield return null;

        float stepDeadline = Time.realtimeSinceStartup + 1f;
        while (_m0GazeTurn != null && _m0GazeTurn.HasPendingStep && Time.realtimeSinceStartup < stepDeadline)
            yield return null;

        _m0AttentionProbe = null;
        if (_m0GazeTurn != null) Destroy(_m0GazeTurn);
        _m0GazeTurn = null;
        SetEyeTarget(null, null);
    }

    internal bool PrepareScreenGoldenScene()
    {
        if (!ChatManager.IsTestMode || !IsReady || !_overlayOwnerActive || _pet == null || !_pet.onGround)
            return false;
        EndDesktopTravel();
        if (_screenAttention != null && !ScreenOwnsPose && !ScreenRegionAuthorized)
            _screenAttention = new ScreenAttention(screenPerceptionProfile, WriteScreenTrace, 104);
        _dialogueSuppressed = true;
        _screenTracePath = Path.Combine(DataPathConfig.DataRoot, "m2.1-golden-scene.jsonl");
        _pet.petX = Mathf.RoundToInt(Screen.width * 0.44f) - _pet.petWidth / 2;
        if (_motionDirector != null) _motionDirector.enableAutonomousIdle = false;
        StopAction(immediate: true);
        return true;
    }

    private LookBackBenchmarkLayer _lookBackBenchmark;
    private LookBackBenchmarkLayer.BenchmarkSpec _lookBackSpec;
    private string _lookBackScaleMode = "desktop";
    private bool _lookBackScenePrepared, _lookBackReferenceArmed;
    private bool _lookBackFramingLogPending;
    private int _lookBackFramingReadyFrame;

    internal bool PrepareDialogueGoldenScene()
    {
        if (!PrepareScreenGoldenScene()) return false;
        _dialogueSuppressed = false;
        _screenTracePath = Path.Combine(DataPathConfig.DataRoot, "m2.2-dialogue.jsonl");
        modelScale = 1.58f;
        _pet.petX = Mathf.RoundToInt(Screen.width * .40f) - _pet.petWidth / 2;
        return EnsureDialogue();
    }

    internal bool PrepareLookBackBenchmarkScene(bool closeup)
    {
        if (!ChatManager.IsTestMode || DialogueActive || ScreenOwnsPose || ScreenRegionAuthorized ||
            !PrepareScreenGoldenScene()) return false;
        StopLookBackReference("reframe");
        _lookBackScenePrepared = false;
        _lookBackSpec = LookBackBenchmarkLayer.LoadDefaultSpec();
        if (_lookBackSpec == null || !EnsureDialogue()) return false;
        _dialogueSuppressed = false;
        _lookBackScaleMode = closeup ? "closeup" : "desktop";
        _screenTracePath = Path.Combine(DataPathConfig.DataRoot, $"a1-lookback-{_lookBackScaleMode}.jsonl");
        modelScale = closeup ? 1.58f : 1.0f;
        _pet.petX = Mathf.RoundToInt(Screen.width * .42f) - _pet.petWidth / 2;
        _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
        _smoothYaw = _frontFacingYaw;
        _lastWalkFacingSign = 0f;
        _lookBackFramingLogPending = true;
        _lookBackFramingReadyFrame = Time.frameCount + 2;
        _lookBackScenePrepared = true;
        return true;
    }

    internal bool StartLookBackObservation()
    {
        if (!ChatManager.IsTestMode || !_lookBackScenePrepared || _screenAttention == null ||
            _lookBackFramingLogPending || DialogueActive || !_pet.onGround || _pet.isDragging) return false;
        double now = Time.realtimeSinceStartupAsDouble;
        float yaw = Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw);
        Vector3 direction = Quaternion.Euler(0f, _lookBackSpec.observationYawDeg, 0f) * Vector3.back;
        var target = new StagePoint(_dialogueHead.position + direction * screenPerceptionProfile.screenDepthMeters,
            _screenSpaceVersion);
        var hotspot = new ScreenHotspot(_overlayDrawRect.center, 1f, now, now + screenPerceptionProfile.targetTtlSeconds);
        Debug.Log($"[A1LookBack] synthetic observation angle={_lookBackSpec.observationYawDeg:F1} root_yaw={yaw:F1}");
        return _screenAttention.Offer(hotspot, target, 1f, now,
            _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg, yaw);
    }

    internal bool ArmLookBackReference()
    {
        if (!ChatManager.IsTestMode || !_lookBackScenePrepared || (_lookBackBenchmark?.IsActive ?? false))
            return false;
        _lookBackReferenceArmed = true;
        return true;
    }

    internal bool StartLookBackReference()
    {
        if (!ChatManager.IsTestMode || _modelRoot == null || _bodyPoseCommit == null) return false;
        _lookBackReferenceArmed = false;
        if (_lookBackBenchmark == null)
        {
            _lookBackBenchmark = _modelRoot.GetComponent<LookBackBenchmarkLayer>()
                                 ?? _modelRoot.AddComponent<LookBackBenchmarkLayer>();
            _lookBackBenchmark.Bind(_lookAtController);
            _bodyPoseCommit.RegisterLayer(_lookBackBenchmark);
            _motionSynergy?.SetBenchmarkLayer(_lookBackBenchmark);
        }
        bool started = _lookBackBenchmark.StartReference(_dialogueTurn, _lookBackSpec);
        Debug.Log($"[A1LookBack] ref_started={started} scale_mode={_lookBackScaleMode} turn={_dialogueTurn}");
        return started;
    }

    internal bool InterruptLookBackReference()
    {
        if (!ChatManager.IsTestMode || _lookBackBenchmark == null || !_lookBackBenchmark.IsActive) return false;
        _dialogueTurn++;
        return _lookBackBenchmark.InterruptByDialogueTurn(_dialogueTurn);
    }

    internal void StopLookBackReference(string reason)
    {
        _lookBackReferenceArmed = false;
        _lookBackBenchmark?.CancelImmediate(reason);
    }

    private void StepLookBackBenchmark()
    {
        if (_lookBackFramingLogPending && Time.frameCount >= _lookBackFramingReadyFrame && _overlayDrawRect.height > 1f)
        {
            _lookBackFramingLogPending = false;
            bool clipped = _overlayDrawRect.yMax > Screen.height + 1f || _overlayDrawRect.yMin < -1f;
            Debug.Log($"[A1LookBack] scene_ready scale_mode={_lookBackScaleMode} modelScale={modelScale:F2} " +
                      $"res={Screen.width}x{Screen.height} dpi={Screen.dpi:F0} " +
                      $"visible_px_h={_overlayDrawRect.height:F1} clipped={clipped}");
        }

        bool playing = _lookBackBenchmark?.IsActive ?? false;
        if (!playing && !_lookBackReferenceArmed) return;
        if ((_pet != null && _pet.isDragging) || _m0GrabProbe != null)
        {
            StopLookBackReference("grab");
            return;
        }
        if (!playing) return;
        if (_lookBackBenchmark.ActiveDialogueTurn != _dialogueTurn)
        {
            _lookBackBenchmark.InterruptByDialogueTurn(_dialogueTurn);
        }
        _lookBackBenchmark.Step(Time.unscaledDeltaTime);
        while (_lookBackBenchmark.TryConsumeKeyframeCapture(out string tag))
            StartCoroutine(CaptureLookBackKeyframe(_lookBackScaleMode, tag, _lookBackBenchmark.ElapsedSec));
    }

    internal bool PrepareStageReview(bool right)
    {
        if (stageBoundaryProfile == null || ScreenOwnsPose || ScreenRegionAuthorized || !PrepareScreenGoldenScene())
            return false;
        EndDesktopTravel();
        ResetStageTravel();
        _stageEvent = null;
        if (_stageReviewProfile == null) _stageReviewProfile = Instantiate(stageBoundaryProfile);
        // Two on-monitor crop lines allow Windows to deliver pointer coordinates on either side.
        _stageReviewProfile.leftEdge = .235f;
        _stageReviewProfile.rightEdge = .765f;
        _stageReview = true;
        _dialogueSuppressed = false;
        _screenTracePath = Path.Combine(DataPathConfig.DataRoot, "m3-edge-occlusion-peek.jsonl");
        modelScale = 1.42f;
        var stage = StageSpace;
        StageSide side = right ? StageSide.Right : StageSide.Left;
        _pet.petX = stage.InsideGoal(side, Mathf.Max(48, StageSafeClearance)) - _pet.petWidth / 2;
        _pet.petVx = 0;
        _hasScreenAnchor = false;
        return true;
    }

    internal bool StartStageReviewTravel(bool right)
    {
        if (!_stageReview || !ChatManager.IsTestMode || !_pet.onGround || _pet.isDragging || StageSpace.CrossDepth <= 0)
            return false;
        HasPeekIntent = true;
        MoveStageTo(StageSpace.OutsideGoal(right ? StageSide.Right : StageSide.Left, StageRestDepth));
        return true;
    }

    internal bool TryFindStageReviewPoint(bool exposed, out Vector2Int point)
    {
        point = default;
#if !UNITY_EDITOR
        if (!(_stageReview || _v1ReviewHold) || !ChatManager.IsTestMode || _stageSide == StageSide.Inside || _nativeOverlay == null)
            return false;
        var stage = StageSpace;
        int edge = _stageSide == StageSide.Left ? stage.Left : stage.Right;
        int direction = _stageSide == StageSide.Left ? 1 : -1;
        if (!exposed) direction = -direction;
        int centerY = Mathf.RoundToInt(_inputBounds.yMin + _inputBounds.height * .24f);
        for (int ring = 0; ring <= 44; ring += 2)
        for (int dx = 4; dx <= 96; dx += 2)
        {
            int x = edge + direction * dx;
            if (stage.ContainsX(x) != exposed) continue;
            int sign = (ring / 2) % 2 == 0 ? 1 : -1;
            var sample = new Vector2Int(x, centerY + sign * ring);
            if (!_nativeOverlay.TryReadPresentedAlpha(sample, out byte alpha) || alpha < BoundaryProfile.hitAlpha) continue;
            point = sample;
            return true;
        }
#endif
        return false;
    }

    internal bool PositionV1Review()
    {
        if (!ChatManager.IsTestMode || _desktopActions == null || !_pet.onGround || _pet.isDragging)
            return false;
        EndDesktopTravel();
        ResetStageTravel();
        _v1ReviewHold = true;
        _stageEvent = null;
        _pet.petX = Mathf.RoundToInt(Screen.width * .08f) - _pet.petWidth / 2;
        _pet.Resume();
        _pet.petVx = 0;
        StopAction(immediate: true);
        if (_motionDirector != null) _motionDirector.enableAutonomousIdle = false;
        _screenTracePath = System.IO.Path.Combine(DataPathConfig.DataRoot, "v1-main-integration.jsonl");
        return true;
    }

    internal bool TryGetV1LiftReview(out Vector2 start, out Vector2 end)
    {
        if (!TryGetM0MouseReplay(false, out start, out end) || !_v1ReviewHold) return false;
        float pixelsPerMeter = FuXuan3DDefaults.BasePixelHeight * modelScale / _modelHeightMeters;
        end.y = start.y - pixelsPerMeter * landingProfile.maxMouseLift * .82f;
        return true;
    }

    internal bool WalkV1ReviewEdge(bool right)
    {
        if (!ChatManager.IsTestMode || !_v1ReviewHold || !_pet.onGround || _pet.isDragging) return false;
        ResetStageTravel();
        HasPeekIntent = StageSpace.CrossDepth > 0;
        _pet.StartGroundTask(right ? DesktopPet.GroundTask.MoveRightEdge : DesktopPet.GroundTask.MoveLeftEdge);
        return true;
    }

    internal bool PrepareV1StagePatrol(bool right, bool recovery)
    {
        if (BoundaryProfile == null || !PositionV1Review()) return false;
        StageSide side = right ? StageSide.Right : StageSide.Left;
        int direction = right ? 1 : -1;
        int safeEdge = StageSpace.InsideGoal(side, StageSafeClearance);
        int startingCenter = recovery ? StageSpace.OutsideGoal(side, 24) : safeEdge - 96 * direction;
        _pet.petX = startingCenter - _pet.petWidth / 2;
        if (!recovery)
            _pet.StartGroundTask(right ? DesktopPet.GroundTask.MoveRightEdge : DesktopPet.GroundTask.MoveLeftEdge);
        return ReportV1StageState();
    }

    internal bool ReportV1StageState()
    {
        if (!ChatManager.IsTestMode || !IsReady || BoundaryProfile == null) return false;
        var stage = StageSpace;
        Debug.Log($"[V1Stage] center={StageCenter} safeLeft={stage.InsideGoal(StageSide.Left, StageSafeClearance)} " +
                  $"safeRight={stage.InsideGoal(StageSide.Right, StageSafeClearance)} peek={HasPeekIntent} returning={StageReturnInProgress} " +
                  $"vx={_pet.petVx} neural={IsNeuralMotionActive}");
        return true;
    }

    private void ResetStageTravel()
    {
        HasPeekIntent = false;
        _stageGoalX = null;
        _stageReturnSide = StageSide.Inside;
        _stageReturning = false;
    }
}
