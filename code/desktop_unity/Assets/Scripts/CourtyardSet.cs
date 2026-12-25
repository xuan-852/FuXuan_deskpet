#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>A miniature moonlit study. One immutable mesh in set coordinates.
/// The off-axis frustum places the stage origin on the shared foot line.</summary>
public sealed class CourtyardSet : IDisposable, FuXuanPet.Core.M4.IStudySurface
{
    internal const float LedgeFrontEdgeX = 1.35f;
    internal const float LedgeDepth = 1.50f;
    internal const float LedgeHalfZ = 1.15f;
    internal const float DefaultLedgeHeight = 1.08f;
    internal bool ShowLedge { get; private set; }
    internal float LedgeHeight { get; private set; } = DefaultLedgeHeight;
    Mesh _ledge;
    readonly Mesh _stage, _light, _pool, _aura;
    readonly Part _desk, _scroll, _lantern, _stand, _roof, _letter;
    readonly Material _paint;
    static readonly Vector3 Eye = new Vector3(0,4.35f,18);
    static readonly Vector3 Flame = new Vector3(-7.25f,2.21f,-1.20f);
    readonly Matrix4x4 _lens = Matrix4x4.Ortho(0,16,0,9,.1f,40);
    static readonly int Air = Shader.PropertyToID("_Air");
    static readonly int Lantern = Shader.PropertyToID("_Lantern");
    float _deskTime = -100, _lampTime = -100, _postTime = -100;

    // Keep a CPU copy of interactive faces only. Hits and rendered geometry
    // share identical transforms even while the lid and lamp are moving.
    sealed class Part
    {
        public readonly Mesh Model;
        public Matrix4x4 Pose = Matrix4x4.identity;
        readonly Vector3[] _vertices;
        readonly int[] _indices;
        readonly Bounds _bounds;
        public readonly Vector2[] Figure;
        public Part(Mesh mesh,Vector2[] figure=null)
        {
            Figure=figure;
            Model = mesh;
            _vertices = mesh.vertices;
            _indices = mesh.triangles;
            _bounds = mesh.bounds;
            mesh.UploadMeshData(true);
        }
        public bool Hit(Vector3 direction,ref float nearest)
        {
            Matrix4x4 inv = Pose.inverse;
            Vector3 o = inv.MultiplyPoint3x4(Eye), d = inv.MultiplyVector(direction);
            if (!_bounds.IntersectRay(new Ray(o,d))) return false;
            bool found = false;
            for (int t=0;t<_indices.Length;t+=3)
            {
                Vector3 a = _vertices[_indices[t]];
                Vector3 e = _vertices[_indices[t+1]]-a;
                Vector3 f = _vertices[_indices[t+2]]-a;
                Vector3 p = Vector3.Cross(d,f);
                float det = Vector3.Dot(e,p);
                if (Mathf.Abs(det)<1e-8f) continue;
                Vector3 s = o-a;
                float u = Vector3.Dot(s,p)/det;
                if (u<0 || u>1) continue;
                Vector3 q = Vector3.Cross(s,e);
                float v = Vector3.Dot(d,q)/det;
                if (v<0 || u+v>1) continue;
                float distance = Vector3.Dot(f,q)/det;
                if (distance<=0 || distance>=nearest) continue;
                found = true;
                nearest = distance;
            }
            return found;
        }
    }

    // The single study keeps physical settings until the next interaction.
    // Classic comparison mode retains R32's momentary prop tests.
    internal bool Persistent;
    bool _dim, _raised, _opened;
    float _lit = 1, _rise, _ajar, _fromLit = 1, _fromRise, _fromAjar;

    public CourtyardSet()
    {
        Shader source = Resources.Load<Shader>("M4/CourtyardSet");
        if (!source || !source.isSupported) throw new InvalidOperationException("Missing courtyard set");
        _paint = new Material(source) { hideFlags = HideFlags.HideAndDontSave };
        var b = new Builder();
        b.Pavilion();
        _stage = b.Finish("Moon pavilion");
        b.WritingDesk();
        _desk = new Part(b.Finish("Desk and brush pot",true));
        Vector2[] chart=null;
        if (LifeReview.Balance && DataPathConfig.IsTestMode)
        {
            string data=Environment.GetEnvironmentVariable("FX_SHARED_INK");
            if (!string.IsNullOrEmpty(data))
            {
                chart=DecodeInk(data);
                if (chart==null) throw new ArgumentException("Invalid shared ink");
                Debug.Log($"[SharedInk] scroll vertices={chart.Length}");
            }
        }
        b.Scroll(chart);
        _scroll = new Part(b.Finish("Open scroll",true),b.Figure);
        b.StandingLamp();
        _lantern = new Part(b.Finish("Lantern",true));
        b.LetterStand();
        _stand = new Part(b.Finish("Letter stand",true));
        b.LetterLid();
        _roof = new Part(b.Finish("Hinged lid",true));
        string second=LifeReview.Balance && DataPathConfig.IsTestMode
            ? Environment.GetEnvironmentVariable("FX_OTHER_INK") : null;
        b.Letter(DecodeInk(second));
        _letter = new Part(b.Finish("Sealed letter",true),b.Figure);
        _toPost=Matrix4x4.TRS(_letter.Model.bounds.center, Quaternion.Euler(90,0,0), Vector3.one*.68f)
            *Matrix4x4.Translate(-_scroll.Model.bounds.center);
        _toDesk=_toPost.inverse;
        b.Halos();
        _light = b.Finish("Paper lantern glow");
        b.Pools();
        _pool = b.Finish("Reflected light");
        b.Aura();
        _aura = b.Finish("Lift shimmer");
    }

    static Matrix4x4 Tilt(Vector3 hinge,Vector3 axis,float angle)
    {
        return Matrix4x4.Translate(hinge) * Matrix4x4.Rotate(Quaternion.AngleAxis(angle,axis)) *
               Matrix4x4.Translate(-hinge);
    }

    static float Pulse(float age,float up,float hold,float total)
    {
        return Mathf.SmoothStep(0,1,age/up)*(1-Mathf.SmoothStep(0,1,(age-hold)/(total-hold)));
    }

    void Articulate(float now,bool withLift=true)
    {
        float t = Mathf.Max(0,now-_lampTime);
        _lantern.Pose = Tilt(new Vector3(-7.25f,1.52f,-1.20f),Vector3.forward,
            -6*Mathf.Sin(9*t)*Mathf.Exp(-2.85f*t));
        float lift = Pulse(now-_deskTime,.32f,.48f,1.08f);
        if (Persistent)
        {
            _lit = Mathf.SmoothStep(_fromLit,_dim ? .075f : 1f,t/.38f);
            _rise = Mathf.SmoothStep(_fromRise,_raised ? 1 : 0,(now-_deskTime)/.46f);
            _ajar = Mathf.SmoothStep(_fromAjar,_opened ? 1 : 0,(now-_postTime)/.65f);
        }
        _scroll.Pose = Persistent
            ? Tilt(new Vector3(-6.18f,1.52f,-.49f),Vector3.right,55*_rise)
            : Tilt(new Vector3(-6.83f,1.526f,-.84f),Vector3.forward,9*lift);
        float open = Pulse(now-_postTime,.36f,1.66f,2.08f);
        if (Persistent) open = _ajar;
        _roof.Pose = Tilt(new Vector3(6.41f,2.46f,-2.35f),Vector3.right,-46*open);
        float letter = Pulse(now-_postTime-.30f,.46f,.88f,1.34f);
        if (Persistent) letter = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.28f,1,_ajar));
        _letter.Pose = Matrix4x4.Translate(Vector3.up*(.63f*letter));
        if (!Persistent) return;
        if (_exchange)
        {
            var a=_scroll.Pose;
            var b=_letter.Pose;
            _scroll.Pose=b * _toPost;
            _letter.Pose=a * _toDesk;
        }
        if (withLift && Lift.Payload>=0) PositionCargo();
    }

    // The mount supplies a frame, not an activity. Either mesh fits either mount.
    readonly Matrix4x4 _toPost, _toDesk;
    bool _exchange;
    internal readonly FuXuanPet.Core.M4.StudyLift Lift = new FuXuanPet.Core.M4.StudyLift();
    int _deskSlot=1, _boxSlot=2;
    int _chosenSide;
    float _advanceAt;
    internal void ConfigureStudy(bool exchange,bool open)
    {
        Persistent=true;
        _opened=open;
        _ajar=_fromAjar=open ? 1 : 0;
        _exchange=exchange;
        _deskSlot=exchange ? 2 : 1;
        _boxSlot=exchange ? 1 : 2;
    }
    internal void ConfigureSeat(bool show, float height)
    {
        ShowLedge = show;
        LedgeHeight = Mathf.Clamp(height, 0.72f, 1.55f);
        Free(_ledge);
        _ledge = null;
        if (!show) return;
        var b = new Builder();
        b.RestLedge(LedgeFrontEdgeX, LedgeDepth, LedgeHalfZ, LedgeHeight);
        _ledge = b.Finish("Rest ledge");
    }
    Part Cargo(int slot) => slot==1 ? _scroll : _letter;
    internal Vector2[] Markings(int slot) => Portable(slot) && Visible(slot) ? Cargo(slot).Figure : null;
    Vector3 Normal(int slot) => slot==1 ? Vector3.up : Vector3.forward;
    internal bool Portable(int id) => id==_deskSlot || id==_boxSlot && _ajar>=.985f;
    // The two existing hinges expose the same operation in their own frames.
    // A tap takes precedence over autonomous force for this session.
    bool deskOwned, postOwned;
    internal bool FreeHinge(int id) => Persistent &&
        (id==_deskSlot ? !deskOwned && !_raised : id==Lid && !postOwned && !_opened);
    internal bool InMotion(int id) => Persistent &&
        (id==_deskSlot ? Mathf.Abs((_raised ? 1 : 0)-_rise) :
        id==Lid || id==_boxSlot ? Mathf.Abs((_opened ? 1 : 0)-_ajar) : 0)>.01f;

    void Pivot(int id,float now,bool user)
    {
        if (id==_deskSlot)
        {
            deskOwned|=user;
            _fromRise=_rise; _raised=!_raised; _deskTime=now;
        }
        else if (id==Lid)
        {
            postOwned|=user;
            _fromAjar=_ajar; _opened=!_opened; _postTime=now;
        }
    }

    internal void TiltFromHand(int id,float wrist,float now)
    {
        if (FreeHinge(id) && Visible(id) && !InMotion(id) && Lift.Payload<0 && wrist>=.36f)
            Pivot(id,now,false);
    }
    // A steeply foreshortened face offers less detail than an upright one.
    // Called only with a current gaze receipt. The observed slot does not
    // disclose its markings or lend its angle to another object.
    internal float FaceClarity(int id,float distance)
    {
        if (!Portable(id)) return 0;
        Part part=Cargo(id);
        Vector3 at=part.Pose.MultiplyPoint3x4(part.Model.bounds.center);
        float aspect=Vector3.Dot(part.Pose.MultiplyVector(Normal(id)).normalized,(Eye-at).normalized);
        float projected=part.Model.bounds.size.x*part.Pose.lossyScale.x*(18f/(18-at.z));
        float coverage=Mathf.InverseLerp(.26f,.68f,aspect)*Mathf.InverseLerp(.44f,.89f,projected);
        return coverage*(1-Mathf.InverseLerp(.69f,1.19f,distance));
    }
    internal void Ask(int id,int side,float force,float time)
    {
        if (Lift.Payload>=0 && Lift.Payload!=id) return;
        _requested=id;
        _chosenSide=side;
        Lift.Request(id,side,force,time);
    }
    internal void Advance(float t, Vector2 left,Vector2 right,Vector2 head,float leftArm,float rightArm,bool allowed)
    {
        float dt=t-_advanceAt;
        _advanceAt=t;
        if (!allowed) Lift.Release();
        int id=Lift.Payload>=0 ? Lift.Payload : _requested;
        if (id<0) return;
        // Reset to the physical socket pose before integrating (not last frame's lifted pose).
        Articulate(t,false);
        Part part=Cargo(id);
        Vector2 origin=Project(part.Pose.MultiplyPoint3x4(part.Model.bounds.center));
        int side=Lift.Payload>=0 ? Lift.Side : _chosenSide;
        Lift.Advance(t,dt,origin,side>0 ? left : right,head,side>0 ? leftArm : rightArm,
            allowed && Portable(id));
    }
    int _requested=-1;
    internal void Release()
    {
        Lift.Release();
        _requested=-1;
    }
    void PositionCargo()
    {
        int id=Lift.Payload;
        Part part=Cargo(id);
        Vector2 uv=Lift.Position;
        float a=Mathf.SmoothStep(0,1,Lift.Amount);
        Vector3 center=part.Model.bounds.center;
        var basePoint=part.Pose.MultiplyPoint3x4(center);
        float depth=Mathf.Lerp(basePoint.z,.68f,a);
        Vector3 point=Eye+new Vector3(16*uv.x-8,9*uv.y-5.826f,-18)*((18-depth)/18);
        var face=Quaternion.FromToRotation(Normal(id),Vector3.forward);
        var present=Quaternion.Euler(-11,-Lift.Side*(59+Lift.Turn),Lift.Roll)*face;
        float size=Mathf.Lerp(part.Pose.lossyScale.x,1.11f/part.Model.bounds.size.x,a);
        var rot=Quaternion.Slerp(part.Pose.rotation,present,a);
        part.Pose=Matrix4x4.TRS(point,rot,Vector3.one*size)*Matrix4x4.Translate(-center);
    }

    public string Touch(Vector2 uv,float now)
    {
        if (!(uv.x>=0 && uv.x<=1 && uv.y>=0 && uv.y<=1)) return null;
        Articulate(now);
        Vector3 direction = new Vector3(uv.x*16-8,uv.y*9-5.826f,-18).normalized;
        float near = float.PositiveInfinity;
        string result = null;
        if (_desk.Hit(direction,ref near) | Cargo(_deskSlot).Hit(direction,ref near)) result="desk";
        if (_stand.Hit(direction,ref near) | _roof.Hit(direction,ref near) |
            Cargo(_boxSlot).Hit(direction,ref near)) result="post";
        if (_lantern.Hit(direction,ref near)) result="lamp";
        if (Persistent)
        {
            if (result=="lamp") { _fromLit=_lit; _dim=!_dim; _lampTime=now; }
            if (result=="desk") Pivot(_deskSlot,now,true);
            if (result=="post") Pivot(Lid,now,true);
            return result;
        }
        // Repeated taps within one motion never snap a hinge back to rest.
        if (result=="lamp" && now-_lampTime>=1.8f) _lampTime=now;
        if (result=="desk" && now-_deskTime>=1.08f) _deskTime=now;
        if (result=="post" && now-_postTime>=2.20f) _postTime=now;
        return result;
    }

    // Track visible motion on mesh centres and the moving ends of hinges.
    // Samples come from the very same transforms and radiance used below.
    static readonly int Fire = Shader.PropertyToID("_Fire");
    float _sampleTime = -1, _weight;
    internal float LampLevel { get; private set; } = 1;
    internal Vector2 LightCenter => _lampImage.Center;
    Vector2 _target;
    Observation _lampImage, _scrollImage, _lidImage, _letterImage;

    struct Observation
    {
        public Vector2 Center, Edge;
        public float Light;
    }

    static Vector2 Project(Vector3 p)
    {
        Vector3 v = p-Eye;
        float k = -18f/v.z;
        return new Vector2((k*v.x+8f)/16f,(k*v.y+5.826f)/9f);
    }

    void Compare(Part part,Vector3 end,float radiance,float dt,ref Observation old,
                 bool visible = true)
    {
        Bounds b = part.Model.bounds;
        var next = new Observation
        {
            Center = Project(part.Pose.MultiplyPoint3x4(b.center)),
            Edge = Project(part.Pose.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents,end))),
            Light = radiance
        };
        if (visible && !(Lift.Payload>=0 && part==Cargo(Lift.Payload)) && dt>0 && dt<=.3f)
        {
            Vector2 delta = next.Edge-old.Edge;
            delta.x *= 16f/9;
            float velocity = delta.magnitude/dt;
            float flux = Mathf.Abs(next.Light-old.Light)/dt;
            // Ignore the lamp's slow carrier flicker and the final sub-pixel
            // tail of a settling object, regardless of the rendering cadence.
            float movement = Mathf.InverseLerp(.012f,.102f,velocity);
            float light = Mathf.InverseLerp(.63f,2.4f,flux);
            float strength = .91f*Mathf.Max(movement,light);
            if (strength>_weight)
            {
                _weight=strength;
                _target=next.Center;
            }
        }
        old=next;
    }

    void Observe(float time,float fire)
    {
        if (time==_sampleTime) return;
        float dt=time-_sampleTime;
        _weight=0;
        _target=default;
        Compare(_lantern,Vector3.up,fire,dt,ref _lampImage);
        Compare(Cargo(_deskSlot),Vector3.right,0,dt,ref _scrollImage);
        Compare(_roof,Vector3.forward,0,dt,ref _lidImage);
        var letter=Cargo(_boxSlot);
        Compare(letter,Vector3.up,0,dt,ref _letterImage,
            letter.Pose.MultiplyPoint3x4(letter.Model.bounds.center).y>2.46f);
        _sampleTime=time;
    }

    internal bool Motion(out Vector2 uv,out float weight)
    {
        uv=_target;
        weight=_weight;
        return weight>0;
    }

    // Positions and contrast come from the rendered props. The attention
    // controller can only sample the articulation it actually looked at.
    // The outside surface and its contents can never share an observation.
    // Expose the insert only after the lid is clear. During travel its own
    // transformed mesh stays visible until it actually returns.
    const int Lid=3;
    internal bool Visible(int slot) => slot==Lid ? _ajar<.985f :
        slot!=_boxSlot || _ajar>=.985f || Lift.Payload==slot;
    public Vector2 Anchor(int slot) => slot==0 ? _lampImage.Center :
        slot==_deskSlot ? _scrollImage.Center : slot==Lid ? _lidImage.Center : _letterImage.Center;
    public float Sample(int slot) => !Visible(slot) ? float.NaN :
        slot==0 ? _lit : slot==_deskSlot ? _rise : _ajar;
    internal int Count => 4;

    static readonly int Pose = Shader.PropertyToID("_Pose");
    bool _reported;
    void Render(Mesh mesh, Matrix4x4 pose, int pass)
    {
        _paint.SetMatrix(Pose,pose);
        if (!_paint.SetPass(pass)) throw new InvalidOperationException("Courtyard stage pass unavailable");
        Graphics.DrawMeshNow(mesh,Matrix4x4.identity,0);
    }
    void DrawPart(Part item) => Render(item.Model,item.Pose,0);

    static readonly int AuraPoint=Shader.PropertyToID("_AuraPoint");
    static readonly int Field = Shader.PropertyToID("_Field");
    void DrawCargo(int id)
    {
        if (Lift.Payload==id) _paint.SetFloat(Field,Lift.Intensity);
        DrawPart(Cargo(id));
        if (Lift.Payload==id) _paint.SetFloat(Field,0);
    }

    public void Draw(float time,float wind,bool propsOnly=false)
    {
        Articulate(time);
        float fire=1+.039f*Mathf.Sin(time*2.7f)+.017f*Mathf.Sin(time*5.48f)+
            .053f*wind+.56f*Pulse(time-_lampTime,.14f,.36f,1.42f);
        if (Persistent) fire *= _lit;
        LampLevel=fire;
        Observe(time,fire);
        _paint.SetFloat(Fire,fire);
        _paint.SetVector(Air,new Vector4(time,wind,0,Persistent?_ajar:Pulse(time-_postTime,.22f,1.58f,2.2f)));
        _paint.SetVector(Lantern,_lantern.Pose.MultiplyPoint3x4(Flame));
        GL.PushMatrix();
        try
        {
            GL.LoadIdentity();
            GL.LoadProjectionMatrix(_lens);
            if (propsOnly) Render(_pool,Matrix4x4.identity,2);
            else Render(_stage,Matrix4x4.identity,0);
            if (ShowLedge && _ledge) Render(_ledge,Matrix4x4.identity,0);
            DrawPart(_desk); DrawPart(_lantern);
            DrawPart(_stand); DrawPart(_roof);
            if (Lift.Payload>=0)
            {
                var part=Cargo(Lift.Payload);
                var point=part.Pose.MultiplyPoint3x4(part.Model.bounds.center);
                _paint.SetVector(AuraPoint,new Vector4(point.x,point.y,point.z,Lift.Intensity));
                Render(_aura,Matrix4x4.Translate(point),3);
            }
            DrawCargo(1);
            DrawCargo(2);
            Render(_light,Matrix4x4.identity,1);
            if (!propsOnly && !_reported)
            {
                _reported=true;
                Debug.Log($"[CourtyardSet] draw passes={_paint.passCount} vertices={_stage.vertexCount} " +
                    $"indices={_stage.GetIndexCount(0)} destination={RenderTexture.active?.name}");
            }
        }
        finally { GL.PopMatrix(); }
    }

    static void Free(Object value)
    {
        if (!value) return;
        if (Application.isPlaying) Object.Destroy(value);
        else Object.DestroyImmediate(value);
    }
    public void Dispose()
    {
        Free(_paint); Free(_stage); Free(_ledge); Free(_light); Free(_pool); Free(_aura);
        Free(_desk.Model); Free(_scroll.Model); Free(_lantern.Model);
        Free(_stand.Model); Free(_roof.Model); Free(_letter.Model);
    }

    // Only a bounded, normalized line can enter the room. Never pass text, paths or actions.
    public static Vector2[] DecodeInk(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length>48) return null;
        var parts=value.Split(',');
        if (parts.Length<3 || parts.Length>8) return null;
        var result=new Vector2[parts.Length];
        for(int i=0;i<parts.Length;i++)
        {
            if (!int.TryParse(parts[i],System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out int v) || v>1000) return null;
            result[i]=new Vector2(Mathf.Lerp(-.45f,.45f,i/(parts.Length-1f)),(v-500)*.00042f);
        }
        return result;
    }

    sealed class Builder
    {
        // Alpha denotes the finish, not opacity.
        static readonly Color32 Ink = new Color32(41,32,54,0), Rose = new Color32(123,64,79,1),
            Plum = new Color32(86,53,77,1), Gilt = new Color32(235,166,90,2),
            Bronze = new Color32(160,101,67,2), Jade = new Color32(75,187,176,2),
            Lacquer = new Color32(54,62,97,1), Paper = new Color32(234,196,156,0),
            Flame = new Color32(255,195,103,3), Floor = new Color32(77,60,87,4);
        readonly List<Vector3> _v = new List<Vector3>(), _n = new List<Vector3>();
        readonly List<Color32> _c = new List<Color32>();
        readonly List<int> _idx = new List<int>();
        static readonly Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward;

        public Mesh Finish(string name,bool interactive=false)
        {
            var m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave,
                indexFormat = _v.Count>65534 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(_v); m.SetNormals(_n); m.SetColors(_c); m.SetTriangles(_idx,0);
            if (!interactive) m.UploadMeshData(true);
            _v.Clear(); _n.Clear(); _c.Clear(); _idx.Clear();
            return m;
        }

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 color)
        {
            int i = _v.Count;
            Vector3 n = Vector3.Cross(b-a,d-a).normalized;
            _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
            for (int k=0;k<4;k++) { _n.Add(n); _c.Add(color); }
            _idx.Add(i); _idx.Add(i+1); _idx.Add(i+2);
            _idx.Add(i); _idx.Add(i+2); _idx.Add(i+3);
        }
        void Face(Vector3 o,Vector3 a,Vector3 b,Color32 color)
        {
            Quad(o-a-b,o+a-b,o+a+b,o-a+b,color);
        }
        void Block(float x,float y,float z,float w,float h,float d,Color32 color,float angle=0)
        {
            var p = new Vector3(x,y,z);
            Vector3 a = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0)*(w*.5f);
            Vector3 b = new Vector3(-Mathf.Sin(angle),Mathf.Cos(angle),0)*(h*.5f);
            Vector3 c = Z*(d*.5f);
            Face(p+c,a,b,color); Face(p-c,b,a,color);
            Face(p+a,b,c,color); Face(p-a,c,b,color);
            Face(p+b,c,a,color); Face(p-b,a,c,color);
        }

        // Stacked frusta for mouldings, lantern ribs and porcelain.
        void Turn(float x,float y,float z,float lower,float upper,float h,Color32 paint,int sides=12)
        {
            var p = new Vector3(x,y,z);
            for (int i=0;i<sides;i++)
            {
                float t = (i+.5f)*2*Mathf.PI/sides, r=t+2*Mathf.PI/sides;
                Vector3 a = X*Mathf.Cos(t)+Z*Mathf.Sin(t);
                Vector3 b = X*Mathf.Cos(r)+Z*Mathf.Sin(r);
                Vector3 top = p+Y*h;
                Quad(p+a*lower,top+a*upper,top+b*upper,p+b*lower,paint);
                Quad(top+a*upper,top,top,top+b*upper,paint);
                Quad(p+b*lower,p,p,p+a*lower,paint);
            }
        }
        void Diamond(float x,float y,float z,float r,float size,Color32 color)
        {
            foreach (int i in Signs)
                foreach (int j in Signs)
                    Block(x+i*r*.5f,y+j*r*.5f,z,r*1.4142f+size*.5f,size,size,
                        color,-i*j*Mathf.PI*.25f);
        }
        static readonly int[] Signs = {-1,1};

        public void Pavilion()
        {
            Face(new Vector3(0,0,-.05f),Z*6.07f,X*13f,Floor);
            for (int i=-4;i<=4;i++)
            {
                float x=i*2.5f;
                Block(x,.56f,-6,.155f,1.12f,.17f,Plum);
                Block(x,.1f,-6,.29f,.18f,.31f,Lacquer);
                Block(x,1.16f,-6,.28f,.115f,.30f,Rose);
                Turn(x,1.22f,-6,.14f,.06f,.10f,Bronze,8);
                Turn(x,1.32f,-6,.053f,.025f,.06f,Gilt,8);
                if (i==4) continue;
                x+=1.25f;
                Block(x,.28f,-6,2.41f,.085f,.09f,Plum);
                Block(x,.88f,-6,2.41f,.08f,.09f,Plum);
                Block(x,1.04f,-6,2.41f,.09f,.15f,Rose);
                Block(x,1.09f,-6,2.41f,.02f,.16f,Bronze);
                Diamond(x,.58f,-6,.29f,.054f,Bronze);
                Block(x,.58f,-6,.11f,.11f,.06f,Jade,.7854f);
                foreach(int s in Signs)
                {
                    Block(x+s*.716f,.58f,-6,.86f,.053f,.055f,Plum);
                    Block(x+s*.92f,.58f,-6,.049f,.56f,.061f,Plum);
                    Block(x+s*.48f,.58f,-6,.035f,.36f,.047f,Bronze);
                }
            }

            foreach (int s in Signs)
            {
                float x=s<0?-9.08f:8.62f, z=s<0?-2.58f:-2;
                Turn(x,0,z,.58f,.55f,.29f,Lacquer);
                Turn(x,.29f,z,.55f,.39f,.18f,Bronze);
                Turn(x,.47f,z,.395f,.395f,8,Plum,24);
                foreach(float y in new[]{.54f,.65f,6.74f,6.89f,7.26f})
                    Turn(x,y,z,.41f,.41f,.046f,Gilt,24);
                Turn(x,7.32f,z,.4f,.74f,.32f,Bronze,16);
                for (int i=0;i<5;i++)
                {
                    float w=.38f+i*.37f;
                    Block(x-s*w*.5f,6.98f+i*.19f,z,w,.23f,.43f,Rose);
                    Block(x-s*w*.5f,6.89f+i*.19f,z,w,.04f,.45f,Bronze);
                }
            }
            // Right bracket meets the existing silk armillary at (.926,.742).
            Block(7.97f,5.64f,-2,1.17f,.072f,.075f,Bronze);
            Block(7.566f,5.46f,-2,.037f,.37f,.04f,Gilt);
            Diamond(7.90f,5.46f,-2,.16f,.035f,Bronze);
            // Shelves sit behind the desk; tied books and folded folios.
            Block(-8.64f,3.8f,-4.48f,3.58f,7.6f,.2f,Ink);
            Block(-6.97f,3.8f,-3.92f,.16f,7.6f,1.26f,Plum);
            Block(-6.959f,3.8f,-3.269f,.031f,7.6f,.03f,Bronze);
            for(int i=0;i<7;i++)
            {
                float y=i*1.16f;
                Block(-8.63f,y,-3.87f,3.44f,.10f,1.22f,Plum);
                Block(-8.63f,y-.055f,-3.245f,3.46f,.035f,.03f,Bronze);
                if (i==4)
                {
                    // An astrolabe cuts through the rhythm of bound folios.
                    Turn(-7.88f,y+.05f,-3.84f,.32f,.23f,.09f,Bronze);
                    Turn(-7.88f,y+.14f,-3.84f,.056f,.038f,.44f,Bronze);
                    Turn(-7.88f,y+.51f,-3.84f,.108f,.096f,.14f,Jade);
                    for (int k=0;k<32;k++)
                    {
                        float a=k*Mathf.PI/16;
                        Block(-7.88f+.429f*Mathf.Cos(a),y+.57f+.429f*Mathf.Sin(a),
                            -3.84f,.035f,.092f,.032f,Gilt,a);
                        Block(-7.88f+.313f*Mathf.Cos(a),y+.57f+.313f*Mathf.Sin(a),
                            -3.84f,.021f,.069f,.029f,Bronze,a);
                    }
                    Block(-7.88f,y+.57f,-3.86f,1.12f,.045f,.035f,Bronze,.55f);
                    continue;
                }
                if (i==2)
                {
                    Turn(-7.46f,y+.05f,-3.79f,.175f,.326f,.27f,Lacquer);
                    Turn(-7.46f,y+.32f,-3.79f,.326f,.31f,.073f,Bronze);
                    Turn(-7.46f,y+.393f,-3.79f,.31f,.123f,.236f,Jade);
                    Turn(-7.46f,y+.629f,-3.79f,.123f,.14f,.188f,Lacquer);
                    Turn(-7.46f,y+.817f,-3.79f,.16f,.18f,.059f,Gilt);
                }
                for(int j=0;j<(i==2 ? 0 : i==5 ? 8 : 4);j++)
                {
                    float x=-7.28f-j*.21f;
                    float h=.57f+.09f*((j+3*i)%5);
                    Block(x,y+.05f+h*.5f,-3.82f,.192f,h,.58f,
                        (i+j)%3==0? Rose : Lacquer);
                    Block(x,y+h-.07f,-3.524f,.13f,.052f,.02f,Paper);
                }
                if (i==5) continue;
                for(int j=0;j<3+i%3;j++)
                {
                    float x=-8.78f+.11f*Mathf.Cos(j*i+1), h=y+.122f+j*.154f;
                    Block(x,h,-3.76f,1.12f,.139f,.59f,Paper);
                    Block(x,h+.062f,-3.76f,1.15f,.035f,.62f,Rose);
                    Block(x+.25f,h,-3.45f,.052f,.145f,.03f,Lacquer);
                }
            }
        }

        void Lamp(float x,float bottom,float z,float s)
        {
            Turn(x,bottom,z,.38f*s,.34f*s,.11f*s,Bronze,8);
            Turn(x,bottom+.11f*s,z,.34f*s,.26f*s,.10f*s,Ink,8);
            Turn(x,bottom+.21f*s,z,.29f*s,.44f*s,.21f*s,Flame,12);
            Turn(x,bottom+.42f*s,z,.44f*s,.44f*s,.55f*s,Flame,12);
            Turn(x,bottom+.97f*s,z,.44f*s,.29f*s,.21f*s,Flame,12);
            Turn(x,bottom+1.18f*s,z,.33f*s,.38f*s,.045f*s,Gilt,8);
            Turn(x,bottom+1.22f*s,z,.38f*s,.22f*s,.11f*s,Plum,8);
            Turn(x,bottom+1.33f*s,z,.105f*s,.035f*s,.103f*s,Gilt,8);
            for(int i=0;i<6;i++)
            {
                float a=i*Mathf.PI/3;
                Turn(x+.431f*s*Mathf.Cos(a),bottom+.41f*s,z+.431f*s*Mathf.Sin(a),
                     .016f*s,.016f*s,.566f*s,Bronze,6);
            }
            Turn(x,bottom+.393f*s,z,.447f*s,.447f*s,.025f*s,Bronze);
            Turn(x,bottom+.974f*s,z,.447f*s,.447f*s,.025f*s,Bronze);
            Diamond(x,bottom+.70f*s,z+.443f*s,.27f*s,.026f*s,Bronze);
            Block(x,bottom+.70f*s,z+.447f*s,.123f*s,.123f*s,.03f*s,Rose,.7854f);
        }

        public void WritingDesk()
        {
            const float x=-7.25f,z=-1.20f;
            Block(x,1.39f,z,3.96f,.15f,1.87f,Rose);
            Block(x,1.327f,z,4.0f,.042f,1.91f,Gilt);
            Block(x,1.49f,z,4.01f,.06f,1.925f,Plum);
            Block(x,1.145f,z,3.75f,.31f,1.73f,Ink);
            Block(x,1.125f,z+.88f,3.56f,.24f,.038f,Rose);
            Block(x,1.006f,z+.88f,3.72f,.029f,.062f,Bronze);
            Diamond(x,1.127f,z+.918f,.12f,.024f,Gilt);
            foreach(int sign in Signs)
            {
                Block(x+sign*.91f,1.127f,z+.91f,1.13f,.025f,.027f,Bronze);
                foreach(int side in Signs)
                {
                    float u=x+sign*1.70f, v=z+side*.72f;
                    Block(u,.59f,v,.171f,1.18f,.171f,Plum);
                    Block(u,.088f,v,.21f,.175f,.21f,Bronze);
                    Block(u,.89f,v,.195f,.075f,.195f,Bronze);
                    Block(u-sign*.16f,.88f,v,.097f,.515f,.11f,Rose,sign*.79f);
                }
            }

            // Celadon brush pot and porcelain cup.
            Turn(-6.40f,1.52f,-1.69f,.14f,.18f,.35f,Jade);
            Turn(-6.40f,1.87f,-1.69f,.193f,.19f,.032f,Gilt);
            for(int i=-1;i<=1;i++)
            {
                float u=-6.40f+i*.124f;
                Block(u,2.01f,-1.69f,.04f,.55f,.04f,Plum,-i*.41f);
                Block(u+.098f*i,2.24f,-1.69f,.055f,.076f,.053f,Bronze,-i*.41f);
                // Brush bristles narrow to a tapered ink tip.
                for (int k=0;k<6;k++)
                {
                    float h=k*.031f;
                    float w=.091f-h*.497f;
                    Block(u+(.117f+.41f*h)*i,2.296f+h,-1.69f,w,.042f,w,
                        k<4? Paper : Ink,-i*.41f);
                }
            }
            Turn(-5.79f,1.52f,-1.65f,.193f,.20f,.032f,Paper);
            Turn(-5.79f,1.552f,-1.65f,.076f,.132f,.144f,Jade);
            Turn(-5.79f,1.696f,-1.65f,.133f,.136f,.024f,Gilt);
        }
        public void StandingLamp() => Lamp(-7.25f,1.52f,-1.20f,1);
        // Local ink geometry is also the visual vocabulary exposed to a close
        // observer. A figure does not contain a hand, timings or an action.
        public Vector2[] Figure { get; private set; }
        public void Scroll(Vector2[] chart)
        {
            // Silk-mounted ephemeris. Ink is on the same mesh as its physical rollers.
            const float x=-6.18f,z=-.84f;
            var tea=new Color32(253,224,169,0);
            var blue=new Color32(60,57,91,1);
            var red=new Color32(175,64,77,0);
            Block(x,1.532f,z,1.26f,.02f,.725f,tea);
            void Stroke(float u,float v,float endU,float endV,float width,Color32 tone)
            {
                var a=new Vector3(x+u,1.548f,z+v);
                var b=new Vector3(x+endU,1.548f,z+endV);
                var n=Vector3.Cross(Y,b-a).normalized*(width*.5f);
                Quad(a-n,b-n,b+n,a+n,tone);
            }
            foreach(int s in Signs)
            {
                float u=x+s*.61f;
                Block(u,1.549f,z,.083f,.082f,.80f,blue);
                Block(u,1.551f,z,.044f,.045f,.905f,Bronze);
                foreach(int j in Signs)
                {
                    Block(u,1.55f,z+j*.376f,.092f,.09f,.048f,Gilt);
                    Block(u,1.55f,z+j*.437f,.061f,.064f,.031f,Gilt);
                }
                Stroke(-.57f,s*.325f,.57f,s*.325f,.043f,red);
                Stroke(-.54f,s*.275f,.54f,s*.275f,.009f,Bronze);
                Stroke(.53f*s,-.31f,.53f*s,.31f,.017f,red);
            }
            if (chart!=null)
            {
                Figure=chart;
                for(int i=0;i<chart.Length;i++)
                {
                    var p=chart[i];
                    // Raising the page rotates local -Z toward screen up.
                    // Figure stays in the same +Y-up convention as the hand trace.
                    if(i>0) Stroke(chart[i-1].x,-chart[i-1].y,p.x,-p.y,.029f,blue);
                    Block(x+p.x,1.555f,z-p.y,.054f,.008f,.054f,red);
                }
                return;
            }
            // Linked stars, compass ring, seal and broken vertical strokes.
            for (int j=0;j<32;j++)
            {
                float a=j*Mathf.PI/16, b=(j+1)*Mathf.PI/16;
                Stroke(-.13f+.23f*Mathf.Cos(a),.23f*Mathf.Sin(a),
                    -.13f+.23f*Mathf.Cos(b),.23f*Mathf.Sin(b),.012f,red);
            }
            var stars=new[]{new Vector2(-.38f,-.15f),new Vector2(-.26f,-.067f),
                new Vector2(-.15f,-.12f),new Vector2(-.098f,-.02f),new Vector2(.037f,.018f),
                new Vector2(.124f,.14f),new Vector2(-.018f,.185f)};
            Figure=stars;
            for (int i=0;i<stars.Length;i++)
            {
                var p=stars[i];
                if(i>0) Stroke(stars[i-1].x,stars[i-1].y,p.x,p.y,.015f,blue);
                Block(x+p.x,1.554f,z+p.y,.046f,.007f,.046f,i==3 ? red : blue);
            }
            for(int i=0;i<4;i++) for(int j=0;j<5-i%3;j++)
            {
                float u=.225f+.072f*i,v=-.198f+j*.093f;
                Stroke(u,v,u+.006f,v+.06f,.013f,blue);
                Stroke(u-.019f,v+.018f,u+.020f,v+.014f,.014f,blue);
            }
            Block(x-.436f,1.554f,z+.176f,.104f,.006f,.109f,red);
            Block(x-.436f,1.56f,z+.176f,.045f,.005f,.053f,tea);
        }

        public void LetterStand()
        {
            const float x=6.41f, z=-1.80f;
            foreach(int s in Signs)
            {
                foreach(int j in Signs)
                {
                    float u=x+s*.56f,v=z+j*.392f;
                    Block(u,.69f,v,.089f,1.40f,.092f,Plum,s*.064f);
                    Block(u+s*.04f,.092f,v,.127f,.18f,.13f,Bronze);
                    Block(u,.72f,v,.105f,.066f,.104f,Gilt);
                    Block(u-s*.14f,1.17f,v,.069f,.38f,.083f,Rose,s*.78f);
                }
            }
            Block(x,.55f,z,1.18f,.066f,.88f,Lacquer);
            Block(x,.52f,z,1.22f,.036f,.92f,Bronze);
            Block(x,1.37f,z,1.51f,.112f,1.077f,Plum);
            Block(x,1.432f,z,1.56f,.047f,1.12f,Gilt);
            // Hollow cabinet, open at the top. Both the letter and its
            // seal clear the front rail throughout the lift.
            foreach(int s in Signs)
            {
                Block(x,1.958f,z+s*.429f,1.36f,1.00f,.088f,Lacquer);
                Block(x+s*.633f,1.958f,z,.094f,1.00f,.762f,Lacquer);
                Block(x,2.411f,z+s*.465f,1.42f,.082f,.16f,Plum);
                Block(x+s*.648f,2.411f,z,.124f,.082f,.768f,Plum);
            }
            Block(x,1.50f,z,1.40f,.087f,.989f,Bronze);
            const float front=z+.487f;
            foreach(int s in Signs)
            {
                Block(x+s*.594f,1.951f,front,.041f,.88f,.044f,Bronze);
                Diamond(x+s*.439f,1.825f,front,.090f,.027f,Gilt);
                Block(x+s*.401f,1.825f,front,.255f,.019f,.031f,Bronze);
            }
            Block(x,2.192f,front,.941f,.162f,.036f,Gilt);
            Block(x,2.192f,front+.026f,.864f,.116f,.035f,Ink);
            Block(x,2.18f,front+.052f,.697f,.038f,.025f,Paper);
            Diamond(x,1.823f,front,.227f,.031f,Gilt);
            Diamond(x,1.823f,front,.151f,.019f,Bronze);
            Block(x,1.823f,front,.107f,.107f,.049f,Jade,.7854f);
            // A smaller lamp hangs by the post.
            Block(x-.839f,2.401f,z,.428f,.057f,.061f,Bronze);
            Block(x-1.017f,2.242f,z,.022f,.331f,.029f,Gilt);
            Lamp(x-1.017f,1.564f,z,.38f);
        }
        public void LetterLid()
        {
            const float x=6.41f,z=-1.8f;
            // Curved tile roof over a perforated bronze letter slot.
            for(int i=-4;i<=4;i++)
            {
                float a=i*.155f;
                Block(x+a,2.62f-.42f*a*a,z,.186f,.10f,1.20f,
                    i%2==0 ? Lacquer : Plum,-a*.73f);
                Block(x+a,2.62f-.42f*a*a,z+.61f,.19f,.054f,.041f,Gilt,-a*.73f);
            }
            foreach(int side in Signs)
            {
                Block(x+side*.443f,2.462f,z,.051f,.051f,1.164f,Bronze);
                Block(x+side*.445f,2.462f,z+.451f,.14f,.058f,.045f,Gilt);
            }
            Turn(x,2.684f,z,.118f,.091f,.086f,Bronze);
            Turn(x,2.77f,z,.074f,.027f,.132f,Jade);
        }
        public void Letter(Vector2[] chart)
        {
            const float half=.38f,rise=.224f;
            Figure=new[]{new Vector2(-half,rise),Vector2.zero,new Vector2(half,rise),
                new Vector2(half,-rise),new Vector2(-half,-rise),new Vector2(-half,rise),new Vector2(half,rise)};
            Block(6.41f,2.116f,-1.51f,.81f,.50f,.055f,Paper);
            if (chart!=null)
            {
                Figure=chart;
                for(int i=0;i<chart.Length;i++)
                {
                    var p=chart[i]*.78f;
                    Block(6.41f+p.x,2.116f+p.y,-1.46f,.042f,.042f,.025f,Rose);
                    if(i==0) continue;
                    var q=chart[i-1]*.78f;
                    var m=(p+q)*.5f;
                    Block(6.41f+m.x,2.116f+m.y,-1.475f,(p-q).magnitude,.025f,.015f,
                        Ink,Mathf.Atan2(p.y-q.y,p.x-q.x));
                }
                return;
            }
            foreach(int s in Signs)
            {
                Block(6.41f+.201f*s,2.207f,-1.475f,.437f,.022f,.017f,Bronze,.429f*s);
                Block(6.41f+.214f*s,2.005f,-1.475f,.385f,.015f,.018f,Bronze,-.521f*s);
            }
            foreach (int s in Signs)
            {
                Block(6.41f,2.116f+s*rise,-1.475f,half*2,.014f,.01f,Bronze);
                Block(6.41f+s*half,2.116f,-1.475f,.011f,rise*2,.01f,Bronze);
            }
            Block(6.41f,2.116f,-1.46f,.132f,.132f,.026f,Rose,.7854f);
            Block(6.41f,2.116f,-1.443f,.065f,.065f,.023f,Gilt,.7854f);
        }
        public void RestLedge(float frontX, float depth, float halfZ, float topY)
        {
            // Independent moonlit carved bench geometry. Left edge sits exactly at
            // x = frontX, top surface exactly at y = topY with a gilt lip for clear contact reading.
            float cx = frontX + depth * 0.5f;
            float spanZ = halfZ * 2f;
            // Seat slab & dark inlay.
            Block(cx, topY - 0.045f, 0f, depth, 0.09f, spanZ, Plum);
            Block(cx, topY - 0.006f, 0f, depth - 0.08f, 0.012f, spanZ - 0.08f, Ink);
            // Crisp gilded edge trim right at y = topY so hip/thigh/hand contact is unmistakable.
            Block(frontX + 0.018f, topY - 0.020f, 0f, 0.036f, 0.040f, spanZ + 0.02f, Gilt);
            Block(cx, topY - 0.082f, halfZ + 0.012f, depth + 0.03f, 0.032f, 0.024f, Bronze);
            Block(cx, topY - 0.082f, -halfZ - 0.012f, depth + 0.03f, 0.032f, 0.024f, Bronze);
            // Apron rail underneath slab.
            float apronH = Mathf.Min(0.18f, topY * 0.22f);
            Block(cx, topY - 0.09f - apronH * 0.5f, 0f, depth - 0.14f, apronH, spanZ - 0.16f, Rose);
            Block(frontX + 0.09f, topY - 0.09f - apronH, 0f, 0.045f, 0.032f, spanZ - 0.12f, Bronze);
            // Four carved corner legs with bronze plinth shoes resting cleanly on y = 0.
            float legH = Mathf.Max(0.15f, topY - 0.09f);
            foreach (int sx in Signs)
            {
                float lx = cx + sx * (depth * 0.5f - 0.16f);
                foreach (int sz in Signs)
                {
                    float lz = sz * (halfZ - 0.18f);
                    Block(lx, legH * 0.5f, lz, 0.13f, legH, 0.13f, Plum);
                    Block(lx, 0.055f, lz, 0.165f, 0.11f, 0.165f, Lacquer);
                    Block(lx, 0.115f, lz, 0.15f, 0.028f, 0.15f, Bronze);
                }
            }
            // Rear stretcher bar connecting the two rear legs (keeps front-left clear for dangling calves).
            float rearLegX = cx + (depth * 0.5f - 0.16f);
            float legSpanZ = (halfZ - 0.18f) * 2f;
            Block(rearLegX, 0.28f, 0f, 0.08f, 0.055f, legSpanZ, Bronze);
            // Side stretchers connecting front & rear legs on both left/right ends.
            foreach (int sz in Signs)
                Block(cx, 0.28f, sz * (halfZ - 0.18f), depth - 0.32f, 0.055f, 0.08f, Bronze);
        }
        public void Aura() => Face(Vector3.zero,X*1.1f,Y*.86f,Jade);
        public void Pools() => Face(new Vector3(0,0,-.05f),Z*6.07f,X*13f,Floor);
        public void Halos()
        {
            Face(new Vector3(-7.25f,2.21f,-1.2f),X*1.65f,Y*1.65f,Flame);
            Face(new Vector3(5.393f,1.83f,-1.8f),X*.69f,Y*.69f,Jade);
        }
    }
}
#endif
