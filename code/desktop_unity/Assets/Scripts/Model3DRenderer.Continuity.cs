#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    ILifeContinuity _continuity;
    Vector2 _lastAttention;
    float _priorEase, _priorDoubt, _verified, _setback;

    // This is the same 4 Hz arbitration as M18. The continuation has no writer
    // of its own, no private locomotion clock and no override of a live target.
    float ContinueLife(ref M18Plan p, M18Input s, bool available, bool room, float height, float yaw)
    {
        var c = _continuity;
        if (c == null) return 0;
        // Recollection has no physical object. Do not count imagining a
        // movement as a new interaction that could feed itself.
        if (p.Motive=="recall") { c.Yield(); return 0; }
        float left = (StageCenter-StageSpace.Left)/Mathf.Max(1,height);
        float right = (StageSpace.Right-StageCenter)/Mathf.Max(1,height);
        bool quiet = available && !s.Away && !s.Cancel && !_lifeQuiet && !_life.Responding &&
            !_screenAttention.Observing && !_screenAttention.Busy && !(_expressionController?.IsSpeaking ?? false)
            && s.Sense.Strength<=.02f;
        bool unclaimed = quiet && !ViewingDesktop && p.Look==M18Focus.None;
        c.Observe(s, left, Mathf.Clamp01(Mathf.Abs(_m17.Balance.Measured)*14),unclaimed,right);
        if (!quiet)
        {
            _lastAttention=Vector2.zero;
            c.Interrupt(s.Revoked || s.Away);
            return 0;
        }

        bool sameAttention = c.SharesAttention(p) || (p.Carrying && c.Occupied && p.Look==M18Focus.Hand);
        bool free = !ViewingDesktop && (p.Reach<=0 || p.Carrying) && (p.Look==M18Focus.None || sameAttention) &&
            p.Step==0 && p.Turn==0 &&
            !_life.Pending && !_life.Active && !_lifeWing.Flying && !_vigil.Active && !_repose.Active &&
            !(_observer?.Engaged ?? _inquiry.Handling);
        // Count new evidence only. A smile still fading from another
        // activity cannot validate this one.
        float ease = Mathf.Max(_lifeEase,_observer?.Ease ?? _inquiry.Relief);
        float doubt = Mathf.Max(_observer?.Doubt ?? Mathf.Max(_inquiry.Doubt,_desktopLook?.Doubt ?? 0),_m19?.Concern ?? 0);
        if (c.Measuring && !c.Occupied)
        {
            if (ease>_priorEase+.01f) _verified=Mathf.Max(_verified,ease);
            if (doubt>_priorDoubt+.01f) _setback=Mathf.Max(_setback,doubt);
            if (!c.Same(p)) c.Release(_verified,_setback);
        }
        _priorEase=ease;
        _priorDoubt=doubt;
        if (!free) c.Yield();
        if (free && c.Explore(ref p,s,left,right,_m17.Balance.Measured))
            free=false;
        if (!c.Measuring)
        {
            _verified=_setback=0;
            if (p.Reach>.1f && !p.Carrying) _lastAttention=Vector2.zero;
        }
        c.Measure(p,s);
        // A hand can be busy without being the object of attention. In that
        // case carry the attitude, never manufacture a look at the wrist.
        if (c.Measuring && p.Look==M18Focus.Hand && !s.GoalPending && s.Stable)
        {
            var hand = _animator.GetBoneTransform(p.Side>0 ? UnityEngine.HumanBodyBones.LeftHand :
                UnityEngine.HumanBodyBones.RightHand);
            if (hand != null && _overlayCamera)
            {
                Vector2 observed = M0AnchorScreenPoint(hand.position);
                _lastAttention = new Vector2(observed.x/Screen.width,observed.y/Screen.height);
            }
        }
        _lifeFocus = Mathf.Max(_lifeFocus,c.Interest);
        _lifeEase = Mathf.Max(_lifeEase,c.Ease);
        if (!free || !s.Stable || s.Walking) return 0;
        if (c.Residue>.19f && _lastAttention!=Vector2.zero)
        {
            p.Look = M18Focus.Horizon;
            p.FollowWithHead = c.Residue>.33f || c.Doubt>.35f;
            p.X = _lastAttention.x;
            p.Y = Mathf.Lerp(s.ActorY-.18f*s.Height,Mathf.Min(_lastAttention.y,s.ActorY-.02f*s.Height),
                Mathf.Clamp01(c.Residue+.38f*c.Doubt));
            p.Motive = "consider";
            return 0;
        }
        if (s.GoalPending || !_m17.Settled || _observer!=null) return 0;
        bool mayTravel = room && !p.HoldTravel && !LifeReminder.StayNearby;
        bool needRoom=_life.WantsRoom || R32NeedsRoom(s.Facing,left,right);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (_court?.Study==true && _court.Mind.Target<0)
        {
            float easeOut=_court.Mind.Relief;
            _lifeEase=Mathf.Max(_lifeEase,easeOut*.82f);
            // The same space chooser compares staying with moving away from a
            // cramped working edge. Do not force a step away from an open site.
            float ahead=s.Facing>0 ? right : left;
            needRoom |= easeOut>.2f && Mathf.Abs(s.Facing)>.45f && ahead<.84f;
        }
#endif
        float travel = mayTravel ? c.Choose(left,right,s.Facing,s,needRoom) : 0;
        // A changed view alone never buys a turn. Preserve the useful side
        // of the stance unless an actual competing bid needs more room.
        if ((!mayTravel || Mathf.Abs(c.Direction)<=.04f) &&
            ((c.NeedAttention && Mathf.Abs(s.Facing)>.77f) || _repose.NeedsRoom))
        {
            p.Turn = -Mathf.Sign(yaw)*Mathf.Clamp(Mathf.Abs(yaw)-27,27,68);
            return 0;
        }
        if (mayTravel && Mathf.Abs(c.Direction)>.04f)
        {
            p.Look = M18Focus.Horizon;
            p.FollowWithHead=true;
            p.X = Mathf.Clamp01(s.ActorX+Mathf.Sign(c.Direction)*.48f*s.Height/s.Aspect);
            p.Y = s.ActorY-.16f*s.Height;
            p.Motive = "survey";
        }
        return travel;
    }
}
#endif
