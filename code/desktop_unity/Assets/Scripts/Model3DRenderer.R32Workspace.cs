#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    IWorkspacePolicy _workspace;

    bool R32WorkspaceActive => _workspace != null && R32DailyActive && (!LifeReview.Empty || CeilingMode=="C") &&
        _lifeEnabled && _m17!=null && _reader==null && _observer==null;

    bool R32CanSample => R32WorkspaceActive && M17Active && !_m17Call && !_m18Cancel &&
        !DailyUserActive && !ScreenOwnsPose && !_screenAttention.Observing && !SelectingScreenRegion &&
        _screenAttention.CurrentControl.Authority==ControlAuthority.Autonomous;

    R32Workspace.Decision AssessWorkspace(R32Workspace.Sample sample, M18Input input,
        double now, float ppm, float height, ref M18Plan plan, ref float travel, bool privateRoute)
    {
        _reserved37=false;
        if (!R32WorkspaceActive)
        {
            _workspace?.Reset();
            return default;
        }
        var stage=StageSpace;
        var body=new R32Workspace.Layout(stage,StageCenter,M19Clearance) {
            Width=Screen.width, Height=Screen.height,
            Top=_inputBounds.yMin, Bottom=_inputBounds.yMax, HalfWidth=_inputBounds.width*.5f,
            PixelsPerMetre=ppm
        };
        bool free=input.Free && !input.Revoked && !input.Cancel &&
            !input.Sense.Call && !LifeReminder.StayNearby && !_lifeQuiet && !_desktopGrab &&
            _stageSide==StageSide.Inside && !_pet.isDragging && !_pet.isPaused && _pet.onGround &&
            !_pet.IsActionMovementLocked && !RuleTravel && !_motion.HasPhysicalControl &&
            !_motionDirector.IsPlayingAction && !StageReturnInProgress && !_stageGoalX.HasValue;
        bool allowed=free && !input.Away;
        YieldWorkspace37(now,sample,body,allowed,ref plan,ref travel);
        bool settled=input.Stable && _m17.Settled && !M17Walking;
        bool ready=settled && !input.GoalPending &&
            !_m17Drive.Engaged && !_m17Drive.HasSuspendedTravel && !_m17Drive.Recall &&
            !_life.Active && !_life.Pending && !_life.Responding && !_vigil.Active && !_repose.Active &&
            !_lifeWing.Flying && !ViewingDesktop && plan.Reach<=0 && !plan.Carrying && plan.Brace<=0;
        int walk=_m17Drive.Walking ? -Math.Sign(_m17Drive.Facing) : 0;
        int target=stage.LimitWalk(body.Center,body.Center+Mathf.RoundToInt(travel*height),
            null,out _,false,M19Clearance);
        // A measured private trip needs valid stage geometry, not an invented
        // pointer. A live work sample always takes the normal workspace path.
        bool local=privateRoute && input.Away && free && R32CanSample && !sample.Valid &&
            !sample.Busy && !_reserved37 && body.Valid && _workspace.State==R32Workspace.ExitState.Idle &&
            input.Desktop.Control==_screenAttention.CurrentControl.Epoch;
        R32Workspace.Decision decision;
        if (local)
        {
            _workspace.Reset();
            decision=default;
        }
        else decision=_workspace.Evaluate(now,_screenAttention.CurrentControl.Epoch,sample,body,
            allowed,ready,walk,target-body.Center,settled);
        CeilingWorkspace(allowed,ready,settled,decision,body);
        if (local) FxRuntime.Report("workspace","local-stage");
        else ReportWorkspace(allowed && sample.Valid && body.Valid);
        // A pointer can win a short look, never a sequence of approach steps.
        if (plan.Focus==M18Focus.Cue) plan.Step=0;
        if (decision.Brake || decision.Clearing)
        {
            if (plan.Motive=="survey") plan.Look=M18Focus.None;
            plan.HoldTravel=true;
            plan.Step=0;
            travel=0;
        }
        return decision;
    }

    void ReportWorkspace(bool available)
    {
        // No locations, window identifiers or input details in diagnostics.
        string state;
        switch (_workspace.State)
        {
            case R32Workspace.ExitState.Moving:
                state=_workspace.Attempts==1 ? "accepted" : "retry-accepted";
                break;
            case R32Workspace.ExitState.Settling: state="settling"; break;
            case R32Workspace.ExitState.Cleared: state="cleared"; break;
            case R32Workspace.ExitState.Recheck: state="retry-pending"; break;
            case R32Workspace.ExitState.Blocked: state="blocked"; break;
            case R32Workspace.ExitState.Lost: state="evidence-lost"; break;
            default: state=available ? "observing" : "ineligible"; break;
        }
        FxRuntime.Report("workspace",state);
    }

    void OfferWorkspaceExit(R32Workspace.Decision decision, bool nativeCaret, float ppm, float x)
    {
        if (decision.RequestPixels==0 || _m17Drive.Command!=null || M17Walking) return;
        int goal=StageCenter+decision.RequestPixels;
        if (StageSpace.LimitWalk(StageCenter,goal,null,out _,false,M19Clearance)!=goal) return;
        if (_m17Drive.Approach(decision.RequestPixels/ppm,x,true))
        {
            _workspace.Accepted(nativeCaret);
            ReportWorkspace(true);
        }
    }
}
#endif
