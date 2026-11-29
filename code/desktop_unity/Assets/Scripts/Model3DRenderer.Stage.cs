using System.IO;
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
    private int? _stageGoalX;
    private bool _stageReview;
    private bool _stageLeaning;
    private string _stageEvent;
    private float _stageObservationX;
    private StageBoundaryProfile BoundaryProfile => _stageReviewProfile != null ? _stageReviewProfile : stageBoundaryProfile;
    private DesktopStageSpace StageSpace => new DesktopStageSpace(Screen.width, BoundaryProfile.leftEdge,
        BoundaryProfile.rightEdge, BoundaryProfile.maxCrossDepth, BoundaryProfile.allowCrossing);
    private int StageCenter => _pet.petX + _pet.petWidth / 2;
    private int StageRestDepth => Mathf.RoundToInt(BoundaryProfile.restDepthAtUnitScale * modelScale);
    private bool CanConstrainStageWalk => BoundaryProfile != null && _overlayOwnerActive && _pet.onGround &&
        !_pet.isDragging && _m0GrabProbe == null && _m0AttentionProbe == null &&
        _m1LandingDemo == null && _m12Locomotion == null;
    internal bool HoldStageGroundTasks => _stageReview || _stageGoalX.HasValue ||
        _stageReturnSide != StageSide.Inside || (_stageSide != StageSide.Inside && ScreenOwnsPose) ||
        (CanConstrainStageWalk && BoundaryProfile.allowCrossing && BoundaryProfile.maxCrossDepth > 0 &&
        (_pet.currentTask == DesktopPet.GroundTask.MoveLeftEdge || _pet.currentTask == DesktopPet.GroundTask.MoveRightEdge));

    private void InitializeStage()
    {
        if (stageBoundaryProfile == null)
            stageBoundaryProfile = Resources.Load<StageBoundaryProfile>("M3/StageBoundaryProfile");
        if (stageBoundaryProfile == null) return;
        _boundaryLean = _modelRoot.AddComponent<BoundaryLean>();
        _boundaryLean.Initialize(_animator);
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
        if (!goal.HasValue && stage.CrossDepth > 0)
        {
            if (task == DesktopPet.GroundTask.MoveLeftEdge) goal = stage.OutsideGoal(StageSide.Left, StageRestDepth);
            if (task == DesktopPet.GroundTask.MoveRightEdge) goal = stage.OutsideGoal(StageSide.Right, StageRestDepth);
        }
        if (!goal.HasValue && stage.SideOf(oldCenter) == StageSide.Inside)
        {
            if (stage.Left == 0 && stage.Right == Screen.width) return false;
            if (proposed < stage.Left) goal = stage.Left;
            else if (proposed >= stage.Right) goal = stage.Right - 1;
        }

        int center = stage.LimitWalk(oldCenter, proposed, goal, out arrived);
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

        bool observingInside = side != StageSide.Inside && (_screenAttention?.Observing ?? false) &&
            stage.ContainsX(_stageObservationX) && !_pet.isDragging;
        float lean = observingInside
            ? (side == StageSide.Left ? -1f : 1f) * BoundaryProfile.maxSpineLean : 0f;
        _boundaryLean.SetTarget(lean, BoundaryProfile.leanDampingSeconds);
        float current = Mathf.Abs(_boundaryLean.Angle);
        if (observingInside && !_stageLeaning && current > BoundaryProfile.maxSpineLean * .44f)
        {
            _stageLeaning = true;
            TraceBoundary("boundary_view_exposed", "attention target drove an inward lean", side);
        }
        if (!observingInside && _stageLeaning && current < 2f)
        {
            _stageLeaning = false;
            if (side != StageSide.Inside)
                TraceBoundary("boundary_view_withdrawn", "lean settled after the target was released", side);
        }

        if (_stageReturnSide != StageSide.Inside && !ScreenOwnsPose && !DialogueActive &&
            _pet.onGround && !_pet.isDragging && !_pet.IsActionMovementLocked)
        {
            int goal = stage.InsideGoal(_stageReturnSide, BoundaryProfile.returnClearance);
            _stageReturnSide = StageSide.Inside;
            MoveStageTo(goal);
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
        if (_stageSide == StageSide.Inside || BoundaryProfile == null)
            return Mathf.Clamp(left, 0f, Mathf.Max(0f, Screen.width - _pet.petWidth));
        var stage = StageSpace;
        int halfWidth = _pet.petWidth / 2;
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
        if (!NearStageEdge()) return false;
        var stage = StageSpace;
#if !UNITY_EDITOR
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

    internal bool PrepareStageReview(bool right)
    {
        if (stageBoundaryProfile == null || ScreenOwnsPose || ScreenRegionAuthorized || !PrepareScreenGoldenScene())
            return false;
        EndDesktopTravel();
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
        _pet.petX = stage.InsideGoal(side, 48) - _pet.petWidth / 2;
        _pet.petVx = 0;
        _hasScreenAnchor = false;
        return true;
    }

    internal bool StartStageReviewTravel(bool right)
    {
        if (!_stageReview || !ChatManager.IsTestMode || !_pet.onGround || _pet.isDragging) return false;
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
        _stageSide = _stageReturnSide = StageSide.Inside;
        _stageLeaning = false;
        _boundaryLean?.SetTarget(0f, BoundaryProfile != null ? BoundaryProfile.leanDampingSeconds : .25f);
        _stageReview = false;
        _v1ReviewHold = false;
        if (_stageReviewProfile != null) Destroy(_stageReviewProfile);
        _stageReviewProfile = null;
    }
}
