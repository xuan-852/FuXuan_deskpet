#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;
using PlanFrame = FxRuntime.PlanFrame;
using PlanDraft = FxRuntime.PlanDraft;

public partial class Model3DRenderer : IFxPlanLegacy, IFxPlanBoundary
{
    // Each adapter works on a copy. Updating a later plan never mutates the
    // proposal used for wrist credit or an earlier stage's graph output.
    PlanDraft IFxPlanLegacy.Attention(PlanFrame f, PlanDraft d)
    {
        var s = f.Observation.Sense;
        if (_m19Attention != null && _observer == null)
            _m19Attention.Offer(ref d.Plan, f.Available && !_thought.Active && !_lifeQuiet && !s.Call && s.Strength <= .02f &&
                !_screenAttention.Observing && !_screenAttention.Busy &&
                !(_expressionController?.IsSpeaking ?? false),
                _springBone?.LeftSleeveMotion ?? 0f, _springBone?.RightSleeveMotion ?? 0f,
                _m18Left, _m18Right, f.Input.Item, M17Walking);
        CeilingStage(CeilingStep.Attention, d);
        return d;
    }

    PlanDraft IFxPlanLegacy.Reflection(PlanFrame f, PlanDraft d)
    {
        ReflectLife(ref d.Plan, f.Available, f.Input, f.Yaw);
        CeilingStage(CeilingStep.Reflect, d);
        return d;
    }

    PlanDraft IFxPlanLegacy.Inquiry(PlanFrame f, PlanDraft d)
    {
        if (_observer != null) AttendField(ref d.Plan, f.Input, f.Available, f.Now);
        else ProposeInquiry(ref d.Plan, f.Input, f.Available, f.Now);
        CeilingStage(CeilingStep.Inquiry, d);
        return d;
    }

    PlanDraft IFxPlanLegacy.Desktop(PlanFrame f, PlanDraft d)
    {
        ObserveDesktop(ref d.Plan, f.Observation, f.Available, f.Yaw, f.Now);
        d.Acquired = _desktopLook?.ConsumeAcquisition(f.Now) == true || f.Receipt != M18Focus.None;
        CeilingStage(CeilingStep.Desktop, d);
        return d;
    }

    PlanDraft IFxPlanLegacy.Room(PlanFrame f, PlanDraft d)
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        LookInRoom(ref d.Plan, f.Observation, f.Available, f.Now, f.Yaw, out d.RoomFacing, out d.Approach);
#endif
        CeilingStage(CeilingStep.Room, d);
        return d;
    }

    PlanDraft IFxPlanLegacy.Resident(PlanFrame f, PlanDraft d)
    {
        if (_residentDaily)
            ObserveDailyResident(ref d.Plan, f.Observation, f.Now, _screenAttention.CurrentControl.Epoch);
        CeilingStage(CeilingStep.Resident, d);
        return d;
    }

    void ConsumeAcquisition(ref PlanDraft d)
    {
        if (!d.Acquired) return;
        d.Acquired = false;
        _m17Drive.ObserveNovelty();
        _continuity?.Attend();
    }

    PlanDraft IFxPlanLegacy.Life(PlanFrame f, PlanDraft d)
    {
        ConsumeAcquisition(ref d);
        var p = d.Plan;
        if (f.Personal.Independent)
        {
            // Private activity starts from an empty plan. It cannot acquire a
            // stale pointer or window when the user moves to another monitor.
            if (p.Look == M18Focus.None && p.Focus == M18Focus.None &&
                p.Reach <= 0 && !p.Carrying && p.Brace <= 0 && p.Step == 0 && p.Turn == 0 &&
                !_lifeQuiet && !_life.Responding && !_screenAttention.Observing && !_screenAttention.Busy &&
                !(_expressionController?.IsSpeaking ?? false))
            {
                d.Plan = default;
                d.Travel = ContinueLife(ref d.Plan, f.Personal.Input, true, f.Room, f.Height, f.Yaw);
                d.PersonalDrive = true;
            }
            else _continuity.Interrupt(false);
        }
        else d.Travel = ContinueLife(ref d.Plan, f.Observation, f.Available, f.Room, f.Height, f.Yaw);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        var s = f.Observation.Sense;
        _court?.ObserveAir(ref d.Plan, f.Available && !_lifeQuiet && !f.Observation.Away && !s.Call &&
            s.Strength <= .02f && !_screenAttention.Observing && !_screenAttention.Busy && !ViewingDesktop &&
            !_life.Responding && !M17Walking && d.Travel == 0, f.Now);
#endif
        CeilingStage(CeilingStep.Life, d);
        return d;
    }

    FxRuntime.WorkspacePlan IFxPlanBoundary.Admit(PlanFrame f, PlanDraft d)
    {
        var grant = f.Bid.Decision47.Choice;
        if (grant.Continuous)
        {
            // Credit belongs to the previous ticket, even if a different
            // ability just won. A studio receipt is not a desktop observation.
            var prior = f.Input.Context47.Prior;
            var end = f.Bid.Decision47.End;
            d.Acquired = _presented51 && prior.Information > 0 && prior.Finished &&
                end.Ticket == prior.Ticket && end.Reason == "finished" &&
                end.Id == FuXuanPet.Soul.Activity47Ids.Observe;
            if (_presented51 && prior.Recovery > 0 && !prior.Failed &&
                prior.Status == FuXuanPet.Soul.Activity47Status.Measured &&
                (end.Ticket == prior.Ticket && end.Reason == "finished" || grant.Ticket == prior.Ticket))
                _lifeEase = Mathf.Clamp01(_lifeEase + .05f);
        }
        ConsumeAcquisition(ref d);
        _personalDrive = d.PersonalDrive;
        FxRuntime.Report("life", _personalDrive ? "independent" : f.Observation.Revoked ? "revoked" :
            f.Observation.Away ? "interrupted" : f.Available ? "available" : "occupied");
        CeilingStage(CeilingStep.Gate, d);
        bool space49 = _actor47!=null && _continuity is FxActivity49;
        bool continuing = space49 && _actor47.Grant && _actor47.Trip.Owns(grant,f);
        bool privateRoute = space49 && f.Input.Context47.PrivateMove &&
            FxActivity49.CanTravel(f,d,grant,continuing);
        var decision = AssessWorkspace(f.Workspace, f.Observation, f.Now, f.Ppm, f.Height,
            ref d.Plan, ref d.Travel, privateRoute);
        // If the user returns or the activity changes, stop even when the
        // new primary-monitor sample is quiet and away from the walking line.
        if (space49 && _personalTrip && (!continuing || !privateRoute))
        {
            decision = new R32Workspace.Decision(true,decision.Clearing,decision.RequestPixels);
            d.Travel=d.Approach=d.Plan.Step=d.Plan.Turn=0;
            d.RoomFacing=null;
            _actor47.Trip=default;
        }
        if (space49 && privateRoute && !decision.Brake && !decision.Clearing && continuing)
            _actor47.Trip=new FxActivity49.Trip(grant,f.Observation.Desktop.Control,f.Now);
        if (_actor47 != null)
        {
            // Brake can coexist with an admitted, bounded look. No approval
            // to travel, reach or turn can be inferred from that exception.
            bool eyesOnly = _actor47.Gaze && d.Plan.Look!=M18Focus.None && d.Plan.Reach<=0 &&
                d.Travel==0 && d.Plan.Step==0 && d.Plan.Turn==0;
            // Only a private stationary hand task can survive a brake.
            bool handsOnly=FxActivity48.KeepsHands(d,f.Observation.Away,f.Personal.Independent,
                f.Input.Context47.Private,_reserved37);
            if (grant.Continuous)
            {
                bool quiet = ActivityExecution51.QuietInFlow(grant,f.Bid.Decision47.Input,d,decision,_reserved37);
                eyesOnly &= !d.Plan.Carrying && d.Plan.Brace == 0 && d.Plan.Pair == 0 &&
                    !d.RoomFacing.HasValue && d.Approach == 0;
                _actor47.Vetoed = decision.Clearing || _reserved37 || decision.RequestPixels != 0 ||
                    decision.Brake && !eyesOnly && !handsOnly && !quiet;
                if (_actor47.Vetoed)
                {
                    // Retire the voluntary draft, preserving the priority exit
                    // and the independent stop request for the motor.
                    d = default;
                    d.Plan.HoldTravel = true;
                    _personalDrive = false;
                }
            }
            else _actor47.Vetoed = decision.Clearing || (decision.Brake || _reserved37) && !eyesOnly && !handsOnly;
        }
        CeilingStage(CeilingStep.Workspace, d);
        _m18Cancel = false;
        if (_lifeEnabled && d.Plan.Look == M18Focus.Hand && d.Plan.Focus == M18Focus.Hand && d.Plan.Lift > 0)
            ReserveSightline(ref d.Plan);
        if (!grant.Continuous)
        {
            _m18Plan = d.Plan;
            _m19?.Assess(d.Plan, f.Available);
            AppraiseM18(d.Plan);
        }
        CeilingStage(CeilingStep.Admit, d);
#if FX_NEXT
        if (_actor47 != null) _actor47.Work = decision;
#endif
        return new FxRuntime.WorkspacePlan(d, decision);
    }

    FxRuntime.LocomotionPlan IFxPlanBoundary.Move(PlanFrame f, FxRuntime.WorkspacePlan admitted)
    {
        var workspaceDecision = admitted.Decision;
        var p = admitted.Draft.Plan;
        var s = f.Observation.Sense;
        var attention = _screenAttention;
        var stage = f.Stage;
        float x = f.X, ppm = f.Ppm, height = f.Height, yaw = f.Yaw, travel = admitted.Draft.Travel;
        bool free = f.Observation.Free, room = f.Room, minimal = f.Minimal;
        bool available = f.Available, away = f.Observation.Away;
        double now = f.Now;
        bool localTrip = _personalDrive && _personalTrip && _m17Drive.ForPurpose;
        bool holdHeading = f.Bid.Decision47.Choice.Continuous &&
            (workspaceDecision.Brake || workspaceDecision.Clearing || _reserved37);
        bool stopExhibit=_brake46;
        _brake46=false;
        var driveSense = localTrip ? f.Personal.Input.Sense : s;
        _m17Drive.Tick(driveSense, x, f.Observation.Speed, f.Stable, minimal || workspaceDecision.Brake || attention.Observing ||
            p.Look != M18Focus.None || ViewingDesktop || !free, free, false, attention.Busy,
            !minimal && room && !p.HoldTravel && _continuity == null, (!available || away) && !localTrip ||
            (_m17Drive.ForPurpose ? stopExhibit || (_study41 != null && _study41.StopTrip) || s.Strength > .02f || _lifeQuiet || LifeReminder.StayNearby || _observer!=null : s.Strength <= .02f),
            brakeTravel: workspaceDecision.Brake, clearingWorkspace: workspaceDecision.Clearing);
        // Retire a previous unobserved trip before a new owner can take the same direction.
        if (!_m17Drive.Walking || !_m17Drive.ForPurpose || workspaceDecision.Brake)
        {
            _personalTrip = false;
            if (_actor47!=null && (!M17Walking || workspaceDecision.Brake)) _actor47.Trip=default;
            _r32Travel.Retire();
        }
        OfferWorkspaceExit(workspaceDecision,f.Workspace.HasCaret,ppm,x);
        // Losing access erases the target immediately. Only return a
        // previously borrowed heading when no other activity has taken it.
        if (!holdHeading && _desktopLook?.NeedsNeutral==true)
        {
            if (_m17Drive.Command!=null || _m17Drive.Walking || _m17Drive.Recall)
                _desktopLook.YieldFacing();
            else if (free && !M17Walking && _m17.Settled && p.Turn==0 && p.Step==0 &&
                (Mathf.Abs(_m17Drive.Facing)<16 || _m17Drive.FacePoint(_m17Drive.Facing,0)))
                _desktopLook.YieldFacing();
        }
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (AutonomousSeat && _roomSeat.Active)
        {
            TraceArrival(now, _visitTravelStep + 1, "seated");
            // No background standing task may move the root or claim the occupied hands.
            var seated = new FxRuntime.LocomotionPlan(p, true, false);
            CeilingMove(f, seated);
            return seated;
        }
        int visitSequence = _visitTravelStep + 1;
        string travelOutcome = "gated";
        if (available && !away && !s.Call && !attention.Busy && f.Stable &&
            !M17Walking && _m17Drive.Command == null && _m17.Operation == "hold")
        {
            int side = VisitTravelGoal(out travelOutcome);
            if (side != 0)
            {
                int target = StageCenter + Mathf.RoundToInt(side * 1.05f * ppm);
                int safe = stage.LimitWalk(StageCenter, target, null, out _, false, M19Clearance);
                if (_m17Drive.Approach((safe-StageCenter)/ppm, x, true))
                {
                    travelOutcome = "accepted";
                    Debug.Log($"[H29Travel] accepted {++_visitTravelStep} from={StageCenter} goal={safe}");
                }
                else travelOutcome = "declined";
            }
        }
        TraceArrival(now, visitSequence, travelOutcome);
        if (RoomListening && _m17Drive.Recall) _m17Drive.RebaseFacing(_listeningBearing);
        float? roomFacing = admitted.Draft.RoomFacing;
        float approach = admitted.Draft.Approach;
        bool viewingOwnWork=_personalDrive && f.Input.Context47.PrivateMove && _continuity is FxActivity49;
        if (roomFacing.HasValue && !M17Walking && _m17.Settled && (available || viewingOwnWork) &&
            !workspaceDecision.Brake && !workspaceDecision.Clearing)
        {
            if (approach!=0 && f.Stable && _m17Drive.Command==null)
            {
                int desired=StageCenter+Mathf.RoundToInt(approach*height);
                int bounded=stage.LimitWalk(StageCenter,desired,null,out _,false,M19Clearance);
                if (_m17Drive.Approach(Mathf.Clamp((bounded-StageCenter)/ppm,-1.55f,1.55f),x,true))
                {
                    if (_stage46!=null && _study41!=null && p.Motive=="study41")
                    {
                        _study41.Request=true;
                        if (viewingOwnWork)
                        {
                            _personalTrip=true;
                            _actor47.Trip=new FxActivity49.Trip(f.Bid.Decision47.Choice,f.Observation.Desktop.Control,now);
                        }
                    }
                    if (_court?.Mind!=null && _court.Subject<0) _court.LeftPosition();
                }
            }
            _m17Drive.FacePoint(yaw,roomFacing.Value);
        }
#endif
        if (!holdHeading && _desktopLook?.RequestedFacing is float desiredYaw && available && !M17Walking && _m17.Settled &&
            !R32WindowAlreadyTurning && _m17Drive.FacePoint(yaw,desiredYaw))
            _desktopLook.Committed(desiredYaw,now);
        if (travel != 0 && _m17Drive.Command == null && !M17Walking && f.Stable)
        {
            int desired = StageCenter + Mathf.RoundToInt(travel * height);
            int bounded = stage.LimitWalk(StageCenter, desired, null, out _, false, M19Clearance);
            if (_m17Drive.Approach(Mathf.Clamp((bounded-StageCenter)/ppm,-1.55f,1.55f),x,true))
            {
                if (_actor47 != null && !_actor47.Vetoed) _actor47.DidMove = true;
                _personalTrip = _personalDrive;
                if (_personalTrip && _actor47!=null && _continuity is FxActivity49)
                    _actor47.Trip=new FxActivity49.Trip(f.Bid.Decision47.Choice,f.Observation.Desktop.Control,now);
                if (R32TravelActive)
                    _r32Travel.Issue(attention.CurrentControl.Epoch,_m17.PublishedGeneration,StageCenter,
                        Screen.width,height,Math.Sign(bounded-StageCenter));
                else _continuity?.Accepted(travel);
            }
        }
        // RoomToMove gates idle wandering after input has gone quiet. An
        // approach requires the opposite evidence and an unobstructed step.
        bool soulStep = _companionRuntime.Expressing && f.Bid.Step == p.Step && p.Motive == "step" &&
            room && !workspaceDecision.Brake && !workspaceDecision.Clearing;
        bool ownStep = _companionRuntime.UsesPlanner && f.Bid.Step != 0;
        bool enabled = ownStep
            ? !attention.Busy && !attention.Observing &&
                _companionRuntime.CanRelocate(f.Observation,f.Bid,p,room,workspaceDecision)
            : s.Strength > .02f || soulStep;
        if (p.Step != 0 && available && !_lifeQuiet && !away && enabled &&
            _m17.Operation == "hold" && f.Stable && !M17Walking && _m17Drive.Command == null)
        {
            int desired = StageCenter + Mathf.RoundToInt(p.Step * height);
            int bounded = stage.LimitWalk(StageCenter, desired, null, out _, false, M19Clearance);
            if (_m17Drive.Approach((bounded - StageCenter) / ppm, x, ownStep) && soulStep)
                _companionRuntime.StepIssued();
        }
        if (p.Turn != 0 && (available || _personalDrive) && (!_lifeQuiet || p.Motive == "remind") &&
            _m17.Operation == "hold" && f.Stable && !M17Walking)
            _m17Drive.Orient(yaw, p.Turn);
        // Braking travel must not pin a settled body side-on indefinitely.
        // Only the existing neutral bearing can recover here. A desktop target
        // still has to win a later observation and pass the normal visual arc.
        if (!holdHeading || ActivityExecution51.QuietInFlow(f.Bid.Decision47.Choice,
            f.Bid.Decision47.Input,admitted.Draft,workspaceDecision,_reserved37))
            RestBearing37(f,p,workspaceDecision);
        if (_m17Drive.Command != null) _m17Facing = _m17Drive.Facing;
        bool holding = _m17.Operation == "hold" && !_m17Drive.Walking && !_m17Drive.Engaged;
        bool offering = _lifeEnabled && _lifeWing.Receiving && p.Look == M18Focus.Wing && !M17Walking;
        var motion = new FxRuntime.LocomotionPlan(p, false, holding, _personalDrive, QuietVigil, offering);
        CeilingMove(f, motion);
        return motion;
    }
}
#endif
