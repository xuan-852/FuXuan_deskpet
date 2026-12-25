#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    long _roomCallEpoch=-1;
    float _listeningBearing, _seenDetail, _initialSeparation;
    bool RoomListening => _court?.Study==true && _screenAttention.CurrentControl.Epoch==_roomCallEpoch &&
        _screenAttention.CurrentControl.Authority==ControlAuthority.UserDirectCall;

    bool CallInRoom()
    {
        if (_court?.Study!=true || !M17Active || !_lifeEnabled || _pet.isDragging ||
            _motion.HasPhysicalControl || DailyUserActive || _m17Sense.IsSuppressed) return false;
        double now=Time.realtimeSinceStartupAsDouble;
        if (!_screenAttention.Call(now,"room") && !_screenAttention.TryBeginIdleDialogue(now,"room"))
            return false;
        _roomCallEpoch=_screenAttention.CurrentControl.Epoch;
        var mind=_court.Mind;
        float yaw=Mathf.DeltaAngle(_frontFacingYaw,_smoothYaw);
        float effort=_court.Balance?.Focus ?? Mathf.Max(mind.Investment,_life.Focus);
        float load=Mathf.InverseLerp(.13f,.65f,Mathf.Max(_m18Left,_m18Right));
        if (AutonomousSeat && _roomSeat.Active)
        {
            _seatNotice = 0;
            if (_seatFeedback.PelvisOnLedge < .5f) _roomSeat.CancelImmediate();
            else RequestRoomSeat(new RoomSeatIntent { Active=true, Action=RoomSeatAction.Hold,
                Silhouette=SeatSilhouette.ForwardHandsOnLap, LookAway=true,
                LookOffsetDeg=new Vector2(-50f,-4f), ViewTurnDeg=-16f });
        }
        _court.Set.Release();
        _thought.Yield(LifeReview.Forget);
        _court.Balance?.Interrupt(false);
        mind.Interrupt(yaw,load,effort);
        _listeningBearing=mind.Carry.Yaw;
        _m17.Listen(_roomCallEpoch,_listeningBearing);
        _life.Call(effort>.22f,_m18Left,_m18Right,StageCenter<Screen.width*.5f ? 1:-1,effort);
        CancelM18();
        _motion.SetGaze(new Vector2(Mathf.Clamp(-yaw/25,-1,1),0),true);
        Debug.Log($"[Room] call t={_court.Clock:F2} focus={mind.Target} effort={effort:F2} yaw={yaw:F1} kept={mind.Carry.Yaw:F1}");
        return true;
    }

    static readonly bool HistoryDemo=System.Environment.GetEnvironmentVariable("FX_PRACTICE")=="1"
        && LifeReview.Balance && DataPathConfig.IsTestMode;
    bool _practiceRead;
    static readonly string ProbeArm=System.Environment.GetEnvironmentVariable("FX_ROOM_PROBE");
    static readonly bool FollowRoomResults=System.Environment.GetEnvironmentVariable("FX_ROOM_RESULTS")=="1";
    float _roomStrokeError, _roomStrokeSamples;
    private float _seatNotice;
    private int _seatSubject=-1;

    Vector2 SeatedEyes(Vector2 fallback)
    {
        var head=_animator.GetBoneTransform(HumanBodyBones.Head);
        return head ? M0AnchorScreenPoint(head.position) : fallback;
    }

    static Vector2 SeatBearing(Vector2 offset,float yaw)
    {
        float bearing=Mathf.Atan2(-offset.x,.65f)*Mathf.Rad2Deg;
        return new Vector2(Mathf.Clamp(Mathf.DeltaAngle(yaw,bearing),-55,55),
            Mathf.Clamp(Mathf.Atan2(offset.y,Mathf.Max(.32f,Mathf.Abs(offset.x)))*Mathf.Rad2Deg,-20,22));
    }

    bool CoordinateSeat(ref M18Plan plan, M18Input input, RoomBalance b, float yaw,
        Vector2 actor, float body, bool available, double now, ref float? facing)
    {
        bool usable=_seatUsable && _court.Set.ShowLedge && _seatHasGeom;
        if (!_roomSeat.Active)
        {
            _seatSubject=-1;
            _seatNotice=0;
            if (!usable || !b.Resting || _court.Set.Lift.Payload>=0 || b.Asking ||
                input.Walking || !input.Stable || input.GoalPending || LifeReminder.StayNearby ||
                !RoomBalance.PreferSeat(b.RestTendency,b.Fatigue,b.ThreadValue,_seatDistance)) return false;
            _m17Drive.SuspendTravel();
            _repose.Release();
            _thought.Yield(false);
            RequestRoomSeat(new RoomSeatIntent { Active=true, Action=RoomSeatAction.Enter,
                Silhouette=SeatSilhouette.ForwardHandsOnLap, ViewTurnDeg=-16f });
            Debug.Log($"[SeatChoice] seek t={_court.Clock:F2} load={b.Fatigue:F2} need={b.RestTendency:F2} distance={_seatDistance:F2}");
        }
        plan=default;
        plan.HoldTravel=true;
        facing=null;
        var phase=_roomSeat.Phase;
        if (!usable) { _roomSeat.CancelImmediate(); return true; }
        if (phase==RoomSeatPhase.Rising || phase==RoomSeatPhase.Departing ||
            phase==RoomSeatPhase.Cancelling) return true;
        if (b.Target>=0)
        {
            if (_thought.Active) _thought.Yield(false);
            if (phase==RoomSeatPhase.Shifting) return true;
            if (phase==RoomSeatPhase.Seated &&
                (_roomSeat.CurrentSilhouette==SeatSilhouette.ChinProp || _seatSubject!=b.Target))
            {
                // Locate what won the bid before getting up. Unload the supporting hand first.
                _seatSubject=b.Target;
                _seatNotice=1f;
                RequestRoomSeat(new RoomSeatIntent { Active=true, Action=RoomSeatAction.Hold,
                    Silhouette=SeatSilhouette.ForwardHandsOnLap, ViewTurnDeg=-16f, LookAway=true,
                    LookOffsetDeg=SeatBearing(b.Field[b.Target].Offset+(actor-SeatedEyes(actor))/body,yaw) });
                return true;
            }
            Debug.Log($"[SeatChoice] leave t={_court.Clock:F2} target={b.Target} load={b.Fatigue:F2} work={b.WorkValue:F2} quiet={b.RestValue:F2}");
            RequestRoomSeat(new RoomSeatIntent { Active=true, Action=RoomSeatAction.Exit });
            return true;
        }
        if (phase!=RoomSeatPhase.Seated && phase!=RoomSeatPhase.Shifting) return true;

        // Attention decays with novelty and distance. A new observation can replace it immediately.
        _seatNotice *= Mathf.Exp(-.25f*(.85f+b.Fatigue));
        ApplyRoomRest(ref plan,input,b,yaw,actor,body,available,ref facing);
        facing=null;
        bool looking=_seatNotice>.07f && _seatSubject>=0 && _seatSubject<b.Field.Length &&
            b.Field[_seatSubject].Visible;
        Vector2 gaze=Vector2.zero;
        if (looking)
        {
            var offset=b.Field[_seatSubject].Offset;
            gaze=SeatBearing(offset+(actor-SeatedEyes(actor))/body,yaw);
            plan.Look=M18Focus.Horizon;
            plan.X=input.ActorX+offset.x*body/Screen.width;
            plan.Y=input.ActorY+offset.y*body/Screen.height;
            _lifeFocus=_seatNotice;
        }
        // Only learned outlines can claim a hand. A fresh account has no remembered outline.
        // Advance through the same gaze receipts used while standing.
        bool wasThinking=_thought.Active;
        bool free=!looking && !input.GoalPending && !input.Walking &&
            _seatFeedback.PelvisOnLedge>.9f && (_thought.Active || phase==RoomSeatPhase.Seated);
        RevisitRoom(ref plan,input,now,free,actor,true);
        if (_thought.Active)
        {
            Vector2 point=_court.World(_thought.Project(_thought.Progress));
            var delta=(point-SeatedEyes(actor))/body;
            // Eye rig handles local fixation. Only the residual recruits neck rotation.
            float turn=Mathf.DeltaAngle(yaw,Mathf.Atan2(-delta.x,.095f)*Mathf.Rad2Deg);
            gaze=new Vector2(.4f*turn,-Mathf.Clamp(delta.y*55f,-8f,10f));
            looking=true;
        }
        if (wasThinking!=_thought.Active)
            Debug.Log($"[SeatMemory] t={_court.Clock:F2} source={_thought.Source} active={_thought.Active} progress={_thought.Progress:F2}");
        // A supporting hand must release before a large turn. Hysteresis avoids pose chatter.
        float lean=b.Fatigue*.55f+b.Settled*.55f-_seatNotice;
        bool slight=b.FollowResults && looking && !_thought.Active && _seatNotice<.25f &&
            _roomSeat.CurrentSilhouette==SeatSilhouette.ChinProp && Mathf.Abs(gaze.x)<30;
        bool prop=!_thought.Active && (!looking || slight) && lean>(_roomSeat.CurrentSilhouette==SeatSilhouette.ChinProp ? .47f : .68f);
        var pose=prop ? SeatSilhouette.ChinProp : SeatSilhouette.ForwardHandsOnLap;
        if (phase!=RoomSeatPhase.Shifting || pose==_roomSeat.CurrentSilhouette)
            RequestRoomSeat(new RoomSeatIntent { Active=true, Action=RoomSeatAction.Hold,
                ViewTurnDeg=-16f, Silhouette=pose, LookAway=looking, LookOffsetDeg=gaze,
                FreeHandSide=_thought.Active ? _thought.Side : 0,
                HandOffset=_thought.Active ? _thought.At(_thought.Progress) : Vector2.zero });
        Debug.Log($"[SeatChoice] t={_court.Clock:F2} load={b.Fatigue:F3} work={b.WorkValue:F2} quiet={b.RestValue:F2} gaze={(looking?_seatSubject:-1)} yaw={gaze.x:F1} pose={pose} memory={_thought.Source} free={free} trace={_thought.Progress:F2}");
        return true;
    }

    // These inputs are projected by the same camera used to render the room.
    // A freely visible outline is cheap. Reading state/clarity costs a gaze receipt.
    void BalanceRoom(ref M18Plan plan,M18Input input,bool available,double now,float yaw,
        out float? facing,out float approach)
    {
        facing=null;
        approach=0;
        _lifeFocus=_lifeSocial=_lifeWeariness=_lifeUrgency=_lifeEase=0;
        _lifeQuiet=LifeReminder.Progress>=0 || LifeReminder.PanelOpen || LifeReminder.Due;
        _life.Prepare(ref input,false,LifeReminder.Due,LifeReminder.Progress,LifeReminder.PanelOpen,
            0,0,_m18.AvailableEffort,false);
        var balance=_court?.Balance;
        if (balance==null) return;
        var set=_court.Set;
        set.Release();
        if (balance.Choosing && !balance.CanObserve && !input.Revoked && !input.Away && !input.Sense.Call)
        {
            _repose.OfferQuiet(ref plan,input,false,0,0,0,0,0);
            _thought.Yield(false);
            return;
        }
        if (!available || !_court.Study || _lifeQuiet || _life.Responding ||
            input.Sense.Call || input.Cancel || input.Away || input.Revoked || _screenAttention.Busy ||
            !(input.Height>0) || _pet.isDragging || _motion.HasPhysicalControl)
        {
            bool leave=!_court.Study || input.Revoked || input.Away;
            if (balance.Choosing) _repose.OfferQuiet(ref plan,input,false,0,0,0,0,0);
            // 呼唤/权限短暂切换只是打断挂起，不永久拉黑未完事项；退出研究场景才撤回取消。
            balance.Interrupt(!_court.Study);
            if (leave)
            {
                ResetRoomRest();
                if (AutonomousSeat) { _roomSeat.CancelImmediate(); _seatNotice=0; }
            }
            _thought.Yield(leave || LifeReview.Forget);
            if (_court.Study && _life.Answer(ref plan,input)) _lifeSocial=_life.Social;
            return;
        }

        var actor=new Vector2(input.ActorX*Screen.width,input.ActorY*Screen.height);
        if (HistoryDemo && !_practiceRead)
        {
            _practiceRead=true;
            string data=System.Environment.GetEnvironmentVariable("FX_PRACTICE_PRIOR");
            if (!string.IsNullOrEmpty(data) && data.Length<=256)
            {
                var v=JsonUtility.FromJson<Vector4>(data);
                if (v.sqrMagnitude<=1.001f) balance.Practice=v;
            }
            Debug.Log($"[Practice] restored={balance.Practice}");
        }
        bool changed=set.Motion(out var moving,out float strength);
        for(int id=0;id<set.Count;id++)
        {
            var point=_court.At(id);
            balance.Field[id]=new RoomBalance.Surface {
                Visible=set.Visible(id), Movable=set.Portable(id),
                Contour=HistoryDemo ? RoomBalance.Silhouette(set.Markings(id)) : default,
                Pivot=set.FreeHinge(id), Shifting=set.InMotion(id),
                Offset=(_court.World(point)-actor)/(input.Height*Screen.height),
                Change=changed && (point-moving).sqrMagnitude<.0025f ? strength : 0
            };
        }
        balance.FollowResults=FollowRoomResults && balance.Choosing;
        balance.Probe=balance.FollowResults && DataPathConfig.IsTestMode &&
            (ProbeArm=="A" || ProbeArm=="B" || ProbeArm=="C" || ProbeArm=="D");
        balance.ExploreControl=balance.Probe && (ProbeArm=="B" || ProbeArm=="D");
        balance.FrameDetail=balance.Probe && (ProbeArm=="C" || ProbeArm=="D");
        if (balance.FollowResults)
        {
            balance.TrackChanges(now,_thought.Active || set.Lift.Payload>=0 || balance.Asking);
            if (changed && strength>.12f && balance.HandsBusy)
                Debug.Log($"[After] busy t={_court.Clock:F2} strength={strength:F2}");
        }
        int previous=balance.Target;
        if (balance.Receipt(now,_screenAttention.CurrentControl.Epoch))
        {
            var surface=balance.Field[previous];
            float distance=surface.Offset.magnitude;
            bool carried=set.Lift.Payload==previous;
            float clarity=carried ? set.Lift.Stability : surface.Movable ?
                set.FaceClarity(previous,distance) : surface.Pivot ? 0 : Mathf.Clamp01(1.35f-.38f*distance);
            float prior=balance.Knowledge(previous);
            float pending=balance.Pending(previous);
            balance.Observe(set.Sample(previous),clarity,input.Stable,
                surface.Shifting || carried && set.Lift.Stability<.1f);
            if (pending>0 && balance.Pending(previous)==0)
                Debug.Log($"[After] verified id={previous} clarity={clarity:F2} t={_court.Clock:F2}");
            float learned=balance.Knowledge(previous)-prior;
            if (learned>0 && clarity>.5f && !(balance.FollowResults && _thought.Source==previous && _thought.Progress>=1))
            {
                int side=surface.Offset.x>0 ? 1 : -1;
                _thought.Learn(previous,_court.At(previous),set.Markings(previous),
                    side,learned,clarity,carried,balance.Knowledge(previous)>.38f,
                    side>0 ? input.LeftProgress : input.RightProgress);
                if (_thought.Source==previous) _thought.FrameAt(_court.Projected(actor),CourtyardProjection.Body);
            }
        }
        bool effort=balance.Asking;
        float body=input.Height*Screen.height;
        float floorX=_court.Projected(actor).x;
        float step=CourtyardProjection.Body*9f/16;
        balance.RestAttentionOwnsChanges=RestAttentionEnabled;
        balance.SeatOccupied=AutonomousSeat && _roomSeat.Active;
        balance.SeatSupport=balance.SeatOccupied ? _seatFeedback.PelvisOnLedge *
            (.5f*(_seatFeedback.LeftHandContact+_seatFeedback.RightHandContact)) : 0f;
        plan=balance.Decide(input,yaw,_m17.Balance.Measured,set.Lift,_court.Daylight,
            (.135f-floorX)/step,(.865f-floorX)/step,(set.LightCenter.x-floorX)/step,set.LampLevel,
            restingHands:balance.Choosing && _repose.Composed);
        int target=balance.Target;
        if (HistoryDemo && target>=0 && previous!=target)
            Debug.Log($"[Practice] choice={target} similarity={balance.Familiarity(target):F3} at={_court.Clock:F2}");
        if (balance.FollowResults && target>=0 && previous!=target)
            Debug.Log($"[After] chose id={target} pending={balance.Pending(target):F2} t={_court.Clock:F2}");
        if (AutonomousSeat && balance.Choosing &&
            CoordinateSeat(ref plan,input,balance,yaw,actor,body,available,now,ref facing))
        {
            _lifeWeariness=balance.Fatigue;
            _lifeEase=Mathf.Max(_lifeEase,balance.Settled);
            return;
        }
        if (target>=0)
        {
            var at=_court.World(_court.At(target));
            plan.X=at.x/Screen.width;
            plan.Y=at.y/Screen.height;
            float wrist=balance.Side>0 ? input.LeftProgress : input.RightProgress;
            if (balance.Applied(_screenAttention.CurrentControl.Epoch,
                _m17.RequestedGeneration,_m17.PublishedGeneration,wrist))
            {
                if (balance.Tilting) set.TiltFromHand(target,wrist,_court.Clock);
                else set.Ask(target,balance.Side,balance.Effort,_court.Clock);
            }
        }
        if (balance.Probe && (balance.Bid!=null || balance.Asking || set.Lift.Payload>=0 || previous!=target))
            Debug.Log(System.FormattableString.Invariant($"[Factor] arm={ProbeArm} t={_court.Clock:F2} from={previous} to={target} {balance.Bid} frame={balance.Framing} request={plan.Reach:F2} side={plan.Side} left={input.LeftProgress:F2} right={input.RightProgress:F2} payload={set.Lift.Payload} amount={set.Lift.Amount:F2} steady={set.Lift.Stability:F2}"));
        // Working memory can borrow a free gaze, never the other way round.
        // Both the trace and the remembered cost leave together in the control.
        if (LifeReview.Forget && previous>=0 && target!=previous) _thought.Clear();
        if (previous!=target || effort!=balance.Asking)
            Debug.Log($"[Balance] t={_court.Clock:F1} from={previous} to={target} arm={balance.Asking} pivot={balance.Tilting} image={_thought.Source} known={(previous<0?0:balance.Knowledge(previous)):F2} cost={balance.Fatigue:F2}");
        _lifeFocus=balance.Focus;
        _lifeWeariness=balance.Fatigue;
        _lifeEase=balance.Ease;
        facing=balance.Facing;
        if (!LifeReminder.StayNearby) approach=balance.Travel;
        if (balance.Choosing)
        {
            Debug.Log(System.FormattableString.Invariant($"[Choice] t={_court.Clock:F2} load={balance.Fatigue:F4} active={balance.Target} hand={Mathf.Max(input.LeftProgress,input.RightProgress):F2} work={balance.WorkValue:F3} quiet={balance.RestValue:F3} thread={balance.ThreadValue:F3} seen={balance.QuestionSamples} open={balance.Questions.UnresolvedCount} place={balance.Place} step={approach:F2} x={floorX:F3} walk={input.Walking} lamp={set.LampLevel:F2} motive={plan.Motive}"));
            if (balance.Resting)
            {
                // Attention disengages from detail before the arm relaxes.
                // Look out into available space. Do not credit a sighting.
                _thought.Yield(false);
                _lifeWeariness=Mathf.Lerp(balance.RestTendency,1,balance.Settled);
                plan.Look=M18Focus.Horizon;
                plan.FollowWithHead=true;
                float ahead=-Mathf.Sin(yaw*Mathf.Deg2Rad)*.78f;
                float dx=balance.Outlook!=0 ? balance.Outlook : ahead;
                plan.X=(actor.x+dx*body)/Screen.width;
                plan.Y=(actor.y+(.08f+.31f*balance.Settled)*body)/Screen.height;
                _lifeEase=Mathf.Max(_lifeEase,balance.Settled*(1-balance.Fatigue));
                _repose.OfferQuiet(ref plan,input,approach==0 && set.Lift.Payload<0 &&
                    !balance.Asking && !_m17Drive.Engaged && !_m17Drive.Walking,
                    balance.Fatigue,balance.Settled,_m17.Balance.Measured,
                    (.865f-floorX)/step,(floorX-.135f)/step);
                if (_repose.Composed || _repose.Active)
                    Debug.Log(System.FormattableString.Invariant($"[Repose] t={_court.Clock:F2} side={plan.Side} effort={plan.Reach:F2} left={input.LeftProgress:F2} right={input.RightProgress:F2} brace={_repose.Composed}"));
                ApplyRoomRest(ref plan, input, balance, yaw, actor, body, available, ref facing);
                return;
            }
            _repose.OfferQuiet(ref plan,input,false,0,0,0,0,0);
        }
        bool quiet=target<0 && set.Lift.Payload<0 && !input.Walking && input.Stable &&
            !_m17Drive.Walking && !_m17Drive.Engaged;
        RevisitRoom(ref plan,input,now,quiet,actor,false);
        if (_thought.Active)
        {
            var point=_court.World(_thought.Project(_thought.Progress));
            facing=Mathf.Clamp(Mathf.Atan2(actor.x-point.x,.65f*input.Height*Screen.height)*Mathf.Rad2Deg*.86f,-62,62);
        }
    }

    void RevisitRoom(ref M18Plan plan,M18Input input,double now,bool quiet,Vector2 actor,bool seated)
    {
        float arm=_thought.Side>0 ? input.LeftProgress : input.RightProgress;
        bool occupied=_thought.Active;
        float support=0;
        if (seated)
        {
            support=_seatFeedback.PelvisOnLedge*Mathf.Max(_seatFeedback.LeftHandContact,_seatFeedback.RightHandContact);
            // The seat layer owns the wrist; the underlying walker's reach is not its motion.
            arm=1-Mathf.Clamp01(_thought.Side>0 ? _seatFeedback.LeftHandContact : _seatFeedback.RightHandContact);
        }
        _thought.Step(.25f,quiet,arm,input.Drives.Curiosity,input.Drives.RestDrive,input.Drives.Absorption,support);
        if (_thought.Active)
        {
            if (!occupied && seated) _thought.FrameSeated(_court.Projected(SeatedEyes(actor)),
                CourtyardProjection.Body,_seatFeedback.DesiredFacingYaw);
            if (FollowRoomResults && (!occupied && _thought.Progress==0)) _roomStrokeError=_roomStrokeSamples=0;
            if (FollowRoomResults && _thought.Progress>0 && arm>.5f)
            {
                var tip=_animator.GetBoneTransform(_thought.Side>0 ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal);
                if (tip!=null)
                {
                    var offset=_court.Projected(M0AnchorScreenPoint(tip.position))-_thought.Project(_thought.Progress);
                    _roomStrokeError+=Vector2.Scale(offset,new Vector2(16f/9f,1f)).magnitude/CourtyardProjection.Body;
                    _roomStrokeSamples++;
                }
            }
            bool completed=_thought.Attend(now,_screenAttention.CurrentControl.Epoch,.25f,arm,input.Drives.Curiosity,quiet);
            if (FollowRoomResults && completed && _roomStrokeSamples>0 && _court.Balance!=null)
            {
                float error=_roomStrokeError/_roomStrokeSamples;
                if (HistoryDemo)
                {
                    _court.Balance.Reinforce(_thought,error);
                    string data=JsonUtility.ToJson(_court.Balance.Practice);
                    string path=System.IO.Path.Combine(DataPathConfig.DataRoot,"practice.json");
                    System.IO.File.WriteAllText(path,data);
                    Debug.Log($"[Practice] earned={data} samples={_roomStrokeSamples}");
                }
                _court.Balance.CompareResult(_thought.Source,Mathf.InverseLerp(.035f,.16f,error));
                Debug.Log($"[After] outcome t={_court.Clock:F2} source={_thought.Source} delta={error:F3} pending={_court.Balance.Pending(_thought.Source):F2}");
            }
            if (_thought.Active)
            {
                var point=_court.World(_thought.Project(_thought.Progress));
                _thought.Offer(ref plan,new Vector2(point.x/Screen.width,point.y/Screen.height));
                _lifeFocus=_thought.Recall*.61f;
            }
        }
        if (occupied!=_thought.Active)
            Debug.Log($"[Balance] memory={_thought.Source} active={_thought.Active} progress={_thought.Progress:F2}");
        _lifeEase=Mathf.Max(_lifeEase,_thought.Ease);
        _lifeWeariness=Mathf.Max(_lifeWeariness,_thought.SoftEyes);
    }

    void LookInRoom(ref M18Plan p, M18Input s, bool available, double now, float yaw,
        out float? facing,out float approach)
    {
        facing=null;
        approach=0;
        var mind=_court?.Mind;
        if (mind==null) return;
        _court.Set.Release();
        if (!_court.Study || s.Revoked || s.Away || _motion.HasPhysicalControl || _pet.isDragging)
        {
            _thought.Clear();
            _court.LoseView();
            mind.Clear();
            return;
        }
        _court.Refresh(_m17Sense,LifeReminder.CanObserveWindows && !s.Sense.Flow && !_lifeQuiet);
        bool attend=available && !_lifeQuiet && !_life.Responding && !_screenAttention.Busy &&
            !s.Sense.Call && !s.Sense.Flow && s.Sense.Strength<=.02f && !ViewingDesktop &&
            p.Look!=M18Focus.Viewer;
        _court.RememberPosition(s.Stable && attend,mind.Observed && mind.Investment>.5f);
        bool outside=LifeReview.Threshold && mind.Target==_court.Patch;
        mind.Begin(.25f,attend,s.Drives.Curiosity,mind.Target>=0 &&
            _court.Set.Lift.Payload==mind.Target && mind.Finished);
        if (outside && mind.Target<0) _court.Looked();
        if (!attend || !(s.Height>0))
        {
            _thought.Yield(false);
            return;
        }
        if (LifeReview.Wings && mind.Investigating && s.Stable && !M17Walking &&
            mind.ReconsiderWork(_court.CompetingChange(s.Drives.Curiosity,s.Drives.RestDrive),
                s.Drives.Curiosity,s.Drives.Absorption))
            Debug.Log($"[Room] paused work id={mind.Unfinished} progress={mind.Memory.Progress(mind.Unfinished):F2}");
        Vector2 actor=new Vector2(s.ActorX*Screen.width,s.ActorY*Screen.height);
        float height=s.Height*Screen.height;
        var set=_court.Set;
        float arm=_thought.Side>0 ? s.LeftProgress : s.RightProgress;
        bool unoccupied=mind.Target<0 && set.Lift.Payload<0 && mind.Unfinished<0 &&
            !M17Walking && !_life.Active && !_vigil.Active && !_lifeWing.Flying && !_repose.Active &&
            !_life.Pending && !_inquiry.Handling && !s.Cancel && p.Step==0 && p.Turn==0 &&
            p.Reach==0 && p.Look==M18Focus.None && !_screenAttention.Observing;
        if (LifeReview.Reverie)
        {
            bool was=_thought.Active;
            _thought.Step(.25f,unoccupied,arm,s.Drives.Curiosity,s.Drives.RestDrive,s.Drives.Absorption);
            if (was!=_thought.Active) Debug.Log($"[Rest] t={_court.Clock:F2} active={_thought.Active} id={_thought.Source} progress={_thought.Progress:F2}");
            _lifeEase=Mathf.Max(_lifeEase,_thought.Ease);
            _lifeWeariness=Mathf.Max(_lifeWeariness,_thought.SoftEyes);
        }
        if (mind.Target<0)
        {
            if (set.Lift.Payload>=0 || M17Walking || _life.Active || _vigil.Active || _lifeWing.Flying || _repose.Active ||
                p.Reach>0 || p.Step!=0 || _inquiry.Handling) return;
            bool motion=set.Motion(out var moving,out float weight);
            if (LifeReview.Wings) moving=WingSpace.ToWing(moving);
            for (int i=0;i<set.Count;i++)
            {
                if (!set.Visible(i)) continue;
                var point=_court.At(i);
                float separation=Vector2.Distance(_court.World(point),actor)/height;
                mind.Consider(i,point,separation,motion && (moving-point).sqrMagnitude<.0025f ? weight:0,
                    set.Portable(i),s.Drives.Curiosity,s.Drives.Absorption,s.Drives.RestDrive,_court.Familiarity(point)+_thought.Affinity(i,point));
            }
            _court.OfferView(actor,height,s.Drives.Curiosity,s.Drives.RestDrive);
            if (mind.Choose())
            {
                _thought.Yield(false);
                Debug.Log($"[Room] bid t={_court.Clock:F2} id={mind.Target}");
            }
            else if (_thought.Active || _thought.Ink>.12f && unoccupied)
            {
                bool done=_thought.Attend(now,_screenAttention.CurrentControl.Epoch,.25f,arm,
                    s.Drives.Curiosity,s.Stable && !s.Walking);
                if (done) Debug.Log($"[Rest] resolved t={_court.Clock:F2} id={_thought.Source}");
                if (_thought.Active)
                {
                    var cue=_court.World(_thought.Project(_thought.Progress));
                    _thought.Offer(ref p,new Vector2(cue.x/Screen.width,cue.y/Screen.height));
                    facing=Mathf.Clamp(Mathf.Atan2(actor.x-cue.x,.65f*height)*Mathf.Rad2Deg*.86f,-54,54);
                    _lifeFocus=Mathf.Max(_lifeFocus,.42f*_thought.Recall);
                    return;
                }
                if (_thought.Ink>.12f && _thought.Progress>=1)
                {
                    // The eyes can linger over the whole impression as the
                    // wrist drops. A new observation always wins above.
                    Vector2 atRest=_court.World(_thought.Project(.5f));
                    p.Look=M18Focus.Horizon;
                    p.FollowWithHead=true;
                    p.Motive="reflect";
                    p.X=atRest.x/Screen.width;
                    p.Y=atRest.y/Screen.height;
                    p.HoldTravel=true;
                    return;
                }
            }
        }
        if (mind.Target<0)
        {
            if (s.Stable && p.Look==M18Focus.None && p.Turn==0 && !s.Cancel && !LifeReminder.StayNearby &&
                !_life.Pending && !(_continuity?.Occupied ?? false))
            {
                approach=_court.PreferSide(s.Drives.RestDrive);
                if (approach!=0)
                {
                    facing=-90*Mathf.Sign(approach);
                    p.HoldTravel=true;
                }
            }
            return;
        }
        var control=_screenAttention.CurrentControl;
        bool fresh=!mind.Observed;
        float prior=mind.Expected;
        bool witnessed=mind.Observe(now,control.Epoch,_court);
        if (mind.Target<0) return;
        if (witnessed)
        {
            if (fresh || Mathf.Abs(prior-mind.Expected)>.1f)
                Debug.Log($"[Room] saw t={_court.Clock:F2} id={mind.Target} prior={prior:F2} now={mind.Expected:F2} delta={mind.Difference:F2} yaw={yaw:F1}");
        }
        var lift=set.Lift;
        bool lifted=lift.Payload==mind.Target;
        // Follow the real projected surface continuously. Do not sample its value here.
        Vector2 at=_court.World(lifted ? _court.At(mind.Target) : mind.Point);
        Vector2 offset=(at-actor)/height;
        bool through=LifeReview.Threshold && mind.Target==_court.Patch;
        float bearing=through ? DesktopAttention.Bearing(offset.x*_modelHeightMeters,DesktopDepth,yaw)
            : Mathf.Atan2(-offset.x,.65f)*Mathf.Rad2Deg;
        float gap=Mathf.Abs(Mathf.DeltaAngle(yaw,bearing));
        // Express a ray of interest. The active motion provider alone owns
        // the turn, wrist path, fingers and whether support permits a reach.
        // The same attention budget lets a recent interlocutor compete
        // with the current object. Disagreement alone has no social target.
        float social=mind.SocialBid*(1+s.Drives.SocialDrive);
        bool share=mind.PreferCompany(s.Drives.SocialDrive);
        float turnLimit=through ? 145 : 72;
        facing=share ? Mathf.Clamp(yaw*.36f,-20,20) : Mathf.Clamp(bearing*.91f,-turnLimit,turnLimit);
        if (lifted && !share) facing=null;
        float distance=Mathf.Abs(offset.x);
        bool study=mind.Investigating && !mind.Finished && mind.Observed;
        if (fresh) { _seenDetail=0; _initialSeparation=distance; }
        // Reassess after a clear change of vantage. Looking should not
        // require walking right up to every non-manipulable surface.
        float gain=LifeReview.Wings && !mind.Investigating ? Mathf.Max(0,_initialSeparation-distance) : 0;
        if (witnessed && !lifted && study)
            _seenDetail=set.FaceClarity(mind.Target,offset.magnitude);
        float range=study ? mind.ComfortableRange(s.Drives.Curiosity,s.Drives.RestDrive) :
            LifeReview.Wings ? WingSpace.InspectRange(mind.Investment,s.Drives.RestDrive,mind.Memory.Progress(mind.Target)) : 1.12f;
        if (study && !share && !lifted && distance<range && Mathf.Abs(bearing)>53)
            facing=Mathf.Sign(bearing)*50;
        if (LifeReview.Wings && study) range=Mathf.Min(1.03f,range);
        if (gain>.55f) range=Mathf.Max(range,distance);
        if (!share && !lifted && mind.Observed && distance>range && mind.Investment>.54f &&
            mind.Reconsider<.35f && !LifeReminder.StayNearby)
            approach=Mathf.Sign(offset.x)*(distance-Mathf.Max(.71f,range-.34f));
        if (share) _lifeSocial=Mathf.Max(_lifeSocial,Mathf.Clamp01(social));
        float intensity=mind.Interest*Mathf.InverseLerp(1.45f,.46f,offset.magnitude);
        float doubt=Mathf.Max(Mathf.Abs(mind.Difference),mind.Carry.Surprise);
        // A cue strongly contradicted by the new evidence no longer buys
        // an outward reach. The same uncertainty contributes to self-support.
        float reserve=Mathf.Clamp01((doubt+.48f*mind.Reconsider)*mind.Investment);
        float reach=(.42f+.56f*intensity)*(1-.72f*doubt);
        int side=lifted ? lift.Side : offset.x>0 ? 1:-1;
        bool offer=study && !share && (lifted || _seenDetail<.55f && gap<26 && distance<=range) &&
            mind.Investment>.6f && !M17Walking && mind.Reconsider<.35f;
        float evidence=mind.Memory.Progress(mind.Target);
        if (offer)
        {
            reach=.76f-.18f*evidence+.1f*s.Drives.Absorption;
            set.Ask(mind.Target,side,reach,_court.Clock);
        }
        bool releasing=lifted && mind.Finished && !share;
        if (releasing)
        {
            _lifeEase=Mathf.Max(_lifeEase,.88f);
            reach=.24f+.37f*lift.Amount;
            offer=lift.Amount>.16f;
        }
        if (!mind.Finished && witnessed && s.Stable && !share && !M17Walking)
        {
            float clarity=study ? (lifted ? lift.Stability : _seenDetail) :
                LifeReview.Wings ? Mathf.Clamp01(1.02f-.115f*offset.magnitude+.09f*gain) :
                Mathf.Clamp01(1.5f-offset.magnitude);
            if (fresh || study && clarity>.5f)
                Debug.Log($"[Detail] t={_court.Clock:F2} id={mind.Target} progress={evidence:F2} clarity={clarity:F2} move={lift.Amount:F2}");
            mind.Examine(.25f,clarity,lifted,s.Drives.Absorption);
            if (LifeReview.Reverie && study && clarity>.5f)
            {
                float learned=mind.Memory.Progress(mind.Target)-evidence;
                _thought.Learn(mind.Target,_court.At(mind.Target),set.Markings(mind.Target),
                    side,learned,clarity,lifted,mind.Finished,side>0?s.LeftProgress:s.RightProgress);
            }
            if (mind.Finished)
            {
                _lifeEase=Mathf.Max(.8f,_lifeEase);
                Debug.Log($"[Detail] satisfied t={_court.Clock:F2} id={mind.Target} lifted={lifted} practice={mind.Practice:F2} distance={distance:F2}");
            }
        }
        // An already legible face can be considered in place. The hand is
        // self-directed, the point of regard remains on the visible surface.
        bool consider=study && !lifted && !share && _seenDetail>.55f && evidence>.08f &&
            s.Stable && !M17Walking && mind.Reconsider<.35f;
        if (consider) reserve=.39f+.38f*Mathf.Sin(evidence*Mathf.PI);
        bool gather=!offer && reserve>.26f && s.Stable && !M17Walking;
        p=new M18Plan {
            Look=share ? M18Focus.Viewer : M18Focus.Horizon, X=at.x/Screen.width, Y=at.y/Screen.height,
            HoldTravel=true, FollowWithHead=true, Desktop=through && !share, Motive=share ? "consult" : "inspect", Result="none",
            Focus=offer ? M18Focus.Cue : gather ? M18Focus.Hand : M18Focus.None,
            Side=offer ? side : gather ? -side : 0,
            Reach=offer ? reach : gather ? .34f+.43f*reserve : 0,
            Lift=gather ? .58f*reserve : releasing ? .36f*lift.Amount-.20f :
                offer ? .31f-.38f*evidence : 0,
            Spread=gather ? -.64f*reserve : side*Mathf.Clamp((yaw-bearing)/65,-.7f,.7f),
            Depth=gather ? .15f : offer ? .69f-.24f*evidence : 0,
            Incline=lifted ? .16f+.28f*Mathf.Sin(evidence*Mathf.PI) : .55f*intensity,
            Bend=offer ? .14f+.31f*evidence : Mathf.Clamp01(.16f+.61f*doubt+.33f*reserve),
            Surprise=mind.Difference
        };
        if (LifeReview.Wings && mind.Observed && !mind.Investigating && !mind.Finished && !share &&
            !M17Walking && s.Stable && approach==0 && distance<=Mathf.Min(range,1.38f) && !s.Cancel)
            WingSpace.Lean(ref p,-side,s.Drives.Curiosity,s.Drives.RestDrive,evidence);
        _lifeFocus=releasing ? .24f*lift.Amount : Mathf.Max(_lifeFocus,mind.Investment);
        _m18Alert=Mathf.Max(_m18Alert,doubt);
        _m18Concern=Mathf.Max(_m18Concern,mind.Reconsider*.68f);
    }
}
#endif
