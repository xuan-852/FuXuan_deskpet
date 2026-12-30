#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    // Isolated workshop switches. Both default on; setting 0 keeps the P8
    // behaviour so one build can run the off/support/attention/both matrix.
    internal static readonly bool RestSupportEnabled =
        Environment.GetEnvironmentVariable("FX_ROOM_REST_SUPPORT") != "0";
    internal static readonly bool RestAttentionEnabled =
        Environment.GetEnvironmentVariable("FX_ROOM_REST_ATTENTION") != "0";

    readonly RestSupport _restSupport = new RestSupport();
    FuXuanPet.Core.M2.GazeDwell _restDwell;
    long _restTicket, _restEpoch;
    int _restOffered = -1;
    double _restSampleAt = -1;
    ResidentObservation[] _restCandidates;

    void ForgetRoomReceipt()
    {
        _restDwell = default;
        _restOffered = -1;
        _restSampleAt = -1;
    }

    // Called only by the same authorized, committed-pose gate as M22.
    // Another Horizon request, or a previous seat, cannot confirm this one.
    void WitnessRoomRest(long epoch)
    {
        if (_restOffered < 0 || _restEpoch != epoch || _companionRuntime == null ||
            !ReferenceEquals(_restBoundCourt,_court) || _court == null || _restOffered >= _court.Set.Count ||
            _companionRuntime.Focus.Ticket != _restTicket ||
            _m22Focus != M18Focus.Horizon || (_m18Plan.Motive != "rest-turn" &&
            _m18Plan.Motive != "rest-glance") || !_court.Set.Visible(_restOffered)) return;
        var target = _court.World(_court.At(_restOffered));
        var aim = new Vector2(_m18Plan.X * Screen.width, _m18Plan.Y * Screen.height);
        if ((target - aim).sqrMagnitude > 64f) return;
        _restDwell.Commit(Time.realtimeSinceStartupAsDouble, _m22Aim,
            _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg,
            _m18Plan.FollowWithHead);
    }
    CourtRoom _restBoundCourt;
    RestSupportChoice _restLastChoice = RestSupportChoice.BothDown;
    RestAttentionMode _restLastMode = RestAttentionMode.None;
    int _restLastTarget = -1;
    string _restLastApplied = "";
    bool _restReleased;
    double _restSupportLogAt = -10d;
    double _restAttentionLogAt = -10d;

    void BindRoomRest()
    {
        if (ReferenceEquals(_restBoundCourt, _court)) return;
        if (_restBoundCourt != null) _companionRuntime?.Focus.LeaveSpace();
        _restBoundCourt = _court;
        _restSupport.Reset();
        ForgetRoomReceipt();
        _restLastChoice = RestSupportChoice.BothDown;
        _restLastMode = RestAttentionMode.None;
        _restLastTarget = -1;
        _restLastApplied = "";
        _restReleased = false;
        _restSupportLogAt = _restAttentionLogAt = -10d;
    }

    internal void ResetRoomRest()
    {
        _restSupport.Reset();
        ForgetRoomReceipt();
        _companionRuntime?.Focus.Reset();
        _restLastChoice = RestSupportChoice.BothDown;
        _restLastMode = RestAttentionMode.None;
        _restLastTarget = -1;
        _restLastApplied = "";
        _restReleased = false;
        _restSupportLogAt = _restAttentionLogAt = -10d;
    }

    void ApplyRoomRest(ref M18Plan plan, M18Input input, RoomBalance balance, float yaw,
        Vector2 actor, float bodyPixels, bool available, ref float? facing)
    {
        BindRoomRest();
        double now = _court != null ? _court.Clock : 0d;

        // Rest attention only changes gaze/turn, never the body support state.
        if (RestAttentionEnabled && !_repose.Active && _companionRuntime != null)
        {
            int count = _court.Set.Count;
            if (_restCandidates == null || _restCandidates.Length != count)
                _restCandidates = new ResidentObservation[count];
            var candidates = _restCandidates;
            float maxChange = 0f;
            int visibleCount = 0;
            for (int i = 0; i < count; i++)
            {
                var surface = balance.Field[i];
                bool visible = surface.Visible && _court.Set.Visible(i);
                float change = Mathf.Clamp01(balance.Notice(i));
                // Do not sweep through a queue of weaker leads while still looking.
                if (balance.FollowResults && balance.SeatOccupied && _seatSubject>=0 &&
                    i!=_seatSubject && _seatNotice>.07f && change<=_seatNotice*2f) change=0;
                if (visible)
                {
                    visibleCount++;
                    if (change > maxChange) maxChange = change;
                }
                candidates[i] = new ResidentObservation
                {
                    Id = i,
                    Position = surface.Offset,
                    Near = 1 - Mathf.InverseLerp(.3f,1.4f,surface.Offset.magnitude),
                    Visible = visible,
                    Unfinished = balance.AttentionUnfinished(i),
                    Change = change,
                    Known = Mathf.Clamp01(balance.Knowledge(i)),
                    Expense = balance.AttentionExpense(i)
                };
            }
            var context = new RestAttentionContext
            {
                Occluded = !balance.CanObserve,
                UserPreempted = input.Cancel || input.Away || input.Sense.Call || input.Sense.Flow ||
                    DailyUserActive || _screenAttention.Observing || _screenAttention.Busy ||
                    _lifeQuiet || !available || input.GoalPending || input.Walking || !input.Stable ||
                    _m17Drive.Engaged,
                Revoked = input.Revoked
            };
            var focus = _companionRuntime.Focus;
            long epoch = _screenAttention.CurrentControl.Epoch;
            float span = _restSampleAt < 0 ? .25f : (float)(now - _restSampleAt);
            bool seen = _restEpoch == epoch && _restOffered >= 0 &&
                _restDwell.TryConsume(Time.realtimeSinceStartupAsDouble);
            var decision = focus.Step(unchecked((int)_companionRuntime.Epoch),span,candidates,context,
                seen ? _restOffered : -1, _restTicket);
            if (balance.FollowResults && balance.SeatOccupied && focus.ConfirmedId >= 0)
                balance.Offered(focus.ConfirmedId);
            if (seen || _restOffered != decision.TargetId || epoch != _restEpoch ||
                span <= 0 || span > .5f) _restDwell = default;
            _restEpoch = epoch;
            _restSampleAt = now;
            _restOffered = decision.TargetId;
            _restTicket = focus.Ticket;
            if (decision.Mode != RestAttentionMode.None && decision.TargetId >= 0 &&
                decision.TargetId < count)
            {
                Vector2 point = _court.World(_court.At(decision.TargetId));
                plan.Look = M18Focus.Horizon;
                plan.FollowWithHead = decision.WorthTurning;
                plan.X = Mathf.Clamp01(point.x / Screen.width);
                plan.Y = Mathf.Clamp01(point.y / Screen.height);
                plan.Motive = decision.WorthTurning ? "rest-turn" : "rest-glance";
                plan.HoldTravel = true;
                if (decision.WorthTurning && input.Stable && !input.Walking)
                {
                    facing = Mathf.Clamp(Mathf.Atan2(actor.x - point.x,
                        .65f * Mathf.Max(1f, bodyPixels)) * Mathf.Rad2Deg * .86f, -28f, 28f);
                }
                _lifeFocus = Mathf.Max(_lifeFocus, decision.Attention);
            }
            if (AutonomousSeat && balance.SeatOccupied && decision.Mode!=RestAttentionMode.None)
            {
                if (balance.FollowResults && decision.TargetId>=0)
                {
                    Debug.Log($"[After] attention={decision.Mode} id={decision.TargetId} value={decision.Attention:F2} t={now:F2}");
                }
                _seatNotice=balance.FollowResults && decision.TargetId>=0
                    ? Mathf.Max(decision.Attention,balance.Pending(decision.TargetId))
                    : decision.Attention;
                _seatSubject=decision.TargetId;
            }
            bool attentionChanged = decision.Mode != _restLastMode ||
                decision.TargetId != _restLastTarget;
            if (attentionChanged || now - _restAttentionLogAt >= 1d)
            {
                _restAttentionLogAt = now;
                _restLastMode = decision.Mode;
                _restLastTarget = decision.TargetId;
                Debug.Log(FormattableString.Invariant(
                    $"[RestAttention] t={now:F2} mode={decision.Mode} target={decision.TargetId} attention={decision.Attention:F3} turn={decision.WorthTurning} yield={decision.Yielded} keepSupport={decision.KeepSupport} x={plan.X:F3} y={plan.Y:F3} look={plan.Look} yaw={yaw:F1} visible={visibleCount} maxChange={maxChange:F3}"));
            }
        }

        if (balance.SeatOccupied) return;
        // Existing support request -> measured wrists/burden/held constraint ->
        // RestSupport. The approach request is preserved until every requested
        // wrist actually arrives; only then can a side be released.
        if (RestSupportEnabled)
        {
            bool composed = _repose.Composed && plan.Focus == M18Focus.Hand && plan.Carrying;
            bool legacy = balance.Supported && plan.Focus == M18Focus.Hand && !plan.Carrying && plan.Brace > 0f;
            if (!composed && !legacy)
            {
                _restSupport.Reset();
                _restReleased = false;
                _restLastChoice = RestSupportChoice.BothDown;
                _restLastApplied = "";
                return;
            }

            int side = plan.Side >= 0 ? 1 : -1;
            bool both = composed && plan.Pair > .25f;
            float req = Mathf.Clamp01(plan.Reach);
            float reqLeft = (both || side > 0) ? req : 0f;
            float reqRight = (both || side < 0) ? req : 0f;
            float normLeft = RoomBalance.NormalizeRestWrist(_m18Left);
            float normRight = RoomBalance.NormalizeRestWrist(_m18Right);
            bool arrivedLeft = reqLeft <= 0f || RestSupport.WristReadiness(normLeft) > 0f;
            bool arrivedRight = reqRight <= 0f || RestSupport.WristReadiness(normRight) > 0f;
            bool approach = !arrivedLeft || !arrivedRight;
            bool held = _court.Set.Lift.Payload >= 0 || input.GoalPending ||
                plan.Focus == M18Focus.Cue || plan.Focus == M18Focus.Object;
            RestSupportInput supportInput = new RestSupportInput
            {
                LeftRequest = reqLeft,
                RightRequest = reqRight,
                LeftWrist = normLeft,
                RightWrist = normRight,
                BodyBurden = Mathf.Clamp01(balance.Fatigue),
                Carrying = held
            };
            RestSupportDecision support = (_restReleased || approach)
                ? new RestSupportDecision
                {
                    Choice = _restReleased ? RestSupportChoice.BothDown : RestSupportChoice.Both,
                    Action = _restReleased ? RestSupportAction.ReleaseBoth : RestSupportAction.Continue,
                    LeftStrength = _restReleased ? 0f : reqLeft,
                    RightStrength = _restReleased ? 0f : reqRight,
                    PrimarySide = reqLeft >= reqRight && reqLeft > 0f ? 1 : (reqRight > 0f ? -1 : 0),
                    Strength = _restReleased ? 0f : Mathf.Max(reqLeft, reqRight),
                    LeftEffective = false,
                    RightEffective = false
                }
                : _restSupport.Evaluate(supportInput);
            string applied = _restReleased ? "lowered-latched" : "approach";
            if (!approach && !_restReleased)
            {
                if (support.Choice == RestSupportChoice.BothDown)
                {
                    _restReleased = true;
                    LowerRestHands(ref plan);
                    applied = "lowered";
                }
                else
                {
                    applied = "kept";
                    if (support.PrimarySide != 0) plan.Side = support.PrimarySide;
                }
            }
            else if (_restReleased)
            {
                LowerRestHands(ref plan);
            }
            bool changed = support.Choice != _restLastChoice || applied != _restLastApplied;
            if (changed || now - _restSupportLogAt >= .5d)
            {
                _restSupportLogAt = now;
                _restLastChoice = support.Choice;
                _restLastApplied = applied;
                Debug.Log(FormattableString.Invariant(
                    $"[RestSupport] t={now:F2} request={reqLeft:F2}/{reqRight:F2} measured={_m18Left:F2}/{_m18Right:F2} norm={normLeft:F2}/{normRight:F2} ready={RestSupport.WristReadiness(normLeft):F2}/{RestSupport.WristReadiness(normRight):F2} arrived={(!approach)} burden={balance.Fatigue:F3} held={(held ? 1 : 0)} choice={support.Choice} action={support.Action} strength={support.LeftStrength:F2}/{support.RightStrength:F2} side={support.PrimarySide} applied={applied} latched={(_restReleased ? 1 : 0)} support={(composed ? "compose" : "legacy")}"));
            }
        }
    }

    static void LowerRestHands(ref M18Plan plan)
    {
        plan.Carrying = false;
        plan.Focus = M18Focus.None;
        plan.Side = 0;
        plan.Reach = 0f;
        plan.Depth = 0f;
        plan.Lift = 0f;
        plan.Spread = 0f;
        plan.Pair = 0f;
        plan.Offset = 0f;
        plan.Brace = 0f;
    }
}
#endif
