#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    LifeStudy _life;
    LifeInquiry _inquiry;
    readonly WakingRest _thought=new WakingRest();
    LifeRepose _repose;
    LifeVigil _vigil;
    bool QuietVigil => _lifeEnabled && _vigil.Active && _m18Plan.Brace>0;
    bool QuietAttention => QuietVigil || (_lifeEnabled && _m18Plan.Motive=="listen");
    bool _lifeEnabled, _lifeLit;
    float _lifeFocus, _lifeEase, _lifeSocial, _lifeWeariness, _lifeUrgency;
    float _lifeLight;
    bool _lifeQuiet;
    float _lifeArrival;

    void OpenLife(int seed)
    {
        _lifeEnabled = _guideHands && DailyMotion.Enabled;
        if (!_lifeEnabled) return;
        _life = new LifeStudy(seed);
        if (!LifeReview.Baseline) _continuity = _companionRuntime.Continuity;
        _inquiry = new LifeInquiry();
        if (!LifeReview.Control) _desktopLook = new DesktopAttention();
        _r37Attention = FxRuntime.CreateR37Attention();
        _repose = new LifeRepose(seed);
        BindR37Extension();
        BindR37Bearing();
        _vigil = new LifeVigil(seed);
        if (_m18.Reading == null) _m18.Reading = new AstralField();
        BeginLifeScene();
        LifeReminder.Install();
    }

    void PrepareLife(ref M18Input sample, float height)
    {
        if (!_lifeEnabled) return;
        SyncDailyField();
        var stage = StageSpace;
        float safe = Mathf.Max(1, height);
        float progress = LifeReminder.Progress;
        _lifeQuiet = progress >= 0 || LifeReminder.PanelOpen || LifeReminder.Due;
        float leftRoom = (stage.Right - StageCenter) / safe, rightRoom = (StageCenter - stage.Left) / safe;
        sample.FamiliarHands = true;
        if (_m18Plan.Carrying) sample.SupportSide=_m18Plan.Side;
        // Efference copy: a deliberate rise of the gesturing hand should
        // not win a second bid as an unexplained hand or cuff movement.
        if (_thought.Active) sample.SupportSide=_thought.Side;
        // While observing a nearby object, do not compete with another autonomous reach.
        if (_observer!=null)
        {
            _life.Prepare(ref sample,false,LifeReminder.Due,progress,LifeReminder.PanelOpen,
                leftRoom,rightRoom,_m18.AvailableEffort,false);
            sample.Item=default;
            if (sample.Sense.Strength<=.02f || _lifeQuiet || _life.Responding) sample.Cancel=true;
            return;
        }
        // Leave the user alone while concentrating. Quiet company can tire
        // too, but never let a stretch compete with a deadline or a user.
        bool sharing = progress > .035f && progress < .93f && !LifeReminder.PanelOpen && !LifeReminder.Due;
        bool busy=_thought.Active;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        busy |= LifeReview.Reverie && _court?.Study==true && _court.Mind.Target>=0;
#endif
        bool available = !busy && !LifeReminder.Due && !LifeReminder.PanelOpen && !_life.Pending &&
            !_life.Active && !_life.Responding && !_life.HasMemory && !_lifeWing.Flying && !_repose.Active;
        _vigil.Sense(sample,available,progress,LifeStudy.Near(sample),_m17.Balance.Measured,leftRoom,rightRoom);
        if (_vigil.Active && _overlayCamera)
        {
            var finger = _animator.GetBoneTransform(_vigil.Side>0 ? H.LeftIndexDistal : H.RightIndexDistal);
            var eye = _animator.GetBoneTransform(_vigil.Side>0 ? H.LeftEye : H.RightEye);
            if (finger && eye)
            {
                Vector2 cheek = M0AnchorScreenPoint(eye.position) + new Vector2(.011f*_vigil.Side,.046f)*safe;
                _vigil.Observe((M0AnchorScreenPoint(finger.position)-cheek)/safe,sample.GoalPending);
            }
        }
        SampleR37Extension();
        _repose.Sense(sample,_life.Weariness,(_lifeQuiet && !sharing) || _life.Responding || _lifeWing.Flying || _vigil.Active,
            !busy && !ViewingDesktop && !(_continuity?.Occupied ?? false) && !_life.Pending && !_life.HasMemory && !_life.Active && _m18Plan.Focus != M18Focus.Cue,
            leftRoom,rightRoom,sharing);
        if (_repose.CoverSide!=0 && _overlayCamera)
        {
            var knuckle = _animator.GetBoneTransform(_repose.CoverSide>0 ? H.LeftMiddleProximal : H.RightMiddleProximal);
            var leftEye = _animator.GetBoneTransform(H.LeftEye);
            var rightEye = _animator.GetBoneTransform(H.RightEye);
            if (knuckle && leftEye && rightEye)
            {
                Vector2 eyes = M0AnchorScreenPoint(.5f*(leftEye.position+rightEye.position));
                Vector2 mouth = eyes + Vector2.up*(.046f * safe);
                var distal = _animator.GetBoneTransform(_repose.CoverSide>0 ? H.LeftMiddleDistal : H.RightMiddleDistal);
                // The covered region lies between knuckle and fingertip.
                Vector3 centre = distal ? Vector3.Lerp(knuckle.position,distal.position,.47f) : knuckle.position;
                _repose.SeenHand((M0AnchorScreenPoint(centre)-mouth)/safe,sample.GoalPending);
            }
        }
        if (_repose.Active || _vigil.Active || _inquiry.Handling) sample.Cancel = true;
        _life.Prepare(ref sample, _astralView != null && !LifeReminder.HideLight, LifeReminder.Due, progress, LifeReminder.PanelOpen,
            leftRoom, rightRoom, _m18.AvailableEffort, !LifeReminder.HideLight && !ViewingDesktop);
        // Ambient posture and eye movements continue. No competing reach or
        // stroll while using the timer. The external control lease wins.
        if (_lifeQuiet || _life.Responding)
            sample.Cancel = true;
        if (sample.Inquiry == default || !_lifeLit) sample.Item = default;
    }

    void ProposeInquiry(ref M18Plan p, M18Input s, bool available, double now)
    {
        if (!_lifeEnabled) return;
        bool free = available && !_thought.Active && !_lifeQuiet && !_life.Responding && !_life.Pending && !_life.Active &&
            !_lifeWing.Flying && !_repose.Active && !_vigil.Active &&
            !_screenAttention.Observing && !_screenAttention.Busy;
        bool windows = !LifeReview.Threshold && LifeReminder.CanObserveWindows && (_m17Sense?.ObserveWindows ?? false);
        _inquiry.Propose(ref p,s,now,free,windows,windows ? _m17Sense.Window : default,_m18.AvailableEffort,
            _continuity?.Residue ?? 0,ViewingDesktop);
        _lifeEase = Mathf.Max(_lifeEase,_inquiry.Relief);
        _lifeFocus = Mathf.Max(_lifeFocus,_inquiry.Interest);
    }

    void ReflectLife(ref M18Plan p, bool available, M18Input sample, float yaw)
    {
        if (!_lifeEnabled) return;
        // An explicit call during typing can earn a brief look, never a
        // reach, light or cursor pursuit. A privacy veto still clears it.
        if (sample.Sense.Flow && sample.Free && !sample.Revoked && !sample.Away)
            _life.Answer(ref p,sample);
        if (available && !_life.Answer(ref p,sample))
            _repose.Propose(ref p,sample);
        int before = _life.Completed;
        if (_m18.Reading.Engaged)
        {
            _lifeSide = p.Side;
            _lifeHigh = p.Pair < .33f;
        }
        _life.Observe(p, _m18.Reading.Engaged, p.Side > 0 ? _m18Left : _m18Right,
            _astralAccord, _m18.Reading.Confidence);
        if (available && _life.Completed > before && _life.FoldReady && !LifeReminder.HideLight) ReleaseFold();
        _lifeFocus = _repose.Active || _vigil.Active ? 0 : _life.Focus;
        _lifeEase = Mathf.Max(_vigil.Ease,Mathf.Max(_life.Ease,_repose.Relief*.72f));
        if (_lifeWing.Receiving)
        {
            _lifeEase = Mathf.Lerp(.17f,.98f,_lifeWing.Recognition);
            _lifeFocus = (.65f-_lifeEase*.57f);
        }
        _lifeSocial = _life.Social;
        _lifeWeariness = Mathf.Max(_life.Weariness,_repose.Drowsy);
        _lifeUrgency = _life.Urgency;
        bool sharing = LifeReminder.Progress > .01f && LifeReminder.Progress < .95f &&
            !LifeReminder.PanelOpen && !LifeReminder.Due;
        // Let an existing support keep paying the actual arm load. A
        // successful observation need not force both arms back to neutral.
        bool support = _continuity == null || _continuity.CanSupport(_repose.Composed,p);
        if (_bearing37 != null)
            support &= _bearing37.HandSupport(sample,sharing,_repose.Composed,_m17.Balance.Measured);
        _repose.Compose(ref p,sample, support && !_thought.Active && _observer==null && available &&
            !_inquiry.Handling && !_vigil.Active && (_lifeQuiet ? sharing : !_life.WantsRoom) &&
            !_life.Pending && !_life.Active && !_life.Responding && !_lifeWing.Flying,sharing,_m17.Balance.Measured,
            _m18Plan.Look!=M18Focus.None && _m18Plan.Look!=M18Focus.Hand);
        if (_vigil.Active)
        {
            _vigil.Offer(ref p,sample);
            return;
        }
        if (!available) return;
        if (LifeReminder.StayNearby) { p.HoldTravel = true; p.Step = 0; }
        if (_lifeQuiet || _life.Pending) p.HoldTravel = true;
        if (_lifeWing.Flying)
        {
            float px = Mathf.Max(1,sample.Height*Screen.height);
            float room = (_lifeWing.Side>0 ? StageSpace.Right-StageCenter : StageCenter-StageSpace.Left)/px;
            bool free = !_lifeQuiet && !_life.Responding && !_life.Pending && !LifeReminder.HideLight &&
                p.Reach<=0 && p.Focus!=M18Focus.Cue && room>.45f;
            if (_lifeWing.Offer(ref p,sample,free,_m18.AvailableEffort)) return;
        }
        if (_lifeWing.Seen && !_lifeQuiet && !sample.Walking && p.Reach == 0 &&
            p.Focus != M18Focus.Cue && sample.Sense.Strength <= .02f)
        {
            p.Look = M18Focus.Wing;
            p.Motive = "follow-fold";
            p.FollowWithHead = true;
            p.HoldTravel = true;
        }
        if (LifeReminder.Due && _lifeUrgency > .18f && !M17Walking)
        {
            p.Look = M18Focus.Viewer;
            p.FollowWithHead = true;
            p.Motive = "remind";
            var tag = LifeReminder.PresentedBounds;
            if (tag.width <= 0 || !sample.Stable) return;
            float x = sample.ActorX * Screen.width;
            Vector2 edge = new Vector2(tag.center.x > x ? tag.xMin : tag.xMax,tag.center.y);
            Vector2 bearing = (edge - new Vector2(x, sample.ActorY * Screen.height)) /
                Mathf.Max(1, sample.Height * Screen.height);
            if (_life.Indicate(ref p, bearing, yaw, !sample.Walking, LifeReminder.PanelOpen,
                _m18Left, _m18Right, sample.GoalPending))
            {
                p.X = edge.x / Screen.width;
                p.Y = edge.y / Screen.height;
            }
        }
        else if (!ViewingDesktop && _life.WantsRoom && sample.Stable && !_lifeQuiet && !M17Walking &&
            Mathf.Abs(yaw) > 50 && p.Reach == 0 && sample.Sense.Strength <= .02f)
        {
            // Once the next activity would be hidden in profile she has a
            // reason to change her stance. The existing locomotor may refuse.
            p.Turn = -Mathf.Sign(yaw) * Mathf.Clamp(Mathf.Abs(yaw)-18,30,72);
        }
    }

    void HideLifeLight()
    {
        _lifeLight = _astralAccord = _astralEngagement = 0;
        _lifeLit = _m18Visible = _m18HaveRelative = false;
        _m18Item = default;
        _astralView?.Hide();
        _m18Star?.Body.Reset();
    }

    bool ShowLifeLight(M18Star b, float dt, Vector3 chest, Vector3 head, Vector3 elbowL, Vector3 lw,
        Vector3 elbowR, Vector3 rw, M21Hand left, M21Hand right)
    {
        bool active = _life.AllowDisplay && _life.Active && !_m18Flow && !_m18Cancel && !_m17Call &&
            !DailyUserActive && !ScreenOwnsPose && _m18Plan.Side != 0;
        if (!active && !_lifeLit) return false;
        if (!b.Ready) _lifeLit = false;
        if (active && !_lifeLit)
        {
            bool first = _m18Plan.Side > 0;
            float lift = first ? _m18Left : _m18Right;
            if (lift < .34f) return false;
            M21Hand lead = first ? left : right;
            M21Hand mate = first ? right : left;
            if (!lead.Active) return false;
            Vector3 palm = Vector3.Lerp(lead.Knuckle, lead.Index, .72f);
            float help = first ? _m18Right : _m18Left;
            if (mate.Active && _m18Plan.Pair > 0 && help > .26f)
                palm = Vector3.Lerp(palm, mate.Index, .5f);
            Vector3 birth = palm + new Vector3(0,.052f,-.028f);
            birth.y = Mathf.Min(head.y-.16f, birth.y);
            b.Reset();
            b.Step(0,_m18Inside,chest,head,elbowL,lw,elbowR,rw,false,false,
                palmL:left,palmR:right);
            if (!b.Ignite(birth)) { b.Reset(); return false; }
            _lifeLit = true;
            _m18HaveRelative = false;
        }
        _lifeLight = Mathf.MoveTowards(_lifeLight, active ? 1 : 0,
            Mathf.Clamp(dt,0,.08f) * (active ? 3.2f : 1.58f));
        if (_lifeLight > 0 || active) return true;
        HideLifeLight();
        return false;
    }
}
#endif
