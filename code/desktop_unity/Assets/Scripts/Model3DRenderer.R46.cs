#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;
using H=UnityEngine.HumanBodyBones;
using Frame46=FxRuntime.PlanFrame;
using Draft46=FxRuntime.PlanDraft;

public static partial class FxRuntime
{
    static readonly FxPort<bool> Projects46=new FxPort<bool>("ui/project-delegation");

    [FxExport("ui.projects46")]
    static FxUnit ProjectsPanel46()=>FxUnit.Provide("ui.projects46",FxDomain.Startup,
        Projects46,_=>true);
    internal static bool ProjectPanel46=>Current!=null && Current.HasPort(Projects46) && Current.Read(Projects46);

    [FxExport("ink.daily46")]
    static FxUnit Light46()=>FxUnit.Provide("ink.daily46",FxDomain.Startup,Ink41,
        _=>R41Bloom.DailyFloat46);

    // Keep all upstream observations and the normal workspace/locomotion boundary.
    // The existing Life adapter still handles every unclaimed decision.
    [FxExport("plan.starlight46")]
    static FxUnit DailyStudio46()=>FxPlan.Legacy("plan.starlight46",ResidentPlan,LifePlan,
        (host,f,d)=>host is Model3DRenderer body ? body.Offer46(host,f,d) : host.Life(f,d));
}

// The interest builds during unoccupied time. Brief input suspends an existing
// object. Losing authority retires it. No tick here advances the brush or pen.
public sealed class R46Interest
{
    public enum Action { Wait, Begin, Continue, Pause, End }
    double since=-1,last=-1,resume=-1,until;
    long owner;
    public Action Decide(double now,long epoch,bool available,bool quiet,bool active,bool finished,
        float curiosity,float rest)
    {
        if (!(now>=0 && now<double.PositiveInfinity) || epoch<0)
        { since=last=resume=-1;until=0;return active?Action.End:Action.Wait; }
        bool lost=!available || (last>=0 && (epoch!=owner || now<last || now-last>2));
        if(now<last) until=0;
        owner=epoch;last=now;
        if(lost || finished)
        {
            since=resume=-1;
            if(active) until=now+(finished?58:6);
            return active?Action.End:Action.Wait;
        }
        if(!quiet)
        {
            since=-1;
            if(!active) return Action.Wait;
            if(resume<0) resume=now+3.5;
            if(now<resume) return Action.Pause;
            resume=-1;until=now+6;
            return Action.End;
        }
        if(active && resume>=0 && now>=resume)
        { resume=-1;since=-1;until=now+6;return Action.End; }
        // Do not flash a suspended light back into a sequence of user edits.
        if(active && resume>=0)
        {
            if(since<0) since=now;
            if(now-since<1.4) return Action.Pause;
        }
        resume=-1;
        if(active) return Action.Continue;
        if(since<0) since=now;
        float wait=Mathf.Lerp(11f,5f,Mathf.Clamp01(curiosity)) + 3*Mathf.Clamp01(rest);
        return now>=until && now-since>=wait ? Action.Begin : Action.Wait;
    }
}

public partial class Model3DRenderer
{
    Func<R41Bloom> _dailyInk46;
    Trial38 _stage46;
    R46Interest _interest46;
    float _began46;
    StreamWriter _trace46;
    string _reported46;
    bool _invalid46, _brake46;
    bool Reposition46 => _stage46!=null && _study41?.Request==true && _m17Drive.ForPurpose;

    void Bind46()
    {
        var graph=FxRuntime.Current;
        if(graph==null || !graph.HasPort(FxRuntime.LifePlan) ||
            graph.Provider(FxRuntime.LifePlan)!="plan.starlight46") return;
        if(!graph.HasPort(FxRuntime.Ink41) || graph.Provider(FxRuntime.Ink41)!="ink.daily46" ||
            !graph.HasPort(FxRuntime.Think41)) return;
        _dailyInk46=graph.Read(FxRuntime.Ink41);
        _think41=graph.Read(FxRuntime.Think41);
        _interest46=new R46Interest();
        _invalid46=false;
        if(CeilingMode=="C" && DataPathConfig.IsTestMode)
        {
            _trace46=new StreamWriter(Path.Combine(DataPathConfig.DataRoot,"starlight46.csv"));
            _trace46.WriteLine("t,frame,state,points,total,permit,opacity,show,ready,following,landings");
        }
        Report46("waiting");
    }

    void Report46(string state)
    {
        if(state==_reported46) return;
        _reported46=state;
        FxRuntime.Report("starlight",state);
        if(_trace46==null) return;
        _trace46.WriteLine(FormattableString.Invariant($"{CeilingElapsed:F3},{Time.frameCount},{state},0,0,0,0,0,0,0,0"));
        _trace46.Flush();
    }

    void Receipt46(Studio41 studio,int frame)
    {
        if(_trace46==null || frame%5!=0) return;
        var field=studio.Art;
        var state=studio.Pursuit?.State;
        _trace46.WriteLine(FormattableString.Invariant($"{CeilingElapsed:F3},{frame},{field.State},{field.Count},{field.Total},{(studio.Permit?1:0)},{studio.Opacity:F3},{studio.ShowTime:F2},{(studio.Mind.Attending?1:0)},{(state?.Following==true?1:0)},{state?.Landings??0}"));
        if(frame%100==0) _trace46.Flush();
    }

    void Release46()
    {
        if(_stage46==null) return;
        _brake46=Reposition46;
        Close41();
        _stage46.Dispose();
        _stage46=null;
        _ink41=null;
    }
    void Close46()
    {
        Release46();
        _dailyInk46=null;_brake46=false;
        _trace46?.Dispose();_trace46=null;
        _interest46=null;_reported46=null;
    }

    bool MayPose46(Studio41 l,PoseFrame f) =>
        l.Permit && _m18Plan.Motive=="study41" && !_m18Plan.Desktop &&
        l.Epoch==_screenAttention.CurrentControl.Epoch && !DailyUserActive && !ScreenOwnsPose &&
        !_m17Call && !_m18Cancel && !_lifeQuiet && !_pet.isDragging && !_pet.isPaused &&
        !M17Walking && !_m17Drive.Walking && !_m17.Carrying && !_m17.Suspended &&
        f.PoiseTick37==Time.frameCount && f.PoiseFree37 &&
        f.LeftHandSupport.Weight<=0 && f.RightHandSupport.Weight<=0;

    bool CanBuild46()
    {
        if(!_bodyPoseCommit || !_animator || !_overlayCamera || !_meshRenderer ||
            !_r32Left || !_r32Right || _r32Blink<0 || _r42HeadAxis.sqrMagnitude<.5f) return false;
        foreach(var bone in new[]{H.Chest,H.Head,H.LeftUpperArm,H.RightUpperArm,
            H.LeftLowerArm,H.RightLowerArm,H.LeftHand,H.RightHand,H.LeftFoot,H.RightFoot,
            H.LeftIndexDistal,H.RightIndexDistal,H.LeftIndexIntermediate,H.RightIndexIntermediate})
            if(!_animator.GetBoneTransform(bone)) return false;
        return true;
    }

    internal Draft46 Offer46(IFxPlanLegacy host,Frame46 f,Draft46 d)
    {
        if(_interest46==null || _invalid46) return host.Life(f,d);
        var o=f.Observation;
        var p=d.Plan;
        var ws=f.Workspace;
        bool active=_stage46!=null;
        float anchor=active?_stage46.RootX:StageCenter;
        bool space=f.Ppm>0 && f.Height>0 && anchor+1.91f*f.Ppm<f.Stage.Right &&
            (!active || Mathf.Abs(StageCenter-anchor)<2.2f*f.Ppm);
        bool available=space && !o.Revoked && !o.Away && !o.Cancel && !o.Sense.Call &&
            _lifeEnabled && _observer==null && !_lifeQuiet && !_seatModeActive && _pet!=null &&
            _pet.onGround && !_pet.isDragging && !_pet.isPaused && !_desktopGrab && !_m17.Suspended &&
            !DailyUserActive && !_m17Call && !_m18Cancel && !M17Degraded && !_m17.Carrying &&
            !_motion.HasPhysicalControl && !_motionDirector.IsPlayingAction &&
            !StageReturnInProgress && _stageSide==StageSide.Inside &&
            _screenAttention.CurrentControl.Authority==ControlAuthority.Autonomous;
        bool desktop=ws.Busy || (ws.Valid && ws.FreshInput && ws.StillMs<900) ||
            o.Sense.Flow || o.Sense.Strength>.02f || _screenAttention.Busy || _screenAttention.Observing ||
            ViewingDesktop || DynamicGlanceActive || p.Desktop || (!active && d.Acquired);
        bool still=f.Stable && !o.Walking && _m17.Settled && !_m17Drive.Walking &&
            !_m17Drive.Engaged && _m17Drive.Command==null;
        bool ownsMotion=active && _study41.Open && _m18Plan.Motive=="study41" &&
            (_study41.Request || (!M17Walking && !_m17Drive.Walking));
        bool idle=!desktop && f.Available && o.Free && (still || ownsMotion) && !_m17Drive.Recall &&
            !p.Carrying && p.Brace<=0 && p.Step==0 && p.Turn==0 && d.Travel==0 &&
            !d.RoomFacing.HasValue && !_life.Active && !_life.Responding && !_lifeWing.Flying &&
            !_thought.Active && !_vigil.Active && !_repose.Active &&
            (active || (p.Reach<=0 && p.Look==M18Focus.None && p.Focus==M18Focus.None &&
                Mathf.Abs(f.Yaw)<38 && !_life.Pending));
        bool finished=active && (_study41.Art.State==R40Orbit.Task.Rest ||
            !_study41.Brush.Valid || Clock41>82 ||
            (_study41.ShowTime>14 && !_study41.Mind.Attending &&
                !_study41.Pursuit.State.Following && _study41.Mind.Reaching<0));
        var action=_interest46.Decide(f.Now,_screenAttention.CurrentControl.Epoch,available,idle,
            active,finished,o.Drives.Curiosity,o.Drives.RestDrive);
        if(action==R46Interest.Action.Pause)
        {
            var studio=_study41;
            Reconsider44(studio,studio.Epoch,false,false);
            studio.StopTrip=Reposition46;
            studio.Permit=false;
            studio.Mind.Yield();
            studio.Pursuit.State.Cancel();
            studio.Tracking=false;studio.Rotation?.ResetContact();
            if(ws.Busy || o.Sense.Flow) { studio.Ink.Hide();studio.Light.Hide(); }
            Report46("paused");
        }
        else if(action==R46Interest.Action.End)
        {
            Release46();
            Report46(finished?"rested":"released");
        }
        else if(action==R46Interest.Action.Begin || action==R46Interest.Action.Continue)
        {
            if(!active)
            {
                if(!CanBuild46()) { Report46("unavailable"); return host.Life(f,d); }
                _began46=Time.realtimeSinceStartup;
                _stage46=new Trial38(Joint38(H.Chest),_overlayCamera,StageCenter,null);
                _ink41=_dailyInk46;
            }
            try
            {
                var proposal=RunStudy41(f,_stage46,true,true);
                if(_study41.Permit && _study41.Brush.Valid)
                {
                    Report46(_study41.Open?"showing":"forming");
                    return proposal;
                }
            }
            catch(Exception e)
            {
                _invalid46=true;
                Debug.LogWarning("[R46] Starlight unavailable: "+e.GetType().Name);
            }
            Release46();Report46("unavailable");
        }
        return host.Life(f,d);
    }
}
#endif
