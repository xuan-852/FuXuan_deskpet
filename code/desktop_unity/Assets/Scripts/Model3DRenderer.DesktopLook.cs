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

    void ClearDesktopLook()
    {
        if (_m18Plan.Desktop)
        {
            _m18Plan.Look=M18Focus.None;
            _m18Plan.Desktop=false;
            ResetM22Attention();
        }
        _desktopLook?.Clear();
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
            _desktopAmbient=ambient;
        }
        return true;
    }

    void ObserveDesktop(ref M18Plan p, M18Input s, bool available, float yaw, double now)
    {
        var look=_desktopLook;
        if (look==null) return;
        // The room projects a visible patch onto its own stage. There must not
        // also be a second, rear-facing claimant for the same rectangle.
        if (LifeReview.Threshold) return;
        bool windows=LifeReminder.CanObserveWindows && _m17Sense.ObserveWindows;
        bool visual=_desktopAmbient ? _ambientOptIn : ScreenRegionAuthorized;
        if (!available || _lifeQuiet || _observer!=null || _life.Responding ||
            _screenAttention.Observing || _screenAttention.Busy || DialogueActive ||
            (_expressionController?.IsSpeaking ?? false) || s.Cancel || s.Away || s.Revoked ||
            s.Sense.Flow || s.Sense.Call || !s.Free)
        {
            ClearDesktopLook();
            return;
        }
        if (look.Visual ? !visual : !windows) look.Clear();
        if (!visual || _desktopHit?.ExpiresAt<=now) _desktopHit=null;
        bool free=!_life.Pending && !_life.Active && !_lifeWing.Flying && !_repose.Active && !_vigil.Active &&
            !_m17Drive.Walking && !_m17Drive.HasSuspendedTravel && (p.Reach<=0 || p.Carrying) &&
            (p.Desktop || p.Look==M18Focus.None || p.Motive=="notice-sleeve") && p.Step==0;
        var next=default(DesktopAttention.Sample);
        var w=_m17Sense.Window;
        var continuation=windows && look.HasPoint && !look.Visual && look.OwnsTurn ?
            _m17Sense.ContinueWindow(look.Point.x,look.Point.y,look.Size.x,look.Size.y) : default;
        if (continuation.Strength>0) w=continuation;
        if (_desktopHit.HasValue && (_desktopFresh || look.Visual))
        {
            var hit=_desktopHit.Value;
            next=new DesktopAttention.Sample {
                Position=new Vector2(hit.Pixel.x/Screen.width,hit.Pixel.y/Screen.height),
                Change=hit.Strength, Fresh=_desktopFresh, Visible=true, Visual=true
            };
        }
        else if (windows && w.Strength>0 && !w.Gone &&
            (continuation.Strength>0 || p.Desktop && _inquiry.TrackedThisSample(now)))
        {
            next=new DesktopAttention.Sample {
                Position=new Vector2(w.X,w.Y), Size=new Vector2(w.Width,w.Height),
                Change=w.Strength, Fresh=true, Visible=true
            };
        }
        else if (windows && look.HasPoint && !look.Visual)
            next.Visible=_m17Sense.ContainsWindow(look.Point.x,look.Point.y,look.Size.x,look.Size.y);
        _desktopFresh=false;
        look.Tick(next,s,yaw,_modelHeightMeters,DesktopDepth,windows || visual,free,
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
