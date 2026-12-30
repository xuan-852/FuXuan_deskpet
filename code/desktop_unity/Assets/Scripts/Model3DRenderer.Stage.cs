using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using Newtonsoft.Json.Linq;
using UnityEngine;

public partial class Model3DRenderer
{
    [SerializeField] private StageBoundaryProfile stageBoundaryProfile;
    private StageBoundaryProfile _stageReviewProfile;
    private BoundaryLean _boundaryLean;
    private StageSide _stageSide;
    private StageSide _stageReturnSide;
    private bool _stageReturning;
    private int? _stageGoalX;
    private bool _stageReview;
    internal bool HasPeekIntent { get; private set; }
    private bool _stageLeaning;
    private string _stageEvent;
    private float _stageObservationX;
    private StageBoundaryProfile BoundaryProfile => _stageReviewProfile != null ? _stageReviewProfile : stageBoundaryProfile;
    private DesktopStageSpace StageSpace =>
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        LifeReview.Wings && _court?.Open!=false ? FuXuanPet.Core.M4.WingSpace.Stage(Screen.width, FuXuan3DDefaults.BasePixelHeight * modelScale) :
        CourtyardRequested ? CourtyardProjection.Floor(Screen.width, FuXuan3DDefaults.BasePixelHeight * modelScale) :
#endif
        new DesktopStageSpace(Screen.width, BoundaryProfile.leftEdge,
        BoundaryProfile.rightEdge, BoundaryProfile.maxCrossDepth, BoundaryProfile.allowCrossing);
    private int StageCenter => _pet.petX + _pet.petWidth / 2;
    private int StageSafeClearance => _pet.petWidth / 2;
    private int StageRestDepth => Mathf.RoundToInt(BoundaryProfile.restDepthAtUnitScale * modelScale);
    private bool CanConstrainStageWalk => BoundaryProfile != null && _overlayOwnerActive && _pet.onGround &&
        !_pet.isDragging && _m0GrabProbe == null && _m0AttentionProbe == null &&
        _m1LandingDemo == null && _m12Locomotion == null;
    private bool StageReturnInProgress => _stageReturning && _stageGoalX.HasValue;
    internal bool HoldStageGroundTasks => _stageReview || _stageGoalX.HasValue ||
        _stageReturnSide != StageSide.Inside || (_stageSide != StageSide.Inside && ScreenOwnsPose) ||
        (CanConstrainStageWalk &&
        (_pet.currentTask == DesktopPet.GroundTask.MoveLeftEdge || _pet.currentTask == DesktopPet.GroundTask.MoveRightEdge));

    private void InitializeStage()
    {
        if (stageBoundaryProfile == null)
            stageBoundaryProfile = Resources.Load<StageBoundaryProfile>("M3/StageBoundaryProfile");
        if (stageBoundaryProfile == null) return;
        _boundaryLean = FxAvatar.Add<BoundaryLean>(_modelRoot);
        _boundaryLean.Initialize(_animator);
        _bodyPoseCommit?.RegisterLayer(_boundaryLean, FxPose.Role.BoundaryLean);
    }

    internal bool TryConstrainStageWalk(int oldX, ref int newX, ref int velocity, DesktopPet.GroundTask task,
        out bool arrived)
    {
        arrived = false;
        if (!CanConstrainStageWalk) return false;

        var stage = StageSpace;
        int halfWidth = _pet.petWidth / 2;
        int oldCenter = oldX + halfWidth;
        int proposed = newX + halfWidth;
        int? goal = _stageGoalX;
        if (!goal.HasValue)
        {
            if (task == DesktopPet.GroundTask.MoveLeftEdge)
                goal = stage.EdgeTravelGoal(StageSide.Left, StageSafeClearance, HasPeekIntent, StageRestDepth);
            if (task == DesktopPet.GroundTask.MoveRightEdge)
                goal = stage.EdgeTravelGoal(StageSide.Right, StageSafeClearance, HasPeekIntent, StageRestDepth);
        }

        int center = stage.LimitWalk(oldCenter, proposed, goal, out arrived, HasPeekIntent, StageSafeClearance);
        if (arrived || (center != proposed && velocity != 0))
        {
            velocity = 0;
            _stageGoalX = null;
            arrived = true;
        }
        newX = center - halfWidth;
        return true;
    }

    private void TickStageGeometry()
    {
        if (BoundaryProfile == null || !_overlayOwnerActive) return;
        var stage = StageSpace;
        StageSide side = stage.SideOf(StageCenter);
        if (_stageSide != side)
        {
            StageSide previous = _stageSide;
            _stageSide = side;
            if (previous != StageSide.Inside)
                TraceBoundary("boundary_exited", "center returned to the visible stage", previous);
            if (side != StageSide.Inside)
                TraceBoundary("boundary_entered", "center crossed the clipping plane", side);
        }

        bool observingInside = HasPeekIntent && side != StageSide.Inside && (_screenAttention?.Observing ?? false) &&
            stage.ContainsX(_stageObservationX) && !_pet.isDragging;
        if (!_stageGoalX.HasValue && _stageReturning)
        {
            if (side == StageSide.Inside) HasPeekIntent = false;
            _stageReturning = false;
        }
        bool holdingPeek = side != StageSide.Inside &&
            (_stageReturnSide != StageSide.Inside || StageReturnInProgress);
        float lean = holdingPeek ? _boundaryLean.Angle : (observingInside
            ? (side == StageSide.Left ? -1f : 1f) * BoundaryProfile.maxSpineLean : 0f);
        _boundaryLean.SetTarget(lean, BoundaryProfile.leanDampingSeconds);
        float current = Mathf.Abs(_boundaryLean.Angle);
        if (observingInside && !_stageLeaning && current > BoundaryProfile.maxSpineLean * .44f)
        {
            _stageLeaning = true;
            TraceBoundary("boundary_view_exposed", "attention target drove an inward lean", side);
        }
        if (!observingInside && !holdingPeek && _stageLeaning && current < 2f)
        {
            _stageLeaning = false;
            if (side != StageSide.Inside)
                TraceBoundary("boundary_view_withdrawn", "lean settled after the target was released", side);
        }

        bool canReturn = !ScreenOwnsPose ||
            (_screenAttention.CurrentControl.Authority == ControlAuthority.UserDirectCall && !_screenAttention.Observing);
        int safeCenter = stage.InsideClamp(StageCenter, StageSafeClearance);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // Saved X spans [0, screenWidth - petWidth]. The stage's exclusive
        // right edge can disagree by one pixel even with the whole pet inside.
        if (R32DesktopPlacement && safeCenter==StageCenter-1 && stage.Right==Screen.width &&
            _pet.petX>=stage.Left && _pet.petX==stage.Right-_pet.petWidth)
            safeCenter=StageCenter;
#endif
        if (!HasPeekIntent && safeCenter != StageCenter && CanConstrainStageWalk &&
            !StageReturnInProgress && !_pet.isPaused && !_pet.IsActionMovementLocked)
        {
            _stageReturnSide = safeCenter > StageCenter ? StageSide.Left : StageSide.Right;
            canReturn = true;
        }
        if (_stageReturnSide != StageSide.Inside && canReturn &&
            _pet.onGround && !_pet.isDragging && !_pet.IsActionMovementLocked)
        {
            StageSide returningFrom = _stageReturnSide;
            _stageReturning = true;
            _stageReturnSide = StageSide.Inside;
            MoveStageTo(stage.InsideGoal(returningFrom, Mathf.Max(BoundaryProfile.returnClearance, StageSafeClearance)));
            TraceBoundary("boundary_return_started", "in-stage travel began", returningFrom);
        }
    }

    private void RequestStageReturn()
    {
        if (_stageSide == StageSide.Inside || _stageReturnSide != StageSide.Inside) return;
        _stageReturnSide = _stageSide;
        TraceBoundary("boundary_return_requested", "user recall requested an in-stage destination", _stageSide);
    }

    private void MoveStageTo(int goal)
    {
        _stageGoalX = goal;
        if (_pet.isPaused) _pet.Resume();
        _pet.StartGroundTask(goal < StageCenter ? DesktopPet.GroundTask.MoveLeftTime : DesktopPet.GroundTask.MoveRightTime);
        if (_stageReview) _pet.petVx *= 2;
    }

    private float ClampBoundaryYaw(float yaw) => _stageSide == StageSide.Inside || !ScreenOwnsPose
        ? yaw : Mathf.Clamp(yaw, -BoundaryProfile.maxTurnWhileOutside, BoundaryProfile.maxTurnWhileOutside);

    private Vector2 ClampBoundaryGaze(Vector2 gaze) => _stageSide == StageSide.Inside
        ? gaze : Vector2.ClampMagnitude(gaze, BoundaryProfile.maxLookAtOffset);

    internal float ClampStageDrag(float left)
    {
        if (BoundaryProfile == null)
            return Mathf.Clamp(left, 0f, Mathf.Max(0f, Screen.width - _pet.petWidth));
        var stage = StageSpace;
        int halfWidth = _pet.petWidth / 2;
        if (!HasPeekIntent || _stageSide == StageSide.Inside)
            return Mathf.Clamp(left, stage.InsideGoal(StageSide.Left, StageSafeClearance) - halfWidth,
                stage.InsideGoal(StageSide.Right, StageSafeClearance) - halfWidth);
        return Mathf.Clamp(left, stage.Left - stage.CrossDepth - halfWidth,
            stage.Right + stage.CrossDepth - halfWidth);
    }

    private bool NearStageEdge()
    {
        if (BoundaryProfile == null || !_overlayOwnerActive) return false;
        var stage = StageSpace;
        return StageCenter - stage.Left < _inputBounds.width ||
            stage.Right - StageCenter < _inputBounds.width;
    }

    internal bool TryFilterStageHit(Vector2 point, bool recordBlocked, out bool hit)
    {
        hit = false;
#if UNITY_EDITOR || FX_DAILY
        if (M18PassThrough(point)) return true;
#if !UNITY_EDITOR
        if (_lifeEnabled && !NearStageEdge())
        {
            hit = _nativeOverlay != null && _nativeOverlay.TryReadPresentedAlpha(point, out byte opacity) &&
                opacity >= (BoundaryProfile != null ? BoundaryProfile.hitAlpha : 48);
            return true;
        }
#endif
#endif
        if (!NearStageEdge()) return false;
        var stage = StageSpace;
#if !UNITY_EDITOR
        // Both hardware input and the overlay destination use Win32 desktop pixels.
        if (_nativeOverlay != null && _nativeOverlay.TryReadPresentedAlpha(point, out byte alpha))
        {
            hit = stage.IsExposed(point.x, alpha, BoundaryProfile.hitAlpha);
            if (recordBlocked && alpha >= BoundaryProfile.hitAlpha)
            {
                if (!stage.ContainsX(point.x))
                    TraceBoundary("occluded_hit_ignored", "cursor sampled model behind the clipping plane", _stageSide, point);
                else if (hit && _stageSide != StageSide.Inside)
                    TraceBoundary("exposed_hit_accepted", "cursor sampled exposed model pixels", _stageSide, point);
            }
        }
#else
        hit = stage.ContainsX(point.x) && _inputBounds.Contains(point);
#endif
        return true;
    }

    private void TraceBoundary(string stage, string reason, StageSide side, Vector2? point = null)
    {
        if (_screenAttention == null) return;
        var sample = new JObject { ["side"] = side.ToString(), ["centerX"] = StageCenter };
        if (point.HasValue)
        {
            sample["x"] = point.Value.x;
            sample["y"] = point.Value.y;
        }
        _stageEvent = _screenAttention.RecordStage(stage, Time.realtimeSinceStartupAsDouble, reason, _stageEvent, sample);
        if ((_stageReview || _v1ReviewHold) && _screenTracePath != null)
            Debug.Log($"[M3] {stage} side={side} center={StageCenter}");
    }

    private void ResetStage()
    {
        if (_stageSide != StageSide.Inside && _pet != null && BoundaryProfile != null)
            _pet.petX = StageSpace.InsideGoal(_stageSide, _pet.petWidth / 2) - _pet.petWidth / 2;
        _stageGoalX = null;
        _stageReturning = false;
        _stageSide = _stageReturnSide = StageSide.Inside;
        _stageLeaning = false;
        _boundaryLean?.SetTarget(0f, BoundaryProfile != null ? BoundaryProfile.leanDampingSeconds : .25f);
        _stageReview = false;
        HasPeekIntent = false;
        _v1ReviewHold = false;
        if (_stageReviewProfile != null) Destroy(_stageReviewProfile);
        _stageReviewProfile = null;
    }
}
