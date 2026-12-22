#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// The private review surface contains all four views at presentation time.
// The actor, foot locations and clock are sampled once. No movie resynchronisation.
internal sealed class CourtyardComparison : IDisposable
{
    static readonly int Actor = Shader.PropertyToID("_Actor");
    static readonly int Place = Shader.PropertyToID("_Place");
    static readonly int Soles = Shader.PropertyToID("_Soles");
    static readonly int Letter = Shader.PropertyToID("_Letter");
    static readonly int Clock = Shader.PropertyToID("_Clock");
    const CameraEvent Stage = CameraEvent.AfterForwardAlpha;
    readonly RenderTexture[] _views = new RenderTexture[4];
    readonly List<Material> _surfaces = new List<Material>();
    readonly CommandBuffer _surfacePass = new CommandBuffer { name = "Courtyard • actor lighting reference" };
    readonly Material _look;
    readonly Texture2D _ink, _peaks;
    readonly CourtyardSet _set;
    RenderTexture _background, _architecture, _normals;
    Camera _camera;
    SkinnedMeshRenderer _actor;
    Mesh _mesh;

    internal static int Width(int w, int h)
    {
        // Keep window margins and exact 16:9 integer subframes on HiDPI displays.
        return 64*Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(w*.94f/64,h*.94f/36)),1,36);
    }

    static Shader RequireShader(string name)
    {
        var shader = Resources.Load<Shader>("M4/" + name);
        if (!shader || !shader.isSupported) throw new InvalidOperationException(name + " unavailable");
        return shader;
    }

    // Only the two lower views contain real props. Both project the same instance.
    internal bool Touch(Vector2 uv, float seconds)
    {
        if (uv.y>=.5f) return false;
        Vector2 point = new Vector2(Mathf.Repeat(uv.x*2,1),uv.y*2);
        var id=_set.Touch(point,seconds);
        if (string.IsNullOrEmpty(id)) return false;
        Debug.Log("[Looks] object hit " + id);
        return true;
    }

    internal void Observe(ref Vector2 target, ref float strength)
    {
        if (_set.Motion(out var point,out var weight) && weight>strength)
        {
            target=point;
            strength=weight;
        }
    }

    internal CourtyardSet Set => _set;
    internal CourtyardComparison()
    {
        try
        {
            _ink = Resources.Load<Texture2D>("M4/CourtyardInk");
            _peaks = Resources.Load<Texture2D>("M4/CourtyardPeaks");
            if (!_ink || !_peaks) throw new InvalidOperationException("Missing look development plates");
            _look = new Material(RequireShader("CourtyardLooks")) { hideFlags = HideFlags.HideAndDontSave };
            _set = new CourtyardSet();
        }
        catch { Dispose(); throw; }
    }

    static RenderTexture Make(string label, int w, int h)
    {
        var rt = new RenderTexture(w,h,24,RenderTextureFormat.ARGB32)
        {
            name = label, useMipMap = false, wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
        };
        if (!rt.Create()) { Object.Destroy(rt); throw new InvalidOperationException(label); }
        return rt;
    }

    // Use the camera that resolves the original pose. Render only the same skinned
    // surfaces into a separate normal target. No material swaps on the live actor.
    void Bind(Camera camera, SkinnedMeshRenderer actor, int width, int height)
    {
        if (_camera == camera && _actor == actor && _mesh == actor.sharedMesh &&
            _normals && _normals.width == width && _normals.height == height) return;
        Unbind();
        _camera = camera;
        _actor = actor;
        _mesh = actor.sharedMesh;
        _normals = Make("Courtyard • normals",width,height);
        _surfacePass.SetRenderTarget(_normals);
        _surfacePass.ClearRenderTarget(true,true,Color.clear);
        var mats = actor.sharedMaterials;
        var shader = RequireShader("CourtyardNormals");
        for (int i=0; i<Math.Min(_mesh.subMeshCount,mats.Length); i++)
        {
            Material src=mats[i];
            if (!src) continue;
            var m=new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _surfaces.Add(m);
            if (src.HasProperty("_MainTex") && src.GetTexture("_MainTex"))
                m.mainTexture=src.GetTexture("_MainTex");
            if (src.HasProperty("_Cutoff")) m.SetFloat("_Cut",Mathf.Max(.12f,src.GetFloat("_Cutoff")));
            if (src.HasProperty("_FlatFace")) m.SetFloat("_Face",Mathf.Clamp01(src.GetFloat("_FlatFace")));
            _surfacePass.DrawRenderer(actor,m,i,0);
        }
        _surfacePass.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        _camera.AddCommandBuffer(Stage,_surfacePass);
        _look.SetTexture("_Normals",_normals);
        Debug.Log($"[Looks] grid active, surface pass {_surfaces.Count} materials at {width}x{height}");
    }

    void Unbind()
    {
        if (_camera) _camera.RemoveCommandBuffer(Stage,_surfacePass);
        _surfacePass.Clear();
        _camera=null;
        foreach (var m in _surfaces) Object.Destroy(m);
        _surfaces.Clear();
        Drop(ref _normals);
    }

    void Size(RenderTexture output,bool single)
    {
        int w=single?output.width:output.width/2,h=single?output.height:output.height/2;
        if (_views[2] && _views[2].width==w && _views[2].height==h) return;
        ReleaseViews();
        for (int i=0;i<4;i++) if (!single || i==2) _views[i]=Make("Courtyard • panel "+i,w,h);
        if (!single) _background = Make("Courtyard • painted room",w,h);
        // Bilinear resolve of the 2x set softens railings and gilding without
        // downsampling the already resolved character a second time.
        _architecture = Make("Courtyard • pavilion",2*w,2*h);
        _look.SetTexture("_Light",_views[1]);
        _look.SetTexture("_Ink",_views[2]);
        _look.SetTexture("_Toon",_views[3]);
        Debug.Log($"[Looks] {w}x{h} per view");
    }

    readonly Vector4[] _marks=new Vector4[8];
    float _formed, _strength;
    int _revision;
    internal void Recollect(FuXuanPet.Core.M4.WakingRest rest,Vector2 finger,bool allowed)
    {
        if (!allowed || rest.Count<2 || _revision!=rest.Revision)
        {
            _formed=_strength=0;
            _revision=rest.Revision;
            if (!allowed || rest.Count<2) { _look.SetVector("_Recall",Vector4.zero); return; }
            for(int i=0;i<_marks.Length;i++)
            {
                int k=Mathf.Min(i,rest.Count-1);
                float t=rest.Mark(k);
                Vector2 uv=rest.Project(t);
                _marks[i]=new Vector4(uv.x,uv.y,t,0);
            }
            _look.SetVectorArray("_Marks",_marks);
        }
        float dt=Mathf.Min(.07f,Time.unscaledDeltaTime);
        _formed=Mathf.Lerp(_formed,rest.Progress,1-Mathf.Exp(-dt*12));
        _strength=Mathf.Lerp(_strength,rest.Ink,1-Mathf.Exp(-dt*9));
        Vector2 aim=rest.Project(_formed);
        _look.SetVector("_Recall",new Vector4(aim.x,aim.y,_formed,_strength));
        _look.SetVector("_Pen",new Vector4(finger.x,finger.y,rest.Count,rest.Recall));
    }

    internal void Draw(Material room, CourtyardBreeze breeze, RenderTexture source,
        Camera camera, SkinnedMeshRenderer actor, RenderTexture output, float seconds, float wind,
        bool single=false, float? daylight=null, bool morning=false)
    {
        Size(output,single);
        Bind(camera,actor,source.width,source.height);
        Vector4 place=room.GetVector(Place);
        _look.SetVector(Place,place);
        _look.SetVector(Actor,room.GetVector(Actor));
        _look.SetVector(Soles,room.GetVector(Soles));
        _look.SetVector(Letter,room.GetVector(Letter));
        _look.SetFloat(Clock,seconds);
        if (daylight.HasValue)
        {
            _look.SetFloat("_Daylight",daylight.Value);
            _look.SetFloat("_Morning",morning ? 1 : 0);
        }
        bool opening=single && LifeReview.Threshold;
        _look.SetFloat("_Opening",opening ? 1 : 0);
        _look.SetVector("_Wing",new Vector4(single && LifeReview.Wings ? 1 : 0,
            FuXuanPet.Core.M4.WingSpace.Bottom,FuXuanPet.Core.M4.WingSpace.Span,FuXuanPet.Core.M4.WingSpace.Opening));
        try
        {
            if (!single) Graphics.Blit(source,_views[0],room);
            room.SetVector(Place,new Vector4(place.x,place.y,0,place.w));
            for (int i=single?2:1;i<=(single?2:3);i++)
            {
                _look.SetFloat("_Variant",i);
                if (i>=2)
                {
                    Graphics.Blit(i==2 ? _ink : _peaks,_architecture,_look,2);
                    Graphics.SetRenderTarget(_architecture);
                    GL.Viewport(new Rect(0,0,_architecture.width,_architecture.height));
                    GL.Clear(true,false,Color.clear);
                    _set.Draw(seconds,wind,i==2);
                    Graphics.SetRenderTarget(_views[i]);
                    _look.SetFloat("_LampLevel",_set.LampLevel);
                    _look.SetTexture("_Back",_architecture);
                }
                else
                {
                    Graphics.Blit(source,_background,room);
                    _look.SetTexture("_Back",_background);
                }
                Graphics.Blit(source,_views[i],_look,0);
            }
        }
        finally
        {
            room.SetVector(Place,place);
        }
        for (int i=0;i<4;i++)
        {
            if (!_views[i]) continue;
            RenderTexture.active=_views[i];
            GL.Clear(true,false,Color.clear);
            if (!opening) breeze.Draw(seconds,wind);
        }
        if (single) Graphics.Blit(_views[2],output);
        else Graphics.Blit(_views[0],output,_look,1);
    }

    static void Drop(ref RenderTexture rt)
    {
        if (rt) { rt.Release(); Object.Destroy(rt); }
        rt=null;
    }
    void ReleaseViews()
    {
        for (int i=0;i<4;i++) Drop(ref _views[i]);
        Drop(ref _background); Drop(ref _architecture);
    }
    public void Dispose()
    {
        Unbind();
        _surfacePass.Release();
        ReleaseViews();
        if (_look) Object.Destroy(_look);
        _set?.Dispose();
    }
}
#endif
