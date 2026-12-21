#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    AstralView _lifeScene;
    readonly LifeWing _lifeWing = new LifeWing();
    int _lifeStage;
    int _lifeSide;
    bool _lifeHigh;
    float _lifeResting;
    LifeWing.Mount _lifeMount;

    void BeginLifeScene()
    {
        _lifeScene = new AstralView();
        _lifeStage = StageCenter;
        _lifeResting = 0;
        _lifeWing.Clear();
        _lifeScene.Hide();
    }

    void ReleaseFold()
    {
        if (!_lifeLit || _lifeLight < .60f || _astralView == null || _lifeSide==0 ||
            LifeReminder.PanelOpen || LifeReminder.Due) return;
        Vector3 head = _animator.GetBoneTransform(H.Head).position - isolatedWorldOrigin;
        Vector3 birth = _m18StarWorld - isolatedWorldOrigin;
        // Always unfold on the open side of the actual working hand.
        int side = Mathf.Abs(birth.x-head.x) > .057f ? (birth.x > head.x ? 1 : -1) : _lifeSide;
        if (_lifeWing.Release(birth, head, side, _lifeHigh)) _lifeMount = default;
    }

    void PresentLifeScene()
    {
        if (!_lifeEnabled || _lifeScene == null || !_lifeScene.Ready) return;
        var ppm = FuXuan3DDefaults.BasePixelHeight * modelScale / _modelHeightMeters;
        Vector3 At(H bone) => _animator.GetBoneTransform(bone).position - isolatedWorldOrigin;
        var footL = At(H.LeftFoot);
        var footR = At(H.RightFoot);
        float step = Time.unscaledDeltaTime;
        float shift = (_lifeStage - StageCenter) / ppm;
        _lifeStage = StageCenter;
        var head = At(H.Head);
        var hand = At(_lifeWing.Side > 0 ? H.LeftHand : H.RightHand);
        float room = (_lifeWing.Side > 0 ? _overlayDrawRect.xMax-StageCenter :
            StageCenter-_overlayDrawRect.xMin) / ppm;
        bool interrupted = _lifeQuiet || LifeReminder.HideLight || _m18Flow || _m18Cancel || _m17Call || M17Walking ||
            _m18Plan.Focus == M18Focus.Cue || DailyUserActive || ScreenOwnsPose;
        var fingers = _lifeWing.Receiving
            ? M21Hand.Read(_animator,isolatedWorldOrigin,hand,_lifeWing.Side>0) : default;
        Vector3? clasp = null;
        float roll = 0, visibility = 1;
        if (_lifeWing.Flying || _lifeWing.Pinned)
        {
            Quaternion skull = _animator.GetBoneTransform(H.Head).rotation;
            if (!_lifeMount.Bound)
            {
                Transform l = _animator.GetBoneTransform(H.LeftEye), r = _animator.GetBoneTransform(H.RightEye);
                if (l && r) _lifeMount.Bind(l.position-isolatedWorldOrigin,r.position-isolatedWorldOrigin,
                    head,skull,_lifeWing.Side);
            }
            if (_lifeMount.Bound)
                clasp = _lifeMount.Project(head,skull,_lifeWing.Side,out roll,out visibility);
        }
        _lifeWing.Advance(step,head,hand,shift,room,interrupted,fingers,clasp,roll,
            LifeReminder.HideLight || _lifeLit && _lifeLight>.5f && _life.Active);
        _lifeResting = Mathf.MoveTowards(_lifeResting, M17Walking ? .5f : 1, Mathf.Min(.10f,step)*3);
        _lifeScene.Scene(isolatedWorldOrigin,footL,footR,_lifeResting,_lifeWing,visibility);
    }

    void HideLifeScene()
    {
        _lifeScene?.Hide();
        _lifeWing.Clear();
        _lifeResting = 0;
        _lifeStage = StageCenter;
    }

    bool LifeSceneryAt(Vector2 point)
    {
        if (!_lifeEnabled || _lifeScene==null || !_overlayCamera || !_overlayDrawRect.Contains(point)) return false;
        var r = _overlayDrawRect;
        var v = new Vector3((point.x-r.x)/r.width,1-(point.y-r.y)/r.height,0);
        return _lifeScene.Covers(_overlayCamera.ViewportPointToRay(v));
    }
}

internal sealed partial class AstralView
{
    void SoftShadow(Vector3 p, float rx, float ry, float weight)
    {
        Color32 umbra = Fade(new Color32(30,13,49,157),weight);
        int c = Point(p,umbra);
        for (int i=0; i<=24; ++i)
        {
            float a = i*Tau/24;
            var v = new Vector3(rx*Mathf.Cos(a),ry*Mathf.Sin(a),0);
            int n = Point(p+v*.54f,Fade(umbra,.51f));
            Point(p+v,Fade(umbra,0));
            if (i == 0) continue;
            Face(c,n-2,n);
            Face(n-2,n-1,n);
            Face(n-1,n,n+1);
        }
    }

    void Fold(Vector3 centre, LifeWing wing, float visibility)
    {
        float weight = wing.Opacity * Mathf.Lerp(1,visibility,wing.Fold);
        if (weight <= .008f) return;
        float size = Mathf.Lerp(1,.446f,wing.Fold);
        float length = .095f * Mathf.Lerp(.57f,1,weight) * size;
        float bank = wing.Bank;
        Vector3 lateral = new Vector3(Mathf.Cos(bank),Mathf.Sin(bank),0);
        Vector3 vertical = new Vector3(-lateral.y,lateral.x,0);
        Vector3 spine = vertical*length;
        Color32 rose = Fade(new Color32(253,121,185,250),weight);
        Color32 dusk = Fade(new Color32(104,43,158,252),weight);
        Color32 ivory = Fade(Cream,weight);
        Color32 gilt = Fade(Gold,weight);
        Halo(centre, length * 1.33f,Fade(Pink,weight*.40f*(1-wing.Fold)));
        Halo(centre, length * .74f,Fade(Cream,weight*.30f));
        // Mirrored paper facets hinged along one spine. The folded wing has
        // its own depth, while the hems remain readable on the desktop.
        for (int side=-1; side<=1; side+=2)
        {
            float theta = wing.Wing;
            Vector3 ray = length * (lateral*(side*Mathf.Cos(theta)) + Vector3.back * Mathf.Sin(theta));
            Vector3 a=centre+spine*.14f;
            Vector3 b=centre+ray*.40f+spine*.57f;
            Vector3 c=centre+ray*1.12f+spine*.76f;
            Vector3 d=centre+ray*.88f+spine*.04f;
            Vector3 e=centre+ray*.43f-spine*.045f;
            Vector3 f=centre+ray*.76f-spine*.31f;
            Vector3 g=centre+ray*.47f-spine*.73f;
            Vector3 h=centre-spine*.17f;
            Vector3 fold=centre+ray*.53f+spine*.26f+Vector3.back*.013f;
            int i=Point(a,ivory);
            Point(b,gilt); Point(c,ivory); Point(d,rose); Point(e,dusk);
            Point(f,rose); Point(g,gilt); Point(h,dusk); Point(fold,rose);
            Face(i,i+1,i+8); Face(i+1,i+2,i+8); Face(i+2,i+3,i+8);
            Face(i+3,i+4,i+8); Face(i+4,i+7,i+8); Face(i+7,i,i+8);
            Face(i+4,i+5,i+6); Face(i+4,i+6,i+7);
            Ribbon(a,b,.005f,ivory,gilt); Ribbon(b,c,.0054f,gilt,ivory);
            Ribbon(c,d,.005f,ivory,rose); Ribbon(d,e,.005f,gilt,ivory);
            Ribbon(e,g,.0049f,ivory,rose); Ribbon(g,h,.0054f,gilt,rose);
            Ribbon(h,c,.0048f,gilt,ivory);
            Ribbon(h,g-ray*.14f-spine*.18f,.0057f,ivory,Fade(Pink,.08f*weight));
            Ribbon(a,centre+spine*.56f+ray*.19f,.0043f,gilt,ivory);
            Star(centre+ray*.72f+spine*.34f+Vector3.back*.01f,length*.128f,.78f,bank,gilt,ivory,.33f);
        }
        Ribbon(centre-spine*.44f,centre+spine*.33f,.011f,rose,gilt);
        Satellite(centre,.017f*size,Gold,weight);
    }

    public void Scene(Vector3 origin, Vector3 left, Vector3 right, float grounded, LifeWing wing, float visibility)
    {
        Begin(origin);
        // Ellipses use the projected support plane, never the swinging leg
        // as the floor. The higher ankle loses its penumbra as the foot lifts.
        Vector3 At(Vector3 p) => new Vector3(p.x,.008f,.18f);
        float low = Mathf.Min(left.y,right.y);
        SoftShadow(.5f*(At(left)+At(right)),.28f,.033f,grounded*.55f);
        SoftShadow(At(left),.097f,.022f,grounded*Mathf.InverseLerp(.094f,0,left.y-low));
        SoftShadow(At(right),.097f,.022f,grounded*Mathf.InverseLerp(.094f,0,right.y-low));
        if (wing.Flying || wing.Pinned)
        {
            for(int i=1; i<wing.SamplesUsed; ++i)
            {
                float k=1-i/19f;
                float light = k*k*wing.Opacity*(1-wing.Fold);
                Vector3 a = wing.Trace(i-1), b = wing.Trace(i);
                if ((a-b).sqrMagnitude<.000015f) continue;
                Ribbon(a,b,.008f*k,Fade(Pink,light),Fade(Gold,light*.65f));
                if (i%4==1)
                    Satellite(b+Vector3.down*(.042f*(1-k)),.012f*k+.003f,Pink,light);
            }
            Fold(wing.Point,wing,visibility);
        }
        mesh.Clear();
        mesh.SetVertices(points);
        mesh.SetColors(colours);
        mesh.SetTriangles(indices,0,true);
    }
}
#endif
