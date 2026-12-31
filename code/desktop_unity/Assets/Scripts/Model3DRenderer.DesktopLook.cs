#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    DesktopAttention _desktopLook;
    ScreenHotspot? _desktopHit;
    bool _desktopAmbient, _desktopFresh, _reviewPlaced;
    float _desktopResidual;
    bool ViewingDesktop => _desktopLook != null && (_desktopLook.Engaged || _desktopLook.OwnsTurn);
    float DesktopDepth => screenPerceptionProfile != null ? screenPerceptionProfile.screenDepthMeters : .33f;
    R32Workspace.Sample _contextWorkspaceSample;

    // Baseline policies keep exact R37Glancing behavior; context37 additionally
    // presents short bounded non-Flow geometry glances through the same gaze layer.
    bool DynamicGlanceActive => R37Glancing ||
        (_r37Attention is IContextAttention37 context && context.IsPresenting &&
         _m18Plan.Desktop && _m18Plan.Motive == "glimpse" && _m18Plan.Look == M18Focus.Horizon &&
         !M17Walking && !_m18Cancel && !_m17Call && !_lifeQuiet && !_screenAttention.Observing &&
         !_screenAttention.Busy && !DialogueActive && !(_expressionController?.IsSpeaking ?? false) &&
         LifeReminder.CanObserveWindows && _m17Sense != null && _m17Sense.ObserveWindows &&
         !_m17Sense.IsSuppressed && !_m17Sense.IsAway &&
         _r37Attention.Live(_screenAttention.CurrentControl.Epoch, Time.realtimeSinceStartupAsDouble));

    void ClearDesktopLook()
    {
        if (_m18Plan.Desktop)
        {
            _m18Plan.Look=M18Focus.None;
            _m18Plan.Desktop=false;
            ResetM22Attention();
        }
        _desktopLook?.Clear();
        _r37Attention?.Reset();
        _desktopSample=default;
        _repose?.ReleaseGather();
        _desktopHit=null;
        _desktopFresh=false;
        _desktopResidual=0;
    }

    bool ReceiveDesktopHit(ScreenHotspot hit, bool ambient)
    {
        if (_desktopLook==null || !M17Active || _observer!=null) return false;
        if (ambient ? _ambientOptIn : ScreenRegionAuthorized)
        {
            if (_desktopAmbient!=ambient && _desktopLook.Visual) ClearDesktopLook();
            _desktopHit=hit;
            _desktopFresh=true;
            if (!ambient) _pixelHitAccepted++;
            if (!ambient)
            {
                _lastPixHitX = hit.Pixel.x / Mathf.Max(1, Screen.width);
                _lastPixHitY = hit.Pixel.y / Mathf.Max(1, Screen.height);
            }
            _desktopAmbient=ambient;
        }
        return true;
    }

    // Read the one permitted candidate before policy selection. Reuse that
    // same sample below for the gaze/turn bid; no second sensor read.
    DesktopAttention.Sample _desktopSample;

    ResidentView ReadDesktopView(M18Input s, bool available, long control, double now)
    {
        _desktopSample=default;
        var look=_desktopLook;
        if (look==null || LifeReview.Threshold) return ResidentView.DesktopEmpty;
        bool windows=LifeReminder.CanObserveWindows && _m17Sense.ObserveWindows;
        bool flow=R37CanObserve(s);
        if (!flow && !(_r37Attention is IContextAttention37)) _r37Attention?.Reset();
        bool visual=(!flow || _r37Attention is IContextAttention37) && !_pixelCapturePaused && (_desktopAmbient ? _ambientOptIn : ScreenRegionAuthorized);
        if (!available || _lifeQuiet || _observer!=null || _life.Responding ||
            _screenAttention.Observing || _screenAttention.Busy || DialogueActive ||
            (_expressionController?.IsSpeaking ?? false) || s.Cancel || s.Away || s.Revoked ||
            (s.Sense.Flow && !flow) || s.Sense.Call || !s.Free)
        {
            ClearDesktopLook();
            return ResidentView.DesktopEmpty;
        }
        if ((look.HasPoint && (look.Visual ? !visual : !windows)) ||
            (look.Tracked.Track != 0 && (look.Tracked.Visual ? !visual : !windows))) look.Clear();
        if (flow && (look.HasPoint || look.Engaged || look.OwnsTurn || look.RequestedFacing.HasValue))
        {
            // Retire any previous body request without discarding a matched
            // geometry token. A flow glance never occupies the work area.
            look.SuspendActuation();
            look.YieldFacing();
            _repose.ReleaseGather();
        }
        if (!visual || _desktopHit?.ExpiresAt<=now) _desktopHit=null;
        var previous=look.Tracked;
        var w=_m17Sense.Window;
        var continuation=windows && previous.Track>0 && !previous.Visual ?
            _m17Sense.ContinueWindow(previous.Position.x,previous.Position.y,previous.Size.x,previous.Size.y) : default;
        if (continuation.Strength>0) w=continuation;
        if (_desktopHit.HasValue && (_desktopFresh || previous.Visual))
        {
            var hit=_desktopHit.Value;
            _desktopSample=new DesktopAttention.Sample {
                Position=new Vector2(hit.Pixel.x/Screen.width,hit.Pixel.y/Screen.height),
                Change=hit.Strength, Fresh=_desktopFresh, Visible=true, Visual=true,
                Continuation=!_desktopFresh && previous.Visual
            };
        }
        else if (windows && w.Strength>0 && !w.Gone && (!flow || (!w.Appeared && (w.DX!=0 || w.DY!=0))))
        {
            _desktopSample=new DesktopAttention.Sample {
                Position=new Vector2(w.X,w.Y), Size=new Vector2(w.Width,w.Height),
                Change=w.Strength, Fresh=true, Visible=true, Continuation=continuation.Strength>0
            };
        }
        else if (windows && previous.Track>0 && !previous.Visual &&
            _m17Sense.ContainsWindow(previous.Position.x,previous.Position.y,previous.Size.x,previous.Size.y))
        {
            _desktopSample=previous;
            _desktopSample.Fresh=false;
            _desktopSample.Continuation=true;
        }
        _desktopFresh=false;
        return look.Track(ref _desktopSample,control,now);
    }

    ContextObservation CaptureDesktopContext(M18Input s, float yaw)
    {
        bool windowsAllowed = LifeReminder.CanObserveWindows && _m17Sense != null && _m17Sense.ObserveWindows;
        bool authorized = windowsAllowed && !_m17Sense.IsSuppressed && !_m17Sense.IsAway &&
            !s.Revoked && !s.Away && !s.Cancel && !s.Sense.Call && s.Desktop.Valid;
        bool workspaceBusy = _workspace != null &&
            (_workspace.State == R32Workspace.ExitState.Moving || _workspace.State == R32Workspace.ExitState.Settling);
        bool expressReady = authorized && s.Free && s.Stable && !s.Walking &&
            !_life.Responding && !_life.Pending && !_life.Active && !_lifeWing.Flying &&
            !_repose.Active && !_vigil.Active && !_m17Drive.Walking && !_m17Drive.HasSuspendedTravel &&
            !_m17Drive.Engaged && _m17Drive.Command == null && !M17Walking && !ViewingDesktop &&
            !workspaceBusy && (s.Sense.Flow || s.Sense.Strength <= .02f);
        bool visAuth = ScreenRegionAuthorized && !_pixelCapturePaused;
        bool visualFresh = visAuth && _desktopSample.Visual && _desktopSample.Fresh;
        float noseBearing = 0f, headXFrac = s.ActorX;
        var hbLook = _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Head) : null;
        if (hbLook != null && _overlayCamera != null)
        {
            headXFrac = M0AnchorScreenPoint(hbLook.position).x / Mathf.Max(1, Screen.width);
            var elB = _animator.GetBoneTransform(HumanBodyBones.LeftEye);
            var erB = _animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (elB != null && erB != null)
            {
                Vector3 n = Vector3.Cross(hbLook.up, elB.position - erB.position).normalized;
                var camT = _overlayCamera.transform;
                noseBearing = Mathf.Atan2(Vector3.Dot(n, camT.right), Vector3.Dot(n, -camT.forward)) * Mathf.Rad2Deg;
            }
        }
        return ContextObservation.Capture(s, _contextWorkspaceSample, _m17Sense != null ? _m17Sense.Window : default,
            yaw, authorized, expressReady, visualFresh, _desktopSample.Position,
            _desktopSample.Change, visAuth, noseBearing, headXFrac);
    }

    void ObserveDesktop(ref M18Plan p, M18Input s, bool available, float yaw, double now, long grantedTrack = 0)
    {
        var look=_desktopLook;
        if (look==null || LifeReview.Threshold) return;
        if (_r37Attention is IContextAttention37 contextPolicy)
        {
            // R47 evaluated this context already. Only its elected watch
            // ticket may commit that same candidate, never a second offer.
            bool offered = _actor47 != null && contextPolicy is IActivityAttention47 activity
                ? activity.Commit47(ref p, _actor47.Last.Target, now)
                : contextPolicy.OfferContext(ref p, CaptureDesktopContext(s,yaw));
            if (offered)
            {
                FxRuntime.Report("context-look","offered");
                return;
            }
            // Single visual decision for the REGION source only: context37 owns
            // region pixel hotspots via its bounded glimpse envelope, never falling
            // through to legacy visual continuation (which self-locks into observe).
            // Ambient radar (mutually exclusive with ScreenRegionAuthorized and never
            // consumed by context37) keeps its original non-Flow path untouched.
            if (s.Sense.Flow || (_desktopSample.Visual && !_desktopAmbient)) return;
        }
        if (_r37Attention != null && s.Sense.Flow)
        {
            bool geometry = R37CanObserve(s) && _desktopSample.Track > 0 && !_desktopSample.Visual &&
                _desktopSample.Track == s.Desktop.View.VisualId;
            bool freeToLook = !_life.Responding && !_life.Pending && !_life.Active && !_lifeWing.Flying &&
                !_repose.Active && !_m17Drive.Walking && !_m17Drive.HasSuspendedTravel &&
                !_m17Drive.Engaged && !M17Walking;
            // A missing track is ordinary loss of salience, not a new budget.
            bool safe = R37CanObserve(s) && !_lifeQuiet && _observer==null && !DialogueActive &&
                !_screenAttention.Observing && !_screenAttention.Busy &&
                !(_expressionController?.IsSpeaking ?? false);
            if (_r37Attention.Offer(ref p,s,safe,geometry && freeToLook))
                FxRuntime.Report("shared-look","offered");
            return;
        }
        if (!available) return;
        bool free=!_life.Pending && !_life.Active && !_lifeWing.Flying && !_repose.Active && !_vigil.Active &&
            !_m17Drive.Walking && !_m17Drive.HasSuspendedTravel && (p.Reach<=0 || p.Carrying) &&
            (p.Desktop || p.Look==M18Focus.None || p.Motive=="notice-sleeve") && p.Step==0;
        var next=_desktopSample;
        if (grantedTrack>0 && grantedTrack==next.Track)
        {
            p.Desktop=true;
            p.X=next.Position.x;
            p.Y=next.Position.y;
        }
        bool requested = p.Desktop && (p.Motive=="watch" || _inquiry.TrackedThisSample(now));
        // Tracking is evidence, not a command. A new rectangle still needs
        // a winning inquiry or policy bid before it can turn the body.
        if (next.Track==0 || (!next.Visual && !requested &&
            !(next.Continuation && (look.OwnsTurn || !next.Fresh && look.HasPoint))))
            next=default;
        else if (!next.Fresh && requested && !look.HasPoint) next.Fresh=true;
        look.Tick(next,s,yaw,_modelHeightMeters,DesktopDepth,true,free,
            _m17.Settled && !M17Walking,now);
        _lifeFocus=Mathf.Max(_lifeFocus,look.Focus);
        _lifeEase=Mathf.Max(_lifeEase,look.Relief);
        if (!look.OwnsTurn || !look.Engaged || !free) _repose.ReleaseGather();
        if (!ViewingDesktop)
        {
            if (p.Desktop && p.Motive!="anticipate" && !look.Visual)
            {
                p.Desktop=false;
                p.Look=M18Focus.None;
            }
            return;
        }
        p.HoldTravel=true;
        p.Turn=0;
        if (!free) return;
        if (look.Engaged)
        {
            p.Look=M18Focus.Horizon;
            if (!p.Desktop) p.Motive="observe";
            p.Desktop=true;
            p.X=look.AimPoint.x;
            p.Y=look.AimPoint.y;
            p.FollowWithHead=look.FollowHead;
            _repose.Gather(ref p,s,look,yaw,_m17.Settled,now);
        }
        else if (p.Desktop)
        {
            p.Look=M18Focus.None;
            p.Desktop=false;
        }
    }
}
#endif
