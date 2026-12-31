#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static UnityEngine.Mathf;

// The astrolabe is a set of local targets. Their storage order has no
// behavioural meaning. Only the host can turn the instrument or light a point.
internal sealed class R40Orrery : IDisposable
{
    const float Tau = 2*PI;
    const HideFlags Temporary = HideFlags.HideAndDontSave;
    const int Gold = 0xffbb57, Sun = 0xffe69c, Peach = 0xff9767, Rose = 0xff559b;
    const int Plum = 0x67275c, Ink = 0x261a50, Iris = 0x8c65ed, Blue = 0x3878ee;
    const int Jade = 0x43e4d7, Ice = 0x9afcff;
    enum Brush { Solid, Pearl, Mist, Flare }

    public Vector3[] Points { get; }
    readonly Vector3[] view;
    readonly List<Ring> rings = new(3);
    readonly List<Crystal> stones = new(5);
    static Color32 RGB(int c) => new((byte)(c>>16),(byte)(c>>8),(byte)c,255);
    static Color32 Tint(int a, int b, float t) => Color32.Lerp(RGB(a),RGB(b),t);

    sealed class Ring
    {
        public int Start, Count, Type;
        public float Radius, Speed;
        public Vector3 Normal;
    }

    sealed class Crystal
    {
        public int Start, Count, Rays, Layers, Colour;
        public float Size;
        // The two pyramids share the same outer rim. Each intermediate
        // course contains one vertex per ray and one at each valley.
        public int Vertex(int side, int row, int i)
        {
            if (row == 0) return Start+side;
            int course = row-1 + (row==Layers ? 0 : side*Layers);
            return Start+2+course*Rays+i%Rays;
        }
    }

    public R40Orrery()
    {
        var points = new List<Vector3>(1500);
        Ring Wheel(int type, int count, float radius, float bearing, float bank, float speed)
        {
            var pose = Quaternion.AngleAxis(bearing,Vector3.forward) *
                Quaternion.AngleAxis(bank,Vector3.right);
            var ring = new Ring { Type=type, Start=points.Count, Count=count, Radius=radius,
                Normal=pose*Vector3.forward, Speed=speed };
            rings.Add(ring);
            for (int i=0;i<count;i++)
            {
                float a = Tau*i/count;
                points.Add(pose*new Vector3(Cos(a),Sin(a),0)*radius);
            }
            return ring;
        }

        void Star(Vector3 origin, Quaternion pose, float size, int colour, bool primary = false)
        {
            var star = new Crystal { Start=points.Count, Size=size, Colour=colour,
                Rays=primary ? 16 : 8, Layers=primary ? 5 : 2 };
            stones.Add(star);
            int layers = star.Layers;
            var pole = pose*Vector3.forward*(.63f*size);
            points.Add(origin-pole);
            points.Add(origin+pole);
            for (int row=1;row<2*layers;row++)
            for (int i=0;i<star.Rays;i++)
            {
                float a = Tau*i/star.Rays;
                float reach = i%2!=0 ? .30f : primary && i%4!=0 ? .57f :
                    i%(star.Rays/2)==0 ? 1 : .79f;
                var tip = pose*new Vector3(Sin(a),Cos(a),0)*(size*reach);
                var v = Vector3.Lerp(row<=layers ? -pole : pole,tip,
                    (row<=layers ? row : row-layers)/(float)layers);
                points.Add(origin+v);
            }
            star.Count = points.Count-star.Start;
        }

        var brass = Wheel(0,360,.835f,-12,22,.083f);
        var zodiac = Wheel(1,288,.732f,-68,58,-.119f);
        var river = Wheel(2,336,.898f,21,-66,.161f);
        Star(new Vector3(-.165f,.076f,-.082f),Quaternion.Euler(12,-19,-12),.333f,Peach,true);
        Star(points[brass.Start+46],Quaternion.Euler(-17,24,9),.123f,Jade);
        Star(points[zodiac.Start+194],Quaternion.Euler(12,41,-17),.099f,Rose);
        Star(points[river.Start+159],Quaternion.Euler(24,-25,26),.076f,Gold);
        Points = points.ToArray();
        view = new Vector3[Points.Length];
    }

    // One dynamic mesh. Sprites/Default retains the ordinary LEqual depth
    // test against the character. Sort our own translucent surfaces back to
    // front in camera space without ever pulling them closer to the camera.
    readonly int[] heads = new int[256];
    int[] next, triangles;
    Vector3[] vertices;
    Vector2[] uv;
    Color32[] colours;
    Texture2D atlas;
    Mesh mesh;
    Material material;
    GameObject root;
    int count;
    bool disposed;
    float clock, power, opacity, stroke, detail;
    Quaternion facing;
    Vector3 finger;
    bool touching;

    void Build()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) return;
        try
        {
            // Each interval needs at most seven regular quads. Additional
            // decorations occur only at sparse ticks and meteor heads.
            int capacity = Points.Length*11;
            next = new int[capacity];
            vertices = new Vector3[4*capacity];
            uv = new Vector2[vertices.Length];
            colours = new Color32[vertices.Length];
            triangles = new int[6*capacity];
            BuildAtlas();
            material = new Material(shader) { hideFlags=Temporary, mainTexture=atlas, renderQueue=3090 };
            mesh = new Mesh { name="R40 浑天仪", hideFlags=Temporary };
            mesh.MarkDynamic();
            root = new GameObject("R40 星轨") { hideFlags=Temporary, layer=FuXuan3DDefaults.ModelLayer };
            root.SetActive(false);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void BuildAtlas()
    {
        const int n = 64;
        atlas = new Texture2D(4*n,n,TextureFormat.RGBA32,false)
            { hideFlags=Temporary, wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear };
        var data = new Color32[4*n*n];
        for (int y=0;y<n;y++)
        for (int x=0;x<n;x++)
        {
            float u = Abs(x-31.5f)/31, v = Abs(y-31.5f)/31;
            float r = Sqrt(u*u+v*v), tail = Max(0,1-r);
            void Set(Brush b, float a) => data[4*n*y+(int)b*n+x] =
                new Color32(255,255,255,(byte)(255*Clamp01(a)));
            Set(Brush.Solid,1);
            Set(Brush.Pearl,1-SmoothStep(0,1,InverseLerp(.36f,1,r)));
            Set(Brush.Mist,tail*tail);
            Set(Brush.Flare,(1.13f-Sqrt(u)-Sqrt(v))*5*Clamp01(6*tail));
        }
        atlas.SetPixels32(data);
        atlas.Apply(false,true);
    }

    // Constrain even the transparent corners of glows to the host envelope.
    bool inWake;
    Vector3 Inside(Vector3 v) => !inWake && v.sqrMagnitude > .99999f ? v.normalized*.99999f : v;

    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 colour,
        float alpha, Brush brush = Brush.Solid, int bias = 0)
    {
        float visibility = Clamp01(alpha*opacity);
        if (visibility < .004f) return;
        int bucket = Clamp(128+RoundToInt((a.z+b.z+c.z+d.z)*31)+bias,0,heads.Length-1);
        int i = count*4;
        next[count] = heads[bucket];
        heads[bucket] = ++count;
        vertices[i] = Inside(a);
        vertices[i+1] = Inside(b);
        vertices[i+2] = Inside(c);
        vertices[i+3] = Inside(d);
        float lo = .25f*(int)brush+.002f, hi = lo+.246f;
        uv[i] = new Vector2(lo,0); uv[i+1] = new Vector2(lo,1);
        uv[i+2] = new Vector2(hi,1); uv[i+3] = new Vector2(hi,0);
        colour.a = (byte)(255*visibility);
        colours[i] = colours[i+1] = colours[i+2] = colours[i+3] = colour;
    }

    void Glow(Vector3 p, float size, Color32 tint, float strength, Brush kind = Brush.Mist)
    {
        var x = Vector3.right*size;
        var y = Vector3.up*(kind==Brush.Flare ? 1.36f*size : size);
        Quad(p-x-y,p-x+y,p+x+y,p+x-y,tint,strength,kind,
            kind==Brush.Mist ? 4 : kind==Brush.Flare ? -4 : -2);
    }

    void Thread(Vector3 a, Vector3 b, float width, Color32 tint, float alpha, int bias = 0)
    {
        var perpendicular = new Vector3(a.y-b.y,b.x-a.x,0).normalized*width;
        Quad(a-perpendicular,a+perpendicular,b+perpendicular,b-perpendicular,tint,alpha,Brush.Solid,bias);
    }

    float Heat(Vector3 p) => touching ? Clamp01(1-(finger-p).sqrMagnitude*64) : 0;

    void Rail(Ring wheel, bool[] lit)
    {
        var normal = facing*wheel.Normal;
        bool brass = wheel.Type==0, river = wheel.Type==2;
        int count = wheel.Count;
        float velocity = clock*wheel.Speed;
        for (int i=0;i<count;i++)
        {
            int index = wheel.Start+i;
            int other = wheel.Start+(i+1)%count;
            var a = view[index];
            var b = view[other];
            if (!lit[index])
            {
                if (!lit[other]) Thread(a,b,stroke*.60f,RGB(0xbfaeed),.044f);
                continue;
            }

            float u = (float)i/count;
            float phase = Tau*u;
            float front = Clamp01(.50f-.63f*a.z);
            float shimmer = .5f+.5f*Sin(3*phase+clock*.83f);
            float pulse = Repeat(wheel.Speed>0 ? velocity-u : u-velocity,1);
            float tail = Max(0,1-pulse/.114f);
            tail *= tail;
            float hot = Max(tail,Heat(a));
            float light = .53f+.36f*front+.11f*power;
            float size = stroke*(brass ? 1 : river ? .86f : .66f);
            int dark = brass ? Plum : Ink;
            Color32 tint = brass ? Tint(Peach,Sun,.16f+.68f*front+.16f*shimmer) :
                river ? Tint(Blue,Ice,.14f+.56f*front+.3f*shimmer) :
                Tint(Iris,Rose,.3f+.7f*shimmer);
            tint = Color32.Lerp(tint,RGB(river ? Ice : Sun),hot);
            var radial = a/wheel.Radius;
            bool line = lit[other];
            if (line)
            {
                // A bevel with real radial width, plus a hairline visible
                // even when the plane of the band turns edge on.
                float lip = brass ? .032f : river ? .018f : .011f;
                var r = radial*lip;
                var s = b*(lip/wheel.Radius);
                Quad(a-r,a+r,b+s,b-s,Tint(dark,brass ? Gold : Iris,.22f+.25f*front),
                    .94f,Brush.Solid,2);
                Thread(a,b,size*1.55f,RGB(dark),.78f,1);
                Thread(a,b,size*(.76f+.36f*hot),tint,light);
                if (brass)
                {
                    Thread(a+r,b+s,stroke*.38f,Tint(Gold,Sun,shimmer),light,-1);
                    if (i%5==0)
                    {
                        float reach = i%30==0 ? .122f : i%15==0 ? .088f : .057f;
                        Thread(a-r,a-radial*reach,stroke*(i%15==0 ? .65f : .40f),
                            RGB(i%15==0 ? Sun : Peach),light,-1);
                    }
                }
                else if (river)
                {
                    float h = .044f+.014f*Sin(phase*5);
                    Thread(a-radial*h,b-b*(h/wheel.Radius),stroke*.37f,
                        Tint(Iris,Jade,front),.35f+.42f*hot);
                }
            }
            else Glow(a,size*1.9f,tint,light,Brush.Pearl);
            // The luminous crest and every fragment of its wake are
            // properties of an already marked sample. Nothing flies over gaps.
            if (i%3==0 || hot>.5f)
                Glow(a,.077f+.047f*hot,tint,(.10f+.21f*hot)*(.65f+.35f*power));
            if (pulse<1f/count)
            {
                Glow(a,.13f,tint,.82f);
                Glow(a,.064f+.022f*power,RGB(river ? Ice : Sun),1,Brush.Flare);
                Glow(a,.022f+stroke*.5f,RGB(river ? Ice : Sun),1,Brush.Pearl);
            }
            if (i%(brass ? 45 : river ? 56 : 48)==0)
            {
                Glow(a,.062f,tint,.78f);
                Glow(a,stroke*1.24f+.012f,RGB(brass ? Ice : Sun),1,Brush.Pearl);
            }
            if (i%3!=0) continue;
            // Small grains stir on either side of the rail. The carrier
            // position itself is invariant under the dust clock.
            float seed = i*2.399963f+wheel.Type;
            float flutter = .5f+.5f*Sin(clock*(1.2f+.56f*Cos(seed))+seed);
            var dust = a+normal*(.108f*Sin(seed+clock*.55f))
                +radial*(.070f*Cos(3*seed+clock*.38f));
            float sparkle = flutter*flutter*(.4f+.6f*power);
            Glow(dust,.008f+stroke*.36f+.009f*sparkle,RGB(i%2==0 ? Gold : Ice),
                (.2f+.75f*sparkle)*(.56f+.44f*detail),Brush.Pearl);
            if (i%27==0) Glow(dust,.045f,RGB(i%2==0 ? Sun : Ice),sparkle,Brush.Flare);
        }
    }

    void Gem(Crystal stone, bool[] lit)
    {
        int baseIndex = stone.Start;
        bool primary = stone.Layers>2;
        var centre = (view[baseIndex]+view[baseIndex+1])*.5f;
        var key = new Vector3(-.46f,.63f,-.62f);
        float starSize = stone.Size;
        var gem = RGB(stone.Colour);
        for (int i=0;i<stone.Count;i++)
        {
            int k = baseIndex+i;
            if (!lit[k]) continue;
            var p = view[k];
            if (i<2)
            {
                // An off-centre, double-ended gemstone. Its fire is
                // attached to the actual front and back points.
                float glint = .62f+.18f*power+.2f*Sin(clock*2.1f+i);
                Glow(p,starSize*1.48f,gem,.51f+.32f*power);
                Glow(p,starSize*.68f,RGB(primary ? Gold : Ice),.72f);
                Glow(p,starSize*.51f,RGB(Sun),glint,Brush.Flare);
                Glow(p,starSize*.075f+stroke,RGB(primary ? Sun : Ice),1,Brush.Pearl);
            }
            else if (primary || detail>.22f)
                Glow(p,stroke*(.70f+Heat(p)),gem,.53f,Brush.Pearl);
        }
        for (int side=0;side<=1;side++)
        for (int i=0;i<stone.Rays;i++)
        {
            int last = stone.Vertex(side,stone.Layers,i);
            int edge = stone.Vertex(side,stone.Layers,i+1);
            if (side==0 && lit[last])
            {
                var point = view[last];
                if (lit[edge]) Thread(point,view[edge],stroke*.52f,RGB(primary ? Gold : Ice),.89f,-1);
                if (primary && i%4==0)
                {
                    Glow(point,.122f,RGB(Rose),.58f);
                    Glow(point,.061f,RGB(Sun),.91f,Brush.Flare);
                }
            }
            for (int j=1;j<=stone.Layers;j++)
            {
                int a = stone.Vertex(side,j-1,i), b = stone.Vertex(side,j,i);
                int c = stone.Vertex(side,j,i+1), d = stone.Vertex(side,j-1,i+1);
                if (!(lit[a] && lit[b] && lit[c] && lit[d])) continue;
                var normal = Vector3.Cross(view[b]-view[a],view[c]-view[a]).normalized;
                if (Vector3.Dot(normal,view[b]-centre)<0) normal = -normal;
                float diffuse = Clamp01(.44f+.56f*Vector3.Dot(normal,key));
                float fraction = j/(float)stone.Layers;
                float shine = Pow(diffuse,5)*(.54f+.46f*power);
                var low = Tint(Ink,stone.Colour,.21f+diffuse*.45f);
                var high = Tint(stone.Colour,primary ? Sun : Ice,.12f+shine*.85f);
                var tint = Color32.Lerp(low,high,Clamp01((i%2==0 ? .11f : .55f)+
                    .68f*diffuse-.20f*fraction));
                Quad(view[a],view[b],view[c],view[d],tint,.97f);
                if (i%2==0)
                    Thread(view[a],view[b],stroke*(primary ? .54f : .34f),
                        RGB(primary ? Sun : Ice),.42f+.54f*diffuse,-1);
            }
        }
    }

    // A short-lived wake sampled in world coordinates. Even when the globe
    // moves away the arc remains where the committed fingertip actually went.
    readonly Vector3[] trail=new Vector3[72];
    readonly float[] birth=new float[72];
    int end, length;
    float age;
    public void Trace(Vector3 tip,bool emitting,float dt)
    {
        age+=dt;
        if (!emitting) return;
        if(length>0 && (tip-trail[end]).sqrMagnitude<.000009f) return;
        end=(end+1)%trail.Length;
        trail[end]=tip;
        birth[end]=age;
        length=Min(length+1,trail.Length);
    }
    void Wake(Quaternion inverse,Vector3 centre,float radius)
    {
        inWake=true;
        int k=end;
        for(int i=0;i<length;i++)
        {
            float t=age-birth[k];
            if(t>.78f) break;
            float a=1-t/.78f, u=t*t;
            int j=(k+trail.Length-1)%trail.Length;
            var p=inverse*(trail[k]-centre)/radius;
            var tint=Tint(0xdd5bff,0xffd985,a);
            if(i+1<length && birth[k]-birth[j]<.105f && (trail[k]-trail[j]).sqrMagnitude<.0025f)
            {
                var q=inverse*(trail[j]-centre)/radius;
                Thread(p,q,(.0022f+.004f*a)/radius,tint,.70f*a);
                Thread(p,q,.0025f/radius,RGB(0xfff4cd),a);
            }
            float phase=k*2.4f;
            var dust=p+(new Vector3(Sin(phase)*.043f,.063f+Cos(phase)*.05f,0)*u)/radius;
            Glow(dust,.026f/radius,tint,.39f*a);
            Glow(dust,(k%4==0?.012f:.0045f)/radius,RGB(0xffedbb),a,k%4==0?Brush.Flare:Brush.Pearl);
            if(i==0)
            {
                Glow(p,.066f/radius,RGB(0xff8d44),.9f*a);
                Glow(p,.035f/radius,RGB(0xffeda0),a,Brush.Flare);
            }
            k=j;
        }
        inWake=false;
    }

    public void Present(Camera cam, Vector3 centre, float radius, Quaternion rotation,
        bool[] lit, Vector3 tip, bool active, float energy, float visibility, float dt)
    {
        if (disposed || !cam || !(radius>.0001f) || !(visibility>.001f) ||
            lit==null || lit.Length!=Points.Length)
        { Hide(); return; }
        if (!root) Build();
        if (!root) return;

        var cameraPose = cam.transform.rotation;
        var inverse = Quaternion.Inverse(cameraPose);
        facing = inverse*rotation;
        root.transform.SetPositionAndRotation(centre,cameraPose);
        root.transform.localScale = Vector3.one*radius;
        finger = inverse*(tip-centre)/radius;
        touching = active && finger.sqrMagnitude<1.32f;
        clock += Clamp(dt,0,.10f);
        power = Clamp01(energy);
        opacity = Clamp01(visibility);
        float pixels = Abs(cam.WorldToScreenPoint(centre+cam.transform.right*radius).x-
            cam.WorldToScreenPoint(centre).x);
        stroke = Clamp(.86f/Max(1,pixels),.010f,.028f);
        detail = InverseLerp(29,105,pixels);

        count = 0;
        Array.Clear(heads,0,heads.Length);
        for (int i=0;i<Points.Length;i++) view[i] = facing*Points[i];
        foreach (var ring in rings) Rail(ring,lit);
        foreach (var crystal in stones) Gem(crystal,lit);
        Wake(inverse,centre,radius);
        Upload();
        if (!root.activeSelf) root.SetActive(true);
    }

    void Upload()
    {
        int t = 0;
        for (int i=heads.Length-1;i>=0;i--)
        for (int link=heads[i];link!=0;link=next[link-1])
        {
            int a = (link-1)*4;
            triangles[t++] = a; triangles[t++] = a+1; triangles[t++] = a+2;
            triangles[t++] = a; triangles[t++] = a+2; triangles[t++] = a+3;
        }
        int n = count*4;
        mesh.Clear();
        mesh.SetVertices(vertices,0,n);
        mesh.SetUVs(0,uv,0,n);
        mesh.SetColors(colours,0,n);
        mesh.SetTriangles(triangles,0,t,0);
    }

    public void Hide()
    {
        length=0;
        if (root && root.activeSelf) root.SetActive(false);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Hide();
        Release(root);
        Release(mesh);
        Release(material);
        Release(atlas);
    }

    static void Release(Object item)
    {
        if (!item) return;
        if (Application.isPlaying) Object.Destroy(item);
        else Object.DestroyImmediate(item);
    }
}
#endif
