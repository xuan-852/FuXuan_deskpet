using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.Perception;
using UnityEngine;

public partial class Model3DRenderer
{
    private readonly CompanionUtility _companionUtility = new CompanionUtility();
    private readonly System.Random _perchExpressionRandom = new System.Random();
    private PerchPoseSource _perch;
    private CompanionActivity? _perchReview;
    private int? _perchDestination;
    private bool _perchTravelling, _perchOwnsAutonomy, _perchNovelty, _priorDirectorAutonomy, _perchProbeFraming;

    private bool PerchOwnsPose => _perch?.Active ?? false;

    private void UpdateCompanionAutonomy()
    {
        bool review = _perchReview.HasValue;
        bool autonomous = !ChatManager.IsTestMode && !_v1ReviewHold && !_stageReview;
        bool supported = (review || autonomous) && IsReady && _overlayOwnerActive && _brain != null &&
            _bodyPoseCommit != null && _pet.onGround && !_pet.isDragging && !_pet.isPaused &&
            _m0GrabProbe == null && _m0AttentionProbe == null && _m1LandingDemo == null && _m12Locomotion == null &&
            !_microLifeInspection && !(_motionDirector?.IsPlayingAction ?? false) && !_pet.IsActionMovementLocked &&
            BoundaryProfile != null && _stageSide == StageSide.Inside && !StageReturnInProgress && _neuralAuditPath == null;
        if (!supported)
        {
            RestoreDirectorAutonomy();
            if (PerchOwnsPose && _pet.onGround && !_pet.isDragging && _m0GrabProbe == null &&
                !_pet.IsActionMovementLocked && !(_motionDirector?.IsPlayingAction ?? false))
            {
                _perch.Exit();
                _perch.Advance(Time.deltaTime);
            }
            else _perch?.Release();
            return;
        }

        if (autonomous && !_perchOwnsAutonomy)
        {
            _perchOwnsAutonomy = true;
            if (_motionDirector != null)
            {
                _priorDirectorAutonomy = _motionDirector.enableAutonomousIdle;
                _motionDirector.enableAutonomousIdle = false;
            }
        }

        WorldStateSnapshot world = _desktopPerception?.Latest;
        bool flow = world?.InputRhythm.InFlow ?? false;
        bool user = DialogueOwnsAttention;
        float dt = Mathf.Min(.1f, Time.deltaTime);
        int destination = SuggestedPerchDestination(world);
        CompanionActivity wanted = _perchReview ?? _companionUtility.Tick(dt, new CompanionContext(flow, user,
            _perchNovelty, Mathf.Abs(destination - StageCenter) >= StageSafeClearance,
            !_perchDestination.HasValue || (_perchTravelling && !_stageGoalX.HasValue), NightWeight(DateTime.Now.Hour)));
        if (_perchNovelty && PerchOwnsPose && !user &&
            _companionUtility.Expression(Time.realtimeSinceStartupAsDouble, flow, maySpeak: false,
                _perchExpressionRandom.NextDouble()) == CompanionExpression.Accent) _perch.Accent();
        _perchNovelty = false;

        if ((_perchTravelling || _perchDestination.HasValue) && (flow || user || wanted != CompanionActivity.Relocate))
            EndCompanionRelocation();
        bool relocate = wanted == CompanionActivity.Relocate;
        if (relocate && !_perchDestination.HasValue && !flow && !user)
            _perchDestination = destination;

        if (PerchOwnsPose)
        {
            _perch.Respond(user);
            if (!user && (relocate || _pet.petVx != 0 || _perch.Activity != wanted)) _perch.Exit();
            _perch.Advance(dt);
            return;
        }
        if (relocate && _perchDestination.HasValue && !_perchTravelling)
        {
            _perchTravelling = true;
            MoveStageTo(_perchDestination.Value);
            return;
        }
        if (user || relocate || _pet.petVx != 0 || !_brain.Source.Settled || ScreenOwnsPose) return;

        if (_perch == null)
        {
            _perch = new PerchPoseSource(_modelRoot.transform, _animator, _proceduralMotion.LocalCharacterForward);
            _bodyPoseCommit.PoseCommitted += OnPerchPoseCommitted;
        }
        _perch.Start(wanted);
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

    private void RestoreDirectorAutonomy()
    {
        if (!_perchOwnsAutonomy) return;
        _perchOwnsAutonomy = false;
        if (_motionDirector != null) _motionDirector.enableAutonomousIdle = _priorDirectorAutonomy;
        EndCompanionRelocation();
    }

    private void OnPerchPoseCommitted(IPoseSource source)
    {
        if (source != _perch || _perch.Phase != PerchPhase.Handoff) return;
        _brain.SeedVisiblePose(_bodyPoseCommit.Frame, Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
        _bodyPoseCommit.PresentingSeed = true;
        _perch.Release();
        if (_perchReview.HasValue) Debug.Log("[Perch] standing pose handed off to motion brain");
    }

    private void YieldPerchToGrab(ref Vector3 anchor)
    {
        if (!PerchOwnsPose) return;
        var torso = _animator.GetBoneTransform(HumanBodyBones.Chest);
        Vector3 relative = anchor - _modelRoot.transform.InverseTransformPoint(torso.position);
        _perch.Release();
        EndCompanionRelocation();
        _bodyPoseCommit.PrepareFrame(_perch);
        _perch.WriteStandingPose(_bodyPoseCommit.Frame);
        _bodyPoseCommit.Frame.Commit();
        anchor = _modelRoot.transform.InverseTransformPoint(torso.position) + relative;
        if (ChatManager.IsTestMode) Debug.Log("[Perch] grab acquired pose");
    }

    private void StopCompanionAutonomy()
    {
        RestoreDirectorAutonomy();
        _perch?.Release();
        _perchReview = null;
        _perchProbeFraming = false;
    }

    internal bool RunPerchProbe(string command)
    {
        if (!ChatManager.IsTestMode || !IsReady || _brain == null) return false;
        if (command == "status")
        {
            Debug.Log($"[Perch] phase={_perch?.Phase ?? PerchPhase.Inactive} pose={_perch?.Activity} seated={_perch?.Seated ?? false} " +
                $"reply={_perch?.ResponseWeight ?? 0:F2} grab={_desktopGrab} source={_bodyPoseCommit.Source?.GetType().Name}");
            return true;
        }
        if (command == "recall") return PerchOwnsPose && TryScreenRecall("local shortcut");
        if (command == "lift" && PerchOwnsPose && TryGetV1LiftReview(out Vector2 start, out Vector2 end))
            return FindObjectOfType<DragHandler>()?.SimulateDrag(start, end, 58) ?? false;
        if (command == "stand")
        {
            _perchReview = null;
            _perch?.Exit();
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
