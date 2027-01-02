#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;

public static partial class FxRuntime
{
    public static readonly FxPort<Func<IRestBearing>> BearingPort =
        new FxPort<Func<IRestBearing>>("body/rest-bearing");

    [FxExport("body.bearing37")]
    static FxUnit BearingProvider() => FxUnit.Provide("body.bearing37",FxDomain.Startup,
        BearingPort,_=>()=>new R37Bearing());

    internal static IRestBearing CreateBearing37() =>
        DailyGraph && graph.HasPort(BearingPort) ? NewInstance(graph.Read(BearingPort)) : null;
}

// A rest heading can be offered through the locomotor after a settled
// landing. Never rotate the root, lock the feet or follow a gaze target here.
public interface IRestBearing
{
    bool HandSupport(M18Input s, bool sharing, bool composed, float load);
    bool Offer(double now, long control, float yaw, bool freeToTurn, out float heading);
    void Accepted(double now);
}

public sealed class R37Bearing : IRestBearing
{
    float free, handDemand;
    double retry;
    long epoch;
    public bool HandSupport(M18Input s, bool sharing, bool composed, float load)
    {
        // No repeated folded hands solely because the resident is idle.
        bool occupied = s.Revoked || !s.Free || s.Cancel || s.Walking || s.Away || s.Sense.Flow;
        if (occupied) { handDemand=0; return false; }
        float effort=Mathf.Max(s.LeftProgress,s.RightProgress);
        bool demand = !composed && effort>.42f && Mathf.Abs(load)>.008f;
        handDemand = Mathf.MoveTowards(handDemand,demand?1f:0f,demand?.22f:.04f);
        return sharing || handDemand > (composed?.04f:.32f);
    }
    public bool Offer(double now, long control, float yaw, bool freeToTurn, out float heading)
    {
        heading=0;
        if (control!=epoch) { epoch=control; free=0; retry=0; }
        float edge=Mathf.Abs(Mathf.DeltaAngle(0,yaw));
        if (!freeToTurn || edge<66 || edge>124) { free=0; return false; }
        free+=.25f;
        if (free<.75f || now<retry) return false;
        heading=Mathf.Sign(yaw)*Mathf.Lerp(26,39,Mathf.InverseLerp(66,120,edge));
        return true;
    }
    public void Accepted(double now) { free=0; retry=now+4; }
}

public partial class Model3DRenderer
{
    IRestBearing _bearing37;
    BodyPoseCommit _poiseBody37;
    void BindR37Bearing()
    {
        UnbindR37Bearing();
        _bearing37=FxRuntime.CreateBearing37();
        if (_bodyPoseCommit == null || FxRuntime.Current==null ||
            !FxRuntime.Current.HasPort(new FxPort<Func<IPoseLayer>>("pose/extra/poise"))) return;
        _poiseBody37=_bodyPoseCommit;
        _poiseBody37.BeforeLayers37+=ObservePoise37;
        _poiseBody37.ArmHandoffEpoch=ArmHandoffEpoch52;
    }
    void UnbindR37Bearing()
    {
        if (_poiseBody37)
        {
            _poiseBody37.BeforeLayers37-=ObservePoise37;
            _poiseBody37.ArmHandoffEpoch=null;
        }
        _poiseBody37=null;
        _bearing37=null;
        _reserved37=false;
    }

    long? ArmHandoffEpoch52(bool seed)
    {
        if (_m17==null || _m17Recovery==null || _screenAttention==null || _pet==null ||
            !_pet.onGround || _pet.isDragging || _pet.isPaused || _desktopGrab || _seatModeActive ||
            SystemTrayManager.LifeHidden || _pet.IsActionMovementLocked || DailyUserActive ||
            _m17Call || M17Unavailable || _brain==null ||
            (!M17Active && _brain.Source!=_matchingSource) ||
            (!seed && !_m17Recovery.Degraded)) return null;
        var token=_screenAttention.CurrentControl;
        if (token.Authority!=ControlAuthority.Autonomous || token.Epoch!=_m17.ControlEpoch) return null;
        return token.Epoch;
    }

    void ObservePoise37(PoseFrame f)
    {
        f.PoiseTick37=Time.frameCount;
        // A change from observation to walking or speaking releases the old
        // target, but can keep physical continuity under the same authority.
        if (M17Active && _screenAttention!=null && _pet!=null && _pet.onGround &&
            !_pet.isDragging && !_pet.isPaused && !_desktopGrab && !_seatModeActive &&
            !_m17.Suspended && !M17Degraded && !SystemTrayManager.LifeHidden &&
            _screenAttention.CurrentControl.Authority==ControlAuthority.Autonomous &&
            _screenAttention.CurrentControl.Epoch==_m17.ControlEpoch)
        {
            f.MotionTick51=Time.frameCount;
            f.MotionEpoch51=_m17.ControlEpoch;
        }
        bool ok=M17Active && !_seatModeActive && _lifeEnabled && _stageSide==StageSide.Inside && _pet!=null &&
            _pet.onGround && !_pet.isDragging && !_desktopGrab && !_pet.isPaused &&
            !_pet.IsActionMovementLocked && _screenAttention!=null &&
            _screenAttention.CurrentControl.Authority==ControlAuthority.Autonomous &&
            !DailyUserActive && !_m17Call && !_m18Cancel && !_m17.Suspended && !M17Degraded &&
            _motion.ActivePoseSourceId==PoseSourceId.Locomotion && !_motionDirector.IsPlayingAction &&
            !StageReturnInProgress && !_stageGoalX.HasValue && !RuleTravel &&
            _reader==null && _observer==null && !_lifeQuiet;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (ok && AutonomousSeat && _roomSeat.Active) ok=false;
#endif
        f.PoiseFree37=ok;
        bool unoccupied=ok && !_vigil.Active && !_repose.Active && !_thought.Active &&
            !_life.Active && !_life.Responding &&
            _m18Plan.Reach<=0 && !_m18Plan.Carrying && _m18Plan.Brace<=0;
        bool anticipating=unoccupied && (_lifeWing.Flying || _life.Pending);
        f.PoiseHandsFree37=unoccupied && !anticipating;
        bool supported=unoccupied && !_reserved37 && !M17Walking &&
            _m17.Operation=="hold" && _m17.Settled && _m17.Feedback.Stable &&
            !_m17Drive.Walking && !_m17Drive.Engaged && _m17Drive.Command==null &&
            !_m17Drive.HasSuspendedTravel && !_m17Drive.Recall && !_motion.HasPhysicalControl;
        f.PoiseRest37=supported && !anticipating;
        f.Transfer51=ok && !_reserved37 && !M17Walking && !_m17Drive.Walking &&
            !_m17.SuppressFootLock && !_m17.Carrying && _m17.Operation=="hold" &&
            _m17.Feedback.Stable && _m18Plan.Step==0 && _m18Plan.Turn==0 &&
            _screenAttention.CurrentControl.Epoch==_m17.ControlEpoch;
        f.PoiseRelease45=supported && anticipating && !ScreenOwnsPose && !_m17.Carrying &&
            !_m17.SuppressFootLock && _m18Plan.Pair<=0 && _m18Plan.Step==0 && _m18Plan.Turn==0 &&
            _screenAttention.CurrentControl.Epoch==_m17.ControlEpoch;
        // A glance may continue an established stance only while locomotion
        // and the interaction checks above still permit resting. R37 retains
        // its original all-or-nothing handoff to screen observation.
        f.PoiseGlance45=f.PoiseRest37 && (DynamicGlanceActive ||
            (_screenAttention.Busy && !_screenAttention.PinsFeet));
        if (ScreenOwnsPose)
            f.PoiseFree37=f.PoiseHandsFree37=f.PoiseRest37=false;
        // Only pass a live, admitted motor goal. Do not claim the hand on a
        // declined proposal, a turn, or when work has reclaimed the pose.
        bool still=f.PoiseFree37 && _actor47!=null && _actor47.Grant && !_actor47.Vetoed &&
            !_reserved37 && (!_m18Flow || _personalDrive) && !M17Walking && !_m17Drive.Walking && !_m17.Carrying &&
            !_m17Drive.Engaged && _m17Drive.Command==null && !_motion.HasPhysicalControl &&
            _m17.Operation=="hold" && _m17.Feedback.Stable && _m18Plan.Turn==0 && _m18Plan.Step==0 &&
            _screenAttention.CurrentControl.Epoch==_m17.ControlEpoch;
        f.ChinSide48=still && _m18Plan.Motive=="ponder" && _m18Plan.Brace>0 && _m18Plan.Reach>0 &&
            !_m18Plan.Carrying && _actor47.Skill.Side==_m18Plan.Side ? _m18Plan.Side : 0;
        f.Pensive48=still && f.PoiseRest37 && _m18Plan.Look==M18Focus.None &&
            (_m18Plan.Motive=="rest" || _m18Plan.Motive=="quiet");
    }

    void RestBearing37(FxRuntime.PlanFrame f, M18Plan p, R32Workspace.Decision decision)
    {
        if (_bearing37==null || !_lifeEnabled) return;
        var o=f.Observation;
        bool available=o.Free && !o.Away && !o.Revoked && !o.Cancel && !o.Sense.Call &&
            o.Sense.Strength<=.02f && o.Stable && !_reserved37 && !_lifeQuiet &&
            !decision.Clearing && !ViewingDesktop && !R37Glancing && p.Turn==0 &&
            p.Step==0 && p.Look==M18Focus.None && p.Focus==M18Focus.None &&
            p.Reach<=0 && p.Brace<=0 && !p.Carrying && !_vigil.Active && !_repose.Active &&
            !_life.Active && !_life.Pending && !_life.Responding && !_lifeWing.Flying &&
            !_screenAttention.Busy && !_screenAttention.Observing && _m17.Settled &&
            !M17Walking && !_m17Drive.Walking && _m17Drive.Command==null &&
            !_m17Drive.Engaged && !_m17Drive.Recall && !_m17Drive.HasSuspendedTravel;
        if (_bearing37.Offer(f.Now,_screenAttention.CurrentControl.Epoch,f.Yaw,available,out float heading)
            && _m17Drive.FacePoint(f.Yaw,heading))
        {
            _bearing37.Accepted(f.Now);
            FxRuntime.Report("rest-bearing","accepted");
        }
    }
}
#endif
