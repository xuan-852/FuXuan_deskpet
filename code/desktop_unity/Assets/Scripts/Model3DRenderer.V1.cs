using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using Newtonsoft.Json;
using System.IO;
using UnityEngine;

public partial class Model3DRenderer
{
    private DesktopActionChunks _desktopActions;
    private MotionCerebellum _motion;
    private bool _desktopGrab => _motion?.HasPhysicalControl ?? false;
    private bool _desktopTravelWriterWasEnabled;
    private int _desktopTravelStartX, _desktopTravelGoalX, _desktopTravelSign;
    private float _desktopTravelStartWorldX, _desktopTravelPixelsPerMeter;
    private bool _v1ReviewHold;
    private ActionChunkBridge _brain;
    private int _neuralAuditSeed;
    private int _neuralAuditTick;
    private int _neuralAuditBlock;
    private int _neuralAuditPoseTick;
    private string _neuralAuditScenario;
    private string _neuralAuditPath;
    private MotionMatchingProvider _matchingSource;
    private ClothStageMotion? _clothStageMotion;
    private NeuralActionChunkSource _neuralSource;
    private System.Threading.Tasks.Task<NeuralActionChunkSource> _neuralLoad;
    private bool _watchMotionModel;
    private double _nextMotionModelCheck;
    private System.DateTime _motionManifestTime;
    private MotionBrainProfile _brainProfile;
    private bool _brainActive => _motion?.UsesLocomotion ?? false;
    private float _brainPixelRemainder, _brainObservationYaw;
    private int _brainDirection, _brainGoal;
    private bool RuleTravel => _desktopActions?.Travel != null;
    internal bool OwnsDesktopTravel => RuleTravel || _brainActive || (_motion?.MaintainsPosture ?? false);
    internal bool HoldsDesktopGroundIntent => RuleTravel || _brainDirection != 0 || _v1ReviewHold || _perchOwnsAutonomy ||
#if UNITY_EDITOR || FX_DAILY
        // Keep the daily ground intent through cold start and hard worker
        // faults as well. Landing and unpause must not draw a random walk.
        R32DailyActive || _m17 != null ||
#endif
        (_motion?.MaintainsPosture ?? false);
    private static bool LegacyMouseProbe => ChatManager.IsTestMode &&
        System.Environment.GetEnvironmentVariable("FU_XUAN_M0_MOUSE") == "1";

    private void InitializeDesktopActions()
    {
        if (!M0GrabProbe.CanBind(_animator)) return;
        if (landingProfile == null) landingProfile = Resources.Load<M1LandingProfile>("M1/LandingProfile");
        if (locomotionProfile == null) locomotionProfile = Resources.Load<LocomotionProfile>("M1/LocomotionProfile");
        if (landingProfile == null || landingProfile.landingCushionClip == null ||
            landingProfile.landingCushionClip.legacy || landingProfile.landingCushionClip.length <= 0f) return;
        _m12RestFeet = M1LocomotionDemo.CaptureRestFeet(_modelRoot.transform, _animator);
        _desktopActions = new DesktopActionChunks(_animator, landingProfile);
        _brainProfile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        var rig = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        if (_brainProfile != null && rig != null)
        {
            var bridge = new ActionChunkBridge(_animator, rig, _brainProfile);
            if (bridge.TryEnableConfigured(0))
            {
                _brain = bridge;
                _matchingSource = (MotionMatchingProvider)bridge.Source;
            }
            if (_brain != null) _springBone.TurnTuning = _brainProfile;
        }
        Debug.Log(_brain == null ? "[DesktopMotion] V1 rules" : "[DesktopMotion] MotionMatchingProvider");
        _watchMotionModel = _brain != null && System.Environment.GetEnvironmentVariable("FU_XUAN_NEURAL_MOTION") == "1";
        _desktopActions.Contact.OnLanded += impact =>
        {
            if (_v1ReviewHold)
                Debug.Log($"[V1] desktop touchdown speed={impact.ImpactSpeed:F2} weight={impact.ImpactIntensity:F2}");
        };
        Debug.Log("[V1] desktop actions ready");
    }

    private void StepDesktopActions()
    {
        _clothStageMotion = null;
#if UNITY_EDITOR || FX_DAILY
        if (_m17 != null && StepM17()) return;
        if (_m17 == null && R32DailyActive) StepMatchingResident();
#endif
        if (!_overlayOwnerActive || _desktopActions == null) return;
        if (_desktopGrab)
        {
            if (!_motion.GrabCanFinish)
            {
                _motion.StepGrab(Time.realtimeSinceStartupAsDouble, Time.fixedDeltaTime);
                return;
            }
            FinishPresentedGrab(FuXuan3DDefaults.BasePixelHeight * Mathf.Max(.25f, modelScale) /
                Mathf.Max(.5f, _modelHeightMeters));
        }

        if (_stageReview || _m0GrabProbe != null || _m0AttentionProbe != null ||
            _m1LandingDemo != null || _m12Locomotion != null || _microLifeInspection || BoundaryProfile == null)
            return;

        bool canStep = _pet.onGround && !_pet.isDragging && !_ownsImportedMovementLock &&
            !_pet.IsActionMovementLocked && !_debugYawOffsetDeg.HasValue;
        if (!canStep)
        {
            EndDesktopTravel();
            return;
        }

        if (_brain != null && !_stageReview)
        {
            StepBrain();
            return;
        }

        var travel = _desktopActions.Travel;
        int direction = !_pet.isPaused && (StageReturnInProgress || (!ScreenOwnsPose && !DialogueOwnsAttention))
            ? System.Math.Sign(_pet.petVx) : 0;
        if (travel == null)
        {
            if (direction == 0 || locomotionProfile == null) return;
            int center = StageCenter;
            var stage = StageSpace;
            int goal = _stageGoalX ?? ResolveDesktopTravelGoal(stage, center, direction);
            if (direction * (goal - center) <= 0)
            {
                _stageGoalX = null;
                _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
                return;
            }

            _desktopTravelGoalX = goal;
            _desktopTravelStartX = center;
            _desktopTravelSign = direction;
            _desktopTravelPixelsPerMeter = FuXuan3DDefaults.BasePixelHeight * Mathf.Max(.25f, modelScale) / _modelHeightMeters;
            _modelRoot.transform.SetPositionAndRotation(isolatedWorldOrigin, Quaternion.Euler(0f, _frontFacingYaw, 0f));
            _desktopTravelStartWorldX = _modelRoot.transform.position.x;
            _desktopTravelWriterWasEnabled = _proceduralMotion.enabled;
            _proceduralMotion.enabled = false;
            _desktopActions.BeginTravel(_modelRoot.transform, locomotionProfile, _proceduralMotion.LocalCharacterForward,
                _m12RestFeet, (goal - center) / _desktopTravelPixelsPerMeter, _v1ReviewHold);
            travel = _desktopActions.Travel;
        }
        else if (direction != _desktopTravelSign)
        {
            travel.StopDesktop();
        }

        travel.AdvanceFixed(Time.fixedDeltaTime);
        _pet.petX = Mathf.RoundToInt(DesktopTravelScreenX(travel.DesktopFixedX)) - _pet.petWidth / 2;
        if (!travel.Finished) return;

        EndDesktopTravel();
        if (_stageGoalX == _desktopTravelGoalX) _stageGoalX = null;
        if (direction == _desktopTravelSign)
            _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
    }

    private int ResolveDesktopTravelGoal(DesktopStageSpace stage, int center, int direction)
    {
        bool edgeTask = _pet.currentTask == DesktopPet.GroundTask.MoveLeftEdge ||
            _pet.currentTask == DesktopPet.GroundTask.MoveRightEdge;
        if (edgeTask)
        {
            StageSide side = direction < 0 ? StageSide.Left : StageSide.Right;
            return stage.EdgeTravelGoal(side, StageSafeClearance, HasPeekIntent, StageRestDepth);
        }

        int distance = _pet.RemainingTimedWalkPixels;
        int target = center + direction * distance;
        return HasPeekIntent && stage.CrossDepth > 0 ? stage.CrossClamp(target) : stage.InsideClamp(target, StageSafeClearance);
    }

    private float DesktopTravelScreenX(float worldX) =>
        StageSpace.ClampTravelStep(StageCenter,
            Mathf.Clamp(_desktopTravelStartX + (worldX - _desktopTravelStartWorldX) * _desktopTravelPixelsPerMeter,
                Mathf.Min(_desktopTravelStartX, _desktopTravelGoalX), Mathf.Max(_desktopTravelStartX, _desktopTravelGoalX)),
            HasPeekIntent, StageSafeClearance);

    private void EndDesktopTravel()
    {
        _clothStageMotion = null;
        if (_brainActive)
        {
            _motion.SuspendLocomotion();
            _brainDirection = 0;
            _brainPixelRemainder = _brainObservationYaw = 0;
        }
        if (!RuleTravel) return;
        _desktopActions.EndTravel();
        _lastWalkFacingSign = 0f;
        _proceduralMotion.enabled = _desktopTravelWriterWasEnabled;
    }

    private void PresentDesktopActions()
    {
        if (!_overlayOwnerActive || _motion == null) return;
        if (_motion.UpdatePresentation(Time.deltaTime, FixedFrameRemainder(), Time.realtimeSinceStartupAsDouble) && _v1ReviewHold)
            Debug.Log("[V1] landing pose returned");
    }

    private void UpdateDiagnosticPose()
    {
        IPoseSource diagnostic = !_desktopGrab && _m0GrabProbe != null ? _m0GrabProbe :
            _m1LandingDemo != null ? _m1LandingBridge : (IPoseSource)_m12Locomotion;
        _motion?.SetDiagnosticPose(diagnostic);
    }

    private void StepBrain()
    {
        var token = _screenAttention?.CurrentControl ?? default;
        if (!_motion.BeginLocomotionStep(token, Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw))) return;
        if (token.Authority == ControlAuthority.Autonomous && !DialogueOwnsAttention)
        {
            WatchMotionModel();
            CompleteNeuralLoad();
        }
        var source = _brain.Source;
        if (_bodyPoseCommit.PresentingSeed) return;
        bool returningToStage = StageReturnInProgress;
        int sign = !_pet.isPaused && (returningToStage || (!ScreenOwnsPose && !DialogueOwnsAttention))
            ? System.Math.Sign(_pet.petVx) : 0;
        if (sign != 0 && (sign != _brainDirection || _stageGoalX.HasValue))
            _brainGoal = _stageGoalX ?? ResolveDesktopTravelGoal(StageSpace, StageCenter, sign);
        bool edgeAdjustment = HasPeekIntent && !returningToStage && sign == 0 && _stageSide != StageSide.Inside && !_stageGoalX.HasValue &&
            _stageReturnSide == StageSide.Inside && !DialogueActive;
        if (edgeAdjustment)
        {
            bool peek = (_screenAttention?.Observing ?? false) && StageSpace.ContainsX(_stageObservationX);
            _brainGoal = StageSpace.OutsideGoal(_stageSide, peek ?
                Mathf.RoundToInt(StageRestDepth * BoundaryProfile.peekDepthRatio) : StageRestDepth);
            sign = System.Math.Sign(_brainGoal - StageCenter);
        }
        _brainDirection = sign;
        float yaw = ScreenOwnsPose && !returningToStage ? _brainObservationYaw : -sign * locomotionProfile.travelFacing;
        Vector3 velocity = sign == 0 ? Vector3.zero : Quaternion.Euler(0, yaw, 0) * Vector3.forward * locomotionProfile.walkSpeed;
        if (edgeAdjustment) velocity = Vector3.left * sign * locomotionProfile.walkSpeed;
        bool audition = _neuralAuditPath != null && source == _neuralSource;
        float localTurnRate = 0f;
        if (audition)
        {
            float time = _neuralAuditTick++ * Time.fixedDeltaTime;
            string scenario = time < 60f ? "idle" : time < 120f ? "slow_walk" : "start_turn_stop";
            if (_neuralAuditScenario != scenario)
            {
                _neuralAuditScenario = scenario;
                _neuralAuditBlock = 0;
                _neuralSource.SetAuditSeed(_neuralAuditSeed);
                source.Seed(source.Current, Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
                LoadNeuralAuditReplay(scenario);
            }
            float transition = time - 120f;
            bool walking = scenario == "slow_walk" || (transition >= 4f && transition < 20f);
            localTurnRate = transition >= 12f && transition < 16f ? .5f :
                transition >= 16f && transition < 20f ? -.5f : 0f;
            float turnRadians = .5f * (Mathf.Clamp(transition - 12f, 0f, 4f) -
                Mathf.Clamp(transition - 16f, 0f, 4f));
            yaw = scenario == "slow_walk" ? -locomotionProfile.travelFacing : turnRadians * Mathf.Rad2Deg;
            velocity = walking ? Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * .36f : Vector3.zero;
            if (time >= 152f)
            {
                WriteNeuralAudit(new { kind = "completed", tick = _neuralAuditTick });
                _neuralSource.AuditChunk = null;
                _neuralSource.SetAuditReplay(null, null);
                _bodyPoseCommit.PoseCommitted -= RecordNeuralAuditPose;
                _neuralAuditPath = null;
            }
        }
        if (source == _neuralSource && _neuralSource != null)
        {
            _neuralSource.UseExplicitTurnRate = audition;
            _neuralSource.LocalTurnRate = localTurnRate;
        }
        float ppm = FuXuan3DDefaults.BasePixelHeight * modelScale / _modelHeightMeters;
        int center = StageCenter;
        var stage = StageSpace;
        int? goal = !audition && sign != 0 ? (int?)_brainGoal : null;
        float? targetOffsetX = null;
        var backend = source as IMotionBackend;
        if (goal.HasValue && backend != null && backend.Status == BackendStatus.Ready &&
            (backend.Capabilities & MotionCapabilities.PreciseStop) != 0)
        {
            int target = HasPeekIntent && stage.CrossDepth > 0 ? stage.CrossClamp(goal.Value)
                : stage.InsideClamp(goal.Value, StageSafeClearance);
            float offset = center - target + _brainPixelRemainder;
            targetOffsetX = target == center && sign * offset >= 0f ? 0f : offset / ppm;
        }
        ActionChunk motion = _motion.AdvanceLocomotion(new LocomotionIntent(velocity, yaw, token.Epoch, returningToStage,
            targetOffsetX), Time.fixedDeltaTime);
        if (motion == null) return;
        if (_neuralSource?.Fault != null)
        {
            UseMatchingMotion(_neuralSource.Fault);
            return;
        }
        // Motion faces camera by default, so the source's +X maps to desktop left.
        _brainPixelRemainder -= motion.Translation.x * ppm;
        _smoothYaw = Mathf.DeltaAngle(0f, _smoothYaw + motion.YawDelta);
        int delta = Mathf.RoundToInt(_brainPixelRemainder);
        _brainPixelRemainder -= delta;
        int x = stage.LimitWalk(center, center + delta, goal, out bool arrived, HasPeekIntent, StageSafeClearance);
        var rootVelocity = MotionBodyState.ReadLocomotionVelocity(source as IMotionStateSource, MotionBodyState.Now);
        if (rootVelocity.HasValue)
            _clothStageMotion = new ClothStageMotion(stage, x, HasPeekIntent, StageSafeClearance,
                rootVelocity.Value, _brainProfile.settledSpeed);
        if (arrived && targetOffsetX.HasValue)
        {
            // Rounding can touch the final pixel before the last deceleration sample.
            arrived = rootVelocity.HasValue && rootVelocity.Value.sqrMagnitude <= 1e-8f;
            if (arrived) _brainPixelRemainder = 0f;
        }
        // The overlay moves in camera space. Keep planted feet stationary by rebasing
        // against the desktop displacement we actually applied, including a boundary stop.
        _brain.RebaseSupports(Vector3.left * ((x - center) / ppm));
        _pet.petX = x - _pet.petWidth / 2;
        _brain.AdvanceFootLocks(_bodyPoseCommit.Frame, new Pose(isolatedWorldOrigin + Vector3.up * _motion.GroundOffset,
            Quaternion.Euler(0f, _smoothYaw, 0f)), Time.fixedDeltaTime);
        if (arrived && !edgeAdjustment)
        {
            _stageGoalX = null;
            _brainDirection = 0;
            _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
        }
    }

    internal bool IsNeuralMotionActive => _neuralSource != null;
    internal bool IsNeuralMotionLoading => _neuralLoad != null;
    internal bool HasNeuralMotionModel => ResolveNeuralModelDirectory() != null;

    private static string ResolveNeuralModelDirectory()
    {
        string userDir = System.IO.Path.Combine(DataPathConfig.DataRoot, "MotionModel");
        if (System.IO.File.Exists(System.IO.Path.Combine(userDir, "model_manifest.json")))
            return userDir;
        string bundledDir = System.IO.Path.Combine(Application.dataPath, "MotionModel");
        if (System.IO.File.Exists(System.IO.Path.Combine(bundledDir, "model_manifest.json")))
            return bundledDir;
        return null;
    }

    internal bool RequestNeuralMotion(bool enable)
    {
        if (_brain == null || _bodyPoseCommit == null) return false;
        if (!enable)
        {
            _watchMotionModel = false;
            CancelNeuralLoad();
            if (_neuralSource != null) UseMatchingMotion("disabled by user");
            return true;
        }
        if (_neuralLoad != null) return false;
        string directory = ResolveNeuralModelDirectory() ?? System.IO.Path.Combine(DataPathConfig.DataRoot, "MotionModel");
        MotionMatchingProvider fallback = _matchingSource;
        _neuralLoad = System.Threading.Tasks.Task.Run(() => NeuralActionChunkSource.Load(directory, fallback));
        Debug.Log($"[NeuralMotion] loading model from {directory}");
        return true;
    }

    private void WatchMotionModel()
    {
        if (!_watchMotionModel || _neuralLoad != null || Time.realtimeSinceStartupAsDouble < _nextMotionModelCheck)
            return;
        _nextMotionModelCheck = Time.realtimeSinceStartupAsDouble + 2d;
        string path = System.IO.Path.Combine(DataPathConfig.DataRoot, "MotionModel", "model_manifest.json");
        System.DateTime updated = System.IO.File.GetLastWriteTimeUtc(path);
        if (updated == _motionManifestTime || !System.IO.File.Exists(path)) return;
        _motionManifestTime = updated;
        RequestNeuralMotion(true);
    }

    private void CompleteNeuralLoad()
    {
        if (_neuralLoad == null || !_neuralLoad.IsCompleted) return;
        var task = _neuralLoad;
        _neuralLoad = null;
        NeuralActionChunkSource candidate = null;
        try
        {
            candidate = task.GetAwaiter().GetResult();
            var previous = _neuralSource;
            _brain.SwitchTo(candidate, Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
            _neuralSource = candidate;
            if (ChatManager.IsTestMode && _neuralAuditTick == 0 &&
                int.TryParse(System.Environment.GetEnvironmentVariable("FU_XUAN_NEURAL_AUDIT_SEED"), out _neuralAuditSeed))
            {
                _neuralAuditPath = Path.Combine(DataPathConfig.DataRoot, "neural-audit.jsonl");
                candidate.AuditChunk = (condition, future, intent) =>
                {
                    var samples = new float[8 * 134];
                    System.Array.Copy(future, samples, samples.Length);
                    WriteNeuralAudit(new { kind = "chunk", scenario = _neuralAuditScenario,
                        tick = _neuralAuditTick, block = ++_neuralAuditBlock, condition, samples,
                        history = candidate.AuditHistory, noise = candidate.AuditNoise, revision = candidate.AuditRevision,
                        previousDisplay = candidate.AuditPreviousDisplay,
                        targetYaw = intent.Facing, targetSpeed = intent.Velocity.magnitude });
                };
                _bodyPoseCommit.PoseCommitted += RecordNeuralAuditPose;
                WriteNeuralAudit(new { kind = "start", seed = _neuralAuditSeed, fixedDt = Time.fixedDeltaTime,
                    stageLeft = StageSpace.Left, stageRight = StageSpace.Right, crossDepth = StageSpace.CrossDepth,
                    pixelsPerMeter = FuXuan3DDefaults.BasePixelHeight * modelScale / _modelHeightMeters });
            }
            SeedBrainPresentation();
            previous?.Dispose();
            Debug.Log("[NeuralMotion] model activated");
        }
        catch (System.Exception error)
        {
            candidate?.Dispose();
            Debug.LogWarning("[NeuralMotion] model rejected: " + error.Message);
        }
    }

    private void UseMatchingMotion(string reason)
    {
        if (_neuralAuditPath != null)
        {
            WriteNeuralAudit(new { kind = "fault", reason, tick = _neuralAuditTick });
            _bodyPoseCommit.PoseCommitted -= RecordNeuralAuditPose;
            _neuralAuditPath = null;
        }
        _brain.SwitchTo(_matchingSource, Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
        SeedBrainPresentation();
        _neuralSource.Dispose();
        _neuralSource = null;
        Debug.Log("[NeuralMotion] MotionMatchingProvider restored: " + reason);
    }

    private void RecordNeuralAuditPose(IPoseSource source)
    {
        if (_neuralAuditPath == null || source != _motion || _brain.Source != _neuralSource ||
            _neuralAuditBlock == 0 || _neuralAuditPoseTick == _neuralAuditTick) return;
        _neuralAuditPoseTick = _neuralAuditTick;
        PoseFrame frame = _bodyPoseCommit.Frame;
        var pose = new float[129];
        var bones = _neuralSource.Current.Bones;
        for (int i = 0; i < bones.Length; i++)
        {
            Quaternion rotation = frame.GetRotation(bones[i]);
            Vector3 x = rotation * Vector3.right, y = rotation * Vector3.up;
            int j = i * 6;
            pose[j] = x.x; pose[j + 1] = x.y; pose[j + 2] = x.z;
            pose[j + 3] = y.x; pose[j + 4] = y.y; pose[j + 5] = y.z;
        }
        Vector3 hips = frame.HipsLocalPosition;
        pose[126] = hips.x; pose[127] = hips.y; pose[128] = hips.z;
        WriteNeuralAudit(new { kind = "pose", scenario = _neuralAuditScenario, tick = _neuralAuditTick,
            block = _neuralAuditBlock, stageYaw = _smoothYaw, stageX = StageCenter, pose });
    }

    private void WriteNeuralAudit(object row) => File.AppendAllText(_neuralAuditPath, JsonConvert.SerializeObject(row) + "\n");

    private void LoadNeuralAuditReplay(string scenario)
    {
        string path = Path.Combine(DataPathConfig.DataRoot, "audit-" + scenario + ".bin");
        if (!File.Exists(path)) return;
        using var input = new BinaryReader(File.OpenRead(path));
        var history = new float[8 * 134];
        for (int i = 0; i < history.Length; i++) history[i] = input.ReadSingle();
        int blocks = scenario == "start_turn_stop" ? 120 : 225;
        var noise = new float[blocks][];
        for (int block = 0; block < blocks; block++)
        {
            noise[block] = new float[16 * 134];
            for (int i = 0; i < noise[block].Length; i++) noise[block][i] = input.ReadSingle();
        }
        _neuralSource.SetAuditReplay(history, noise);
    }

    private void CancelNeuralLoad()
    {
        if (_neuralLoad == null) return;
        _neuralLoad.ContinueWith(task =>
        {
            if (task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) task.Result.Dispose();
            else _ = task.Exception;
        }, System.Threading.Tasks.TaskScheduler.Default);
        _neuralLoad = null;
    }

    private void SeedBrainPresentation()
    {
        _motion.SeedLocomotion(Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
    }

    private static float FixedFrameRemainder() =>
        Mathf.Clamp((float)(Time.timeAsDouble - Time.fixedTimeAsDouble), 0f, Time.fixedDeltaTime);

    private void EndDesktopGrab(bool completed = false, float offsetY = 0)
    {
        if (!_desktopGrab) return;
        _motion.EndGrab(completed, offsetY);
        _m0GrabProbe = null;
        _smoothYaw = _modelRoot != null ? _modelRoot.transform.eulerAngles.y : _smoothYaw;
        if (completed && _v1ReviewHold) Debug.Log("[V1] desktop grab recovered");
    }

    private void FinishPresentedGrab(float pixelsPerMeter)
    {
        if (_m0GrabProbe.IsMouse)
        {
            float offset = (_m0GrabProbe.PresentedRootPose?.position.x ?? _modelRoot.transform.position.x) -
                isolatedWorldOrigin.x;
            _pet.petX += Mathf.RoundToInt(offset * pixelsPerMeter);
            _pet.isDragging = false;
        }
        if (_desktopGrab)
        {
            float height = (_m0GrabProbe.PresentedRootPose?.position.y ?? _modelRoot.transform.position.y) - isolatedWorldOrigin.y;
            EndDesktopGrab(completed: true, offsetY: height);
        }
        else
        {
            _m0GrabProbe.Dispose();
            _m0GrabProbe = null;
        }
    }

}
