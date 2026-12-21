#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using UnityEngine;
using H=UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    FieldSense _room;
    FieldMind _observer;
    FieldSample _field;
    AstralView _mote;
    int _activeField, _fieldSeed;
    Vector2 _origin, _fieldPoint;
    bool _anchored;

    void OpenField(string root,int seed)
    {
        _fieldSeed=seed;
        SyncDailyField();
    }

    // A new scene always starts without the observations of the previous one.
    void SyncDailyField()
    {
        int requested = LifeReminder.HideLight ? 0 : DailyMotion.Field;
        if (!_lifeEnabled || requested == _activeField) return;
        CloseField();
        if (DataPathConfig.IsTestMode) Debug.Log("[DailyMotion] entered field " + requested);
        if (requested == 0) return;
        _activeField = requested;
        _room = new FieldSense(requested, _fieldSeed);
        _observer = new FieldMind();
        _mote = new AstralView();
    }

    void CloseField()
    {
        _activeField=0;
        _field=default;
        _observer=null;
        _room=null;
        _mote?.Dispose();
        _mote=null;
        _anchored=false;
    }

    void AdvanceField()
    {
        if (_room==null || !_overlayCamera) return;
        var chest=_animator.GetBoneTransform(H.Chest) ?? _animator.GetBoneTransform(H.Spine);
        float h=FuXuan3DDefaults.BasePixelHeight*modelScale;
        if (!chest || h<1 || _overlayDrawRect.width<1 || _overlayDrawRect.height<1) return;
        Vector2 actor=M0AnchorScreenPoint(chest.position);
        if (!_anchored) { _origin=actor; _anchored=true; }
        Vector2 Project(H bone)
        {
            var pt=M0AnchorScreenPoint(_animator.GetBoneTransform(bone).position);
            return new Vector2(pt.x-_origin.x,_origin.y-pt.y)/h;
        }
        _field.Left=Project(H.LeftHand);
        _field.Right=Project(H.RightHand);
        float dt=Mathf.Clamp(Time.unscaledDeltaTime,0,.10f);
        _field.Point=_room.Step(dt,_field.Left,_field.Right);
        Vector3 f=_field.Point;
        _fieldPoint=_origin+h*new Vector2(f.x,-f.y);
        _field.Relative=new Vector2(_fieldPoint.x-actor.x,actor.y-_fieldPoint.y)/h;
        _field.FreeLeft=(_overlayDrawRect.xMax-actor.x)/h;
        _field.FreeRight=(actor.x-_overlayDrawRect.xMin)/h;
        var r=_overlayDrawRect;
        if (!r.Contains(_fieldPoint) || LifeReminder.HideLight) { _mote.Hide(); return; }
        float depth=_overlayCamera.WorldToViewportPoint(chest.position).z-.21f;
        Vector3 point=_overlayCamera.ViewportToWorldPoint(new Vector3((_fieldPoint.x-r.x)/r.width,
            1-(_fieldPoint.y-r.y)/r.height,depth));
        _mote.FieldMote(point,f.z,dt);
    }

    // Place the sandbox on the existing control path. Input leases, focus,
    // reminders and a privacy veto remain authoritative even in the study.
    void AttendField(ref M18Plan p,M18Input s,bool available,double now)
    {
        var q=_observer;
        _field.Reserve=_m18.AvailableEffort;
        bool free=available && _anchored && !_lifeQuiet && !_life.Responding &&
            !_screenAttention.Observing && !_screenAttention.Busy && _overlayDrawRect.Contains(_fieldPoint)
            && _mote.Ready && !LifeReminder.HideLight;
        if (free)
        {
            p.HoldTravel=true;
            if (p.Motive=="cancelled" && s.Sense.Strength<=.02f) p.Motive="pause";
        }
        q.Tick(ref p,s,_field,now,free);
        if (q.Engaged)
        {
            p.X=_fieldPoint.x/Screen.width;
            p.Y=_fieldPoint.y/Screen.height;
        }
        _lifeFocus=Mathf.Max(_lifeFocus,q.Focus);
        _lifeEase=Mathf.Max(_lifeEase,q.Ease);
    }
}
#endif
