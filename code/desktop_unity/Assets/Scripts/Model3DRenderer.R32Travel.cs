#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    static readonly bool R32TravelEnabled = Environment.GetEnvironmentVariable("FX_R32_TRAVEL") != "0";
    readonly R32Travel _r32Travel = new R32Travel();

    bool R32TravelActive => R32DailyActive && R32TravelEnabled && _continuity!=null &&
        _reader==null && _observer==null && !SoulBridgeEnabled &&
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        !CourtyardRequested &&
#endif
        !LifeReview.Geometry && !LifeReview.Balance && !LifeReview.Threshold && !LifeReview.SeatEnabled;

    bool R32NeedsRoom(float facing, float left, float right) =>
        R32TravelActive && R32Travel.NeedsRoom(facing,left,right);

    // One body turn per current window observation. Existing head and eye
    // attention can follow it, and an explicitly authorised visual keeps its owner.
    bool R32WindowAlreadyTurning => R32TravelActive && !_desktopLook.Visual && _desktopLook.OwnsTurn;

    void ObserveR32Travel(ControlToken control)
    {
        if (!_r32Travel.Pending) return;
        bool owns=R32TravelActive && control.Authority==ControlAuthority.Autonomous &&
            _m17Drive.Walking && _m17Drive.ForPurpose && !_m17Call && !_m18Cancel &&
            !_m17Sense.IsSuppressed && ((!_m18Flow && !_m17Sense.IsAway) || (_personalDrive && _personalTrip)) && !ScreenOwnsPose && !_screenAttention.Observing &&
            !_pet.isDragging && !_desktopGrab && !_pet.isPaused && _pet.onGround &&
            !_pet.IsActionMovementLocked && !_motionDirector.IsPlayingAction && !RuleTravel &&
            !DailyUserActive && !LifeReminder.StayNearby && !_lifeQuiet &&
            !StageReturnInProgress && !_stageGoalX.HasValue;
        bool walkPose=_m17.Operation=="walk" && _m17.RequestedGeneration==_m17.PublishedGeneration &&
            _m17.Current.ControlEpoch==control.Epoch && !_bodyPoseCommit.PresentingSeed;
        float moved=_r32Travel.Observe(control.Epoch,_m17.PublishedGeneration,StageCenter,Screen.width,
            FuXuan3DDefaults.BasePixelHeight*modelScale,owns ? -Math.Sign(_m17Drive.Facing) : 0,walkPose);
        if (moved!=0) _continuity.Accepted(moved);
    }

    // Called only by the isolated review's own logger. The CSV suffix shares
    // the order of LifeContinuity.SpaceFields and contains body measurements.
    string R32TravelTrace()
    {
        var c=_continuity;
        if (!R32TravelActive) return "trip=off";
        return FormattableString.Invariant($"trip={_r32Travel.Status} bids={_r32Travel.Bids} moved={_r32Travel.Moved} retired={_r32Travel.Retired} stillSec={c.StillSeconds:F2} strain={c.Strain:F3} exploration={c.Exploration:F3} direction={c.Direction:F3} space45={c.SpaceTrace().TrimStart(',')}");
    }
}
#endif
