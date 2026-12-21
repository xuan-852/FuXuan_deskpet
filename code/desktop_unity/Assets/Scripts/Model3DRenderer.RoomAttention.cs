#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    long _roomCallEpoch=-1;
    float _listeningBearing;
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
        float effort=Mathf.Max(mind.Investment,_life.Focus);
        float load=Mathf.InverseLerp(.13f,.65f,Mathf.Max(_m18Left,_m18Right));
        mind.Interrupt(yaw,load,effort);
        _listeningBearing=mind.Carry.Yaw;
        _m17.Listen(_roomCallEpoch,_listeningBearing);
        _life.Call(effort>.22f,_m18Left,_m18Right,StageCenter<Screen.width*.5f ? 1:-1,effort);
        CancelM18();
        _motion.SetGaze(new Vector2(Mathf.Clamp(-yaw/25,-1,1),0),true);
        Debug.Log($"[Room] call t={_court.Clock:F2} focus={mind.Target} effort={effort:F2} yaw={yaw:F1} kept={mind.Carry.Yaw:F1}");
        return true;
    }

    void LookInRoom(ref M18Plan p, M18Input s, bool available, double now, float yaw,
        out float? facing,out float approach)
    {
        facing=null;
        approach=0;
        var mind=_court?.Mind;
        if (mind==null) return;
        if (!_court.Study || s.Revoked || s.Away || _motion.HasPhysicalControl || _pet.isDragging)
        {
            mind.Clear();
            return;
        }
        bool attend=available && !_lifeQuiet && !_life.Responding && !_screenAttention.Busy &&
            !s.Sense.Call && !s.Sense.Flow && s.Sense.Strength<=.02f && !ViewingDesktop &&
            p.Look!=M18Focus.Viewer;
        mind.Begin(.25f,attend,s.Drives.Curiosity);
        if (!attend || !(s.Height>0)) return;
        Vector2 actor=new Vector2(s.ActorX*Screen.width,s.ActorY*Screen.height);
        float height=s.Height*Screen.height;
        var set=_court.Set;
        if (mind.Target<0)
        {
            if (M17Walking || _life.Active || _vigil.Active || _lifeWing.Flying || _repose.Active ||
                p.Reach>0 || p.Step!=0 || _inquiry.Handling) return;
            bool motion=set.Motion(out var moving,out float weight);
            for (int i=0;i<set.Count;i++)
            {
                var point=set.Anchor(i);
                float range=Vector2.Distance(_court.World(point),actor)/height;
                mind.Bid(i,point,range,motion && (moving-point).sqrMagnitude<.0025f ? weight:0);
            }
            if (mind.Choose()) Debug.Log($"[Room] bid t={_court.Clock:F2} id={mind.Target}");
        }
        if (mind.Target<0) return;
        var control=_screenAttention.CurrentControl;
        bool fresh=!mind.Observed;
        float prior=mind.Expected;
        if (mind.Observe(now,control.Epoch,set))
        {
            if (fresh || Mathf.Abs(prior-mind.Expected)>.1f)
                Debug.Log($"[Room] saw t={_court.Clock:F2} id={mind.Target} prior={prior:F2} now={mind.Expected:F2} delta={mind.Difference:F2} yaw={yaw:F1}");
        }
        Vector2 at=_court.World(mind.Point);
        Vector2 offset=(at-actor)/height;
        float bearing=Mathf.Atan2(-offset.x,.65f)*Mathf.Rad2Deg;
        float gap=Mathf.Abs(Mathf.DeltaAngle(yaw,bearing));
        // Express a ray of interest. The active motion provider alone owns
        // the turn, wrist path, fingers and whether support permits a reach.
        // The same attention budget lets a recent interlocutor compete
        // with the current object. Disagreement alone has no social target.
        float social=mind.SocialBid*(1+s.Drives.SocialDrive);
        bool share=mind.PreferCompany(s.Drives.SocialDrive);
        facing=share ? Mathf.Clamp(yaw*.36f,-20,20) : Mathf.Clamp(bearing*.91f,-72,72);
        float distance=Mathf.Abs(offset.x);
        if (!share && mind.Observed && distance>1.12f && mind.Investment>.54f &&
            mind.Reconsider<.35f && !LifeReminder.StayNearby)
            approach=Mathf.Sign(offset.x)*(distance-.78f);
        if (share) _lifeSocial=Mathf.Max(_lifeSocial,Mathf.Clamp01(social));
        float intensity=mind.Interest*Mathf.InverseLerp(1.45f,.46f,offset.magnitude);
        float doubt=Mathf.Max(Mathf.Abs(mind.Difference),mind.Carry.Surprise);
        // A cue strongly contradicted by the new evidence no longer buys
        // an outward reach. The same uncertainty contributes to self-support.
        float reserve=Mathf.Clamp01((doubt+.48f*mind.Reconsider)*mind.Investment);
        float reach=(.42f+.56f*intensity)*(1-.72f*doubt);
        int side=offset.x>0 ? 1:-1;
        bool offer=!share && mind.Observed && gap<32 && intensity>.08f && !M17Walking;
        bool gather=!offer && reserve>.26f && s.Stable && !M17Walking;
        p=new M18Plan {
            Look=share ? M18Focus.Viewer : M18Focus.Horizon, X=at.x/Screen.width, Y=at.y/Screen.height,
            HoldTravel=true, FollowWithHead=true, Motive=share ? "consult" : "inspect", Result="none",
            Focus=offer ? M18Focus.Cue : gather ? M18Focus.Hand : M18Focus.None,
            Side=offer ? side : gather ? -side : 0,
            Reach=offer ? reach : gather ? .34f+.43f*reserve : 0,
            Lift=gather ? .58f*reserve : Mathf.Clamp(.24f-offset.y*1.7f,-.75f,.83f),
            Spread=gather ? -.64f*reserve : side*Mathf.Clamp((yaw-bearing)/65,-.7f,.7f),
            Depth=gather ? .15f : .28f+.62f*intensity, Incline=.55f*intensity,
            Bend=Mathf.Clamp01(.16f+.61f*doubt+.33f*reserve),
            Surprise=mind.Difference
        };
        _lifeFocus=Mathf.Max(_lifeFocus,mind.Investment);
        _m18Alert=Mathf.Max(_m18Alert,doubt);
        _m18Concern=Mathf.Max(_m18Concern,mind.Reconsider*.68f);
    }
}
#endif
