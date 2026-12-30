using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.Perception;
using UnityEngine;

public partial class Model3DRenderer
{
    private readonly CompanionUtility _companionUtility = new CompanionUtility();
    private readonly System.Random _perchExpressionRandom = new System.Random();
    private CompanionActivity? _perchReview;
    private int? _perchDestination;
    private double _perchDepartureAt;
    private bool _perchTravelling, _perchOwnsAutonomy, _priorDirectorAutonomy, _perchProbeFraming;

    private void UpdateCompanionAutonomy()
    {
#if UNITY_EDITOR || FX_DAILY
        if (_m18 != null && M17Active)
        {
            PresentM18Activity();
            return;
        }
#endif
        bool review = _perchReview.HasValue;
        bool autonomous = !ChatManager.IsTestMode && !_v1ReviewHold && !_stageReview && (_continuum == null || !_continuum.SuppressProactive);
#if UNITY_EDITOR || FX_DAILY
        // During startup and a worker outage, the old autonomous controller
        // must not take over a seated pose that the returning gait cannot own.
        autonomous &= _m17 == null && !R32DailyActive;
#endif
        bool supported = (review || autonomous) && IsReady && _overlayOwnerActive && _motion != null && _brain != null &&
            _bodyPoseCommit != null && _pet.onGround && !_pet.isDragging && !_pet.isPaused &&
            _m0GrabProbe == null && _m0AttentionProbe == null && _m1LandingDemo == null && _m12Locomotion == null &&
            !_microLifeInspection && !(_motionDirector?.IsPlayingAction ?? false) && !_pet.IsActionMovementLocked &&
            BoundaryProfile != null && _stageSide == StageSide.Inside && !StageReturnInProgress && _neuralAuditPath == null;
        if (!supported)
        {
            _lookAtController?.SetIdleEyeOffset(Vector2.zero);
            _lookAtController?.SetTravelLook(Vector2.zero);
            RestoreDirectorAutonomy();
            if (_motion?.MaintainsPosture == true && _pet.onGround && !_pet.isDragging && _m0GrabProbe == null &&
                !_pet.IsActionMovementLocked && !(_motionDirector?.IsPlayingAction ?? false))
            {
                _motion.SetPostureGoal(null, responding: false, canEnter: false, accent: false, Time.deltaTime);
            }
            else _motion?.ClearPosture();
            if (_motionSynergy != null && _motion != null)
            {
                _motionSynergy.UpdateAutonomousState(
                    CompanionActivity.EngageUser, _companionUtility.CurrentEffort,
                    LabanEffort.SelectFingerSynergy(CompanionActivity.EngageUser, _motion.HasPhysicalControl, DialogueOwnsAttention),
                    _motion.HasPhysicalControl, _motion.UsesLocomotion, _motion.SeatSupport,
                    _motion.MaintainsPosture, _motion.ResponseWeight, Mathf.Min(.1f, Time.deltaTime));
                _motionSynergy.StepExpression(_expressionController, DialogueOwnsAttention || DialogueActive);
            }
            return;
        }

        WorldStateSnapshot world = _desktopPerception?.Latest;
        bool flow = world?.InputRhythm.InFlow ?? false;
        bool user = DialogueOwnsAttention;
        float dt = Mathf.Min(.1f, Time.deltaTime);
        int destination = SuggestedPerchDestination(world);
        CompanionDrives memoryBias = BuildRtosDriveBias();
        bool observedNovelty = ConsumeAmbientDwell(world);
        var context = new CompanionContext(flow, user, observedNovelty, Mathf.Abs(destination - StageCenter) >= StageSafeClearance,
            !_perchDestination.HasValue || (_perchTravelling && !_stageGoalX.HasValue), NightWeight(DateTime.Now.Hour), memoryBias);

        if (autonomous && !_perchOwnsAutonomy)
        {
            _perchOwnsAutonomy = true;
            if (_motionDirector != null)
            {
                _priorDirectorAutonomy = _motionDirector.enableAutonomousIdle;
                _motionDirector.enableAutonomousIdle = false;
            }
            _companionUtility.BeginPresence(context);
        }

        CompanionActivity wanted = _perchReview ?? _companionUtility.Tick(dt, context);
        bool accent = (observedNovelty || _perceptionStimulusPulse > 0.65f) && _motion.MaintainsPosture && !user &&
            _companionUtility.Expression(Time.realtimeSinceStartupAsDouble, flow, maySpeak: false,
                _perchExpressionRandom.NextDouble()) == CompanionExpression.Accent;

        if ((_perchTravelling || _perchDestination.HasValue) && (flow || user || wanted != CompanionActivity.Relocate))
            EndCompanionRelocation();
        bool relocate = wanted == CompanionActivity.Relocate;
        if (relocate && !_perchDestination.HasValue && !flow && !user)
        {
            _perchDestination = destination;
            _perchDepartureAt = Time.timeAsDouble + .30;
        }

        CompanionActivity? postureGoal = wanted == CompanionActivity.Relocate || wanted == CompanionActivity.EngageUser ||
            _pet.petVx != 0 ? null : wanted;
        float postureDt = dt;
        if (_motion.SeatSupport && _motion.PosturePhase == PerchPhase.Enter) postureDt = dt * 0.58f;
        else if (_motion.SeatSupport && _motion.PosturePhase == PerchPhase.Exit) postureDt = dt * 0.66f;
        _motion.SetPostureLiveBias(
            MotionAgent.Instance != null ? MotionAgent.Instance.emotion.energy : 0.5f,
            PersonalityManager.Instance != null ? PersonalityManager.Instance.Traits.curiosity : 0.5f,
            _perceptionStimulusPulse, flow || ScreenOwnsPose);
        bool observing = ScreenOwnsPose;
        _motion.SetPostureGoal(postureGoal, user, canEnter: !observing, accent, postureDt,
            observationNeedsFeet: observing && _screenAttention.PinsFeet);
        _lookAtController?.SetIdleEyeOffset(_motion.IdleEyeOffset);
        Vector2 travelLook = Vector2.zero;
        if (_perchDestination.HasValue && !ScreenOwnsPose)
        {
            float direction = Mathf.Clamp((_perchDestination.Value - StageCenter) / Mathf.Max(180f, Screen.width * .22f), -1f, 1f);
            travelLook = new Vector2(direction, .13f * Mathf.Abs(direction)) * (_perchTravelling ? .22f : .84f);
        }
        _lookAtController?.SetTravelLook(travelLook);
        if (_motionSynergy != null)
        {
            LabanEffort effort = _companionUtility.CurrentEffort;
            FingerSynergyId fingerId = LabanEffort.SelectFingerSynergy(
                wanted, _motion.HasPhysicalControl, user || _motion.ResponseWeight > 0.25f);
            _motionSynergy.UpdateAutonomousState(
                wanted, effort, fingerId,
                _motion.HasPhysicalControl, _motion.UsesLocomotion,
                _motion.SeatSupport, _motion.MaintainsPosture, _motion.ResponseWeight, dt);
            _motionSynergy.StepExpression(_expressionController, user || DialogueActive);
        }
        if (_motion.MaintainsPosture) return;
        if (relocate && _perchDestination.HasValue && !_perchTravelling && !ScreenOwnsPose && Time.timeAsDouble >= _perchDepartureAt)
        {
            _perchTravelling = true;
            MoveStageTo(_perchDestination.Value);
        }
    }

    private int SuggestedPerchDestination(WorldStateSnapshot world)
    {
        var stage = StageSpace;
        // Once a region drew attention it can also inform a future resting spot on the same rail.
        if (world != null && !world.PrivacyProtected)
            foreach (RadarHotspot hit in world.RadarHotspots)
                if (hit.Transition == RadarTransition.Appeared && world.Geometry.TryStageCenter(hit.Region, out int x, out _))
                    return stage.InsideClamp(x, StageSafeClearance);
        int left = stage.InsideGoal(StageSide.Left, StageSafeClearance);
        int right = stage.InsideGoal(StageSide.Right, StageSafeClearance);
        return Mathf.RoundToInt(Mathf.Lerp(left, right, StageCenter < (left + right) / 2 ? .72f : .28f));
    }

    private void EndCompanionRelocation()
    {
        bool ownsDestination = _perchTravelling && _perchDestination == _stageGoalX && _stageGoalX.HasValue;
        _perchTravelling = false;
        _perchDestination = null;
        if (!ownsDestination) return;
        _stageGoalX = null;
        _pet.ForceStop();
    }

    private static float NightWeight(int hour) => Mathf.Clamp01((Mathf.Abs(hour - 13) - 6) / 6f);

    private static CompanionDrives BuildRtosDriveBias()
    {
        float abs = 0f, cur = 0f, soc = 0f, rest = 0f;
        if (PersonalityManager.Instance != null)
        {
            var p = PersonalityManager.Instance.GetMotionDriveBias();
            abs += p.absorption;
            cur += p.curiosity;
            soc += p.social;
            rest += p.rest;
        }
        if (MotionAgent.Instance != null)
        {
            EmotionState emo = MotionAgent.Instance.emotion;
            cur += (emo.arousal - emo.baseArousal) * 0.25f;
            soc += (emo.warmth - emo.baseWarmth) * 0.20f;
            rest += (emo.baseEnergy - emo.energy) * 0.25f;
        }
        return new CompanionDrives(abs, cur, soc, rest);
    }

    private void RestoreDirectorAutonomy()
    {
        if (!_perchOwnsAutonomy) return;
        _perchOwnsAutonomy = false;
        if (_motionDirector != null) _motionDirector.enableAutonomousIdle = _priorDirectorAutonomy;
        EndCompanionRelocation();
    }

    private void StopCompanionAutonomy()
    {
        RestoreDirectorAutonomy();
        _motion?.ClearPosture();
        _perchReview = null;
        _perchProbeFraming = false;
    }

    internal bool RunPerchProbe(string command)
    {
        if (!ChatManager.IsTestMode || !IsReady || _brain == null) return false;
        if (command == "status")
        {
            Debug.Log($"[Perch] phase={_motion.PosturePhase} pose={_motion.Posture} seated={_motion.SeatSupport} " +
                $"reply={_motion.ResponseWeight:F2} grab={_desktopGrab} source={_bodyPoseCommit.Source?.GetType().Name} " +
                $"handoffs={_motion.HandoffCount} contacts={_motion.LastHandoffContacts} weight={_motion.PostureWeight:F2} " +
                $"yaw={Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw):F2}");
            return true;
        }
#if UNITY_EDITOR || FX_DAILY
        if (command == "recall" && _m18 != null && M17Active) return TryScreenRecall("local shortcut");
#endif
        if (command == "recall") return (_motion.MaintainsPosture || ScreenOwnsPose) && TryScreenRecall("local shortcut");
        if (command == "desktop-view" && _motion.MaintainsPosture)
        {
            _perchProbeFraming = false;
            return true;
        }
        if (command == "lift" && _motion.MaintainsPosture && TryGetV1LiftReview(out Vector2 start, out Vector2 end))
            return FindObjectOfType<DragHandler>()?.SimulateDrag(start, end, 58) ?? false;
        if (command == "stand")
        {
            _perchReview = null;
            return true;
        }
        if (!Enum.TryParse(command, true, out CompanionActivity activity) || (int)activity < 0 ||
            (int)activity > (int)CompanionActivity.QuietWatch) return false;
        if (!_perchProbeFraming)
        {
            if (!PositionV1Review()) return false;
            _pet.petX = Mathf.RoundToInt(Screen.width * .42f) - _pet.petWidth / 2;
            _hasScreenAnchor = false;
            _perchProbeFraming = true;
        }
        _perchReview = activity;
        _pet.ForceStop();
        return true;
    }
}
