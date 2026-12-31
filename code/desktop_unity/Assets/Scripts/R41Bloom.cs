#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static UnityEngine.Mathf;

// A rigid, open flower. The petal mesh is denser than the contact lattice,
// but every rendered patch must have its own painted corners. Details are
// point identities in the flower frame, independent of camera and energy.
internal sealed partial class R41Bloom : IDisposable
{
    const float Tau = 2*PI;
    const HideFlags Temporary = HideFlags.HideAndDontSave;
    const int Gold = 0xffbe55, Sun = 0xffefaf, Ice = 0x99fcff, Rose = 0xff7fbb;
    const int Ink = 0x361649;
    enum Brush { Solid, Pearl, Mist, Flare }

    Action<bool[], Vector3> paint;
    public Vector3[] Points { get; }
    public Vector3[] Details { get; }
    readonly Vector3[] view;
    static Color32 RGB(int c) => new((byte)(c>>16),(byte)(c>>8),(byte)c,255);
    static Color32 Tint(int a, int b, float t) => Color32.Lerp(RGB(a),RGB(b),t);

    const int Rows = 10, Columns = 4;
    const int Samples = (2*Rows+1)*(2*Columns+1);
    static int Node(int row, int col) => row*(2*Columns+1)+col;
    static readonly Quaternion Axis = Quaternion.Euler(-27,0,0);
    static readonly Quaternion Tilt = Quaternion.AngleAxis(-4,Vector3.forward)*Axis;
    static readonly int[] Base = { 0x211950, 0x501559, 0x8d2255 };
    static readonly int[] Veil = { 0x5167da, 0xe44a9e, 0xff786d };
    static readonly int[] Rim = { Ice, 0xffc9e0, 0xffde91 };

    sealed class Petal
    {
        public int First, Layer;
        public float Phase;
        public readonly Vector3[] Surface = new Vector3[Samples];
        public readonly Vector3[] Normal = new Vector3[Samples];
        public readonly Color32[] Tint = new Color32[Samples];
        // Rows at the two ends each converge to a single contact target.
        public int Sample(int row,int col) => row==0 ? First :
            row==Rows ? First+1+(Rows-1)*(Columns+1) : First+1+(row-1)*(Columns+1)+col;
    }
    readonly List<Petal> petals = new(17);
    readonly Vector3[] silk = new Vector3[Samples];
    readonly Color32[] colour = new Color32[Samples];
    readonly int stamens, companions, pendant, drop;

    public R41Bloom()
    {
        var points = new List<Vector3>(950);
        var details = new List<Vector3>(10);
        // The three whorls differ in opening, cupping, twist and silhouette.
        for (int layer=0;layer<3;layer++)
        {
            int blades = layer==0 ? 7 : layer==1 ? 6 : 4;
            for (int i=0;i<blades;i++)
            {
                var petal = new Petal { First=points.Count, Layer=layer, Phase=2.44f*i+1.4f*layer };
                petals.Add(petal);
                Sculpt(petal,Tau*i/blades, i);
                for (int r=0;r<=Rows;r++)
                for (int c=0;c<=Columns;c++)
                    if (c==0 || r!=0 && r!=Rows)
                        points.Add(petal.Surface[Node(2*r,2*c)]);
                if (layer==0 && i%2==0 || layer==1 && (i==1 || i==4))
                    details.Add(points[petal.Sample(Rows,0)]);
            }
        }

        stamens = points.Count;
        for (int i=0;i<10;i++)
        for (int j=1;j<=9;j++)
        {
            float t = j/9f;
            float angle = Tau*i/9+.18f+.42f*t;
            float span = i==9 ? 0 : .177f+.044f*Cos(2.44f*i);
            float reach = t*span+(i==9 ? .012f : .041f)*Sin(PI*t);
            float top = i==9 ? .711f : .355f+.086f*Sin(2.47f*i);
            var p = new Vector3(reach*Cos(angle),Lerp(-.19f,top,t),reach*Sin(angle));
            if (i==9) p.x += .062f*t*t;
            points.Add(Tilt*p);
        }
        details.Add(points[points.Count-1]);

        // Two sparse sprays of starlight and a dew drop below the calyx.
        companions = points.Count;
        for (int side=-1;side<=1;side+=2)
        {
            for (int j=0;j<=12;j++)
            {
                float t = j/12f;
                points.Add(Tilt*new Vector3(side*(.769f+.063f*Sin(PI*t)-.09f*t),
                    .19f+t*(side<0 ? .463f : .336f),side*.045f+.14f*Sin(PI*t)));
            }
            details.Add(points[points.Count-1]);
        }
        pendant = points.Count;
        for (int j=0;j<=14;j++)
        {
            float t = j/14f;
            points.Add(Tilt*new Vector3(.11f*Sin(PI*t),-.36f-.535f*t,-.043f*Sin(Tau*t)));
        }
        details.Add(points[points.Count-1]);
        drop = points.Count;
        for (int i=0;i<4;i++)
        {
            float a = i*PI*.5f+.36f;
            points.Add(points[pendant+12]+Tilt*new Vector3(.048f*Cos(a),0,.048f*Sin(a)));
        }
        Points = points.ToArray();
        Details = details.ToArray();
        view = new Vector3[Points.Length];
    }

    static void Sculpt(Petal petal, float azimuth, int i)
    {
        int k = petal.Layer;
        float Shape(float outer,float middle,float inner) => k==0 ? outer : k==1 ? middle : inner;
        float twist = Sin(petal.Phase);
        float length = Shape(.905f,.675f,.392f)+.024f*twist;
        float top = Shape(.017f,.377f,.517f)+Shape(.09f,.072f,.045f)*Cos(2.1f*i+.8f);
        for (int r=0;r<=Rows*2;r++)
        {
            float t = r/(2f*Rows);
            float belly = r==Rows*2 ? 0 : Sin(PI*t);
            float width = Pow(belly,.84f)*(1.17f-.43f*t);
            float angle = azimuth+Shape(.215f,.58f,.135f)+.065f*twist*belly+.073f*t*t;
            var ray = Tilt*new Vector3(Cos(angle),0,Sin(angle));
            var across = Tilt*new Vector3(-Sin(angle),0,Cos(angle));
            float f = Pow(t,.85f);
            var hue = f<.61f ? Tint(Base[k],Veil[k],f/.61f) : Tint(Veil[k],Rim[k],(f-.61f)/.39f);
            for (int c=0;c<=Columns*2;c++)
            {
                float v = c/(float)Columns-1;
                float radial = Lerp(.068f,length,t+Shape(.046f,.089f,.067f)*belly)
                    -Shape(.022f,.064f,.071f)*width*v*v;
                float y = Lerp(-.345f+.043f*k,top,t)-Shape(.117f,.115f,.051f)*belly
                    -Shape(.079f,.012f,0)*Sin(Tau*t)
                    +width*(Shape(.103f,.066f,.026f)*v*v+(.016f+.012f*twist)*v);
                int n = Node(r,c);
                petal.Surface[n] = radial*ray+y*(Tilt*Vector3.up)+v*width*Shape(.235f,.204f,.15f)*across;
                petal.Tint[n] = Color32.Lerp(hue,RGB(Rim[k]),.21f*Abs(v*v*v));
            }
        }
        for (int r=0;r<=Rows*2;r++)
        for (int c=0;c<=Columns*2;c++)
        {
            int u = Clamp(r,1,Rows*2-1);
            var along = petal.Surface[Node(u+1,c)]-petal.Surface[Node(u-1,c)];
            var width = petal.Surface[Node(u,Min(c+1,Columns*2))]-petal.Surface[Node(u,Max(c-1,0))];
            petal.Normal[Node(r,c)] = Vector3.Cross(along,width).normalized;
        }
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
            // Four silk subpatches per cell, three veins, borders, then
            // lit pollen, dust and the bounded history of the fingertip.
            int capacity = 12000;
            next = new int[capacity];
            vertices = new Vector3[4*capacity];
            uv = new Vector2[vertices.Length];
            colours = new Color32[vertices.Length];
            triangles = new int[6*capacity];
            BuildAtlas();
            material = new Material(shader) { hideFlags=Temporary, mainTexture=atlas, renderQueue=3090 };
            mesh = new Mesh { name="R41 星莲", hideFlags=Temporary };
            mesh.MarkDynamic();
            root = new GameObject("R41 星莲") { hideFlags=Temporary, layer=FuXuan3DDefaults.ModelLayer };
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

    void Panel(int a, int b, int c, int d, float alpha)
    {
        int before = count;
        Quad(silk[a],silk[b],silk[c],silk[d],colour[a],alpha);
        if (count==before) return;
        int v = 4*before;
        // Interpolate the pigment across the blade, including its folded lip.
        byte opacityByte = colours[v].a;
        colours[v+1] = colour[b]; colours[v+1].a = opacityByte;
        colours[v+2] = colour[c]; colours[v+2].a = opacityByte;
        colours[v+3] = colour[d]; colours[v+3].a = opacityByte;
    }

    void Blade(Petal petal, bool[] lit, Vector3 light)
    {
        int k = petal.Layer;
        var edge = RGB(Rim[k]);
        float shine = .48f+.52f*power;
        for (int r=0;r<=Rows*2;r++)
        {
            float phase = .5f+.5f*Cos(.32f*r-clock*1.7f+petal.Phase);
            float glint = phase*phase*phase*phase*phase*shine;
            for (int c=0;c<=Columns*2;c++)
            {
                int n = Node(r,c);
                var p = silk[n] = facing*petal.Surface[n];
                float incidence = Abs(Vector3.Dot(light,petal.Normal[n]));
                float lift = incidence*incidence*(.16f+.23f*glint)+Heat(p)*.72f;
                var baseTint = Color32.Lerp(petal.Tint[n],RGB(Ink),Clamp01(.17f+.22f*p.z-.15f*incidence));
                colour[n] = Color32.Lerp(baseTint,edge,lift);
            }
        }
        for (int r=0;r<Rows;r++)
        for (int c=0;c<=Columns;c++)
        {
            int a = petal.Sample(r,c), b = petal.Sample(r+1,c);
            bool border = c==0 || c==Columns;
            if (lit[a] && lit[b])
            {
                for (int m=0;m<2;m++)
                {
                    int n = Node(2*r+m,2*c);
                    var p = silk[n];
                    var q = silk[n+2*Columns+1];
                    if (border)
                    {
                        float brightness = .73f-.19f*p.z+.13f*power;
                        Thread(p,q,stroke*1.08f,RGB(Ink),.57f,-1);
                        Thread(p,q,stroke*.54f,edge,brightness,-2);
                    }
                    else if (c==2 || detail>.16f)
                    {
                        float strength = c==2 ? .31f : .16f*detail;
                        Thread(p,q,stroke*(c==2 ? .37f : .23f),edge,strength,-1);
                    }
                }
            }
            if (c==Columns || !lit[a] || !lit[b] ||
                !lit[petal.Sample(r,c+1)] || !lit[petal.Sample(r+1,c+1)]) continue;
            for (int u=2*r;u<2*r+2;u++)
            for (int v=2*c;v<2*c+2;v++)
            {
                int n = Node(u,v);
                float alpha = .70f-.13f*silk[n].z+.04f*k;
                Panel(n,n+1,Node(u+1,v+1),Node(u+1,v),alpha);
            }
        }

        for (int r=0;r<=Rows;r++)
        for (int c=0;c<=Columns;c++)
        {
            if ((r==0 || r==Rows) && c!=0) continue;
            int index = petal.Sample(r,c);
            if (!lit[index]) continue;
            var p = view[index];
            bool sparse = r==0 || !lit[petal.Sample(r-1,c)] || r<Rows && !lit[petal.Sample(r+1,c)];
            float he = Heat(p);
            if (sparse || he>.01f)
            {
                Glow(p,.078f,edge,.24f+he*.46f);
                Glow(p,stroke*1.18f,edge,.85f,Brush.Pearl);
            }
            if (r==Rows)
            {
                float bright = .73f+.22f*Sin(petal.Phase+clock*1.92f);
                Glow(p,.112f,edge,bright*shine);
                Glow(p,.014f+stroke*.64f,RGB(Sun),bright,Brush.Pearl);
                if (k==1) Glow(p,.043f,RGB(Sun),bright,Brush.Flare);
            }
            if (r==0 || r==Rows || (r+2*c)%4!=0 || detail<.08f) continue;
            // Reflections travel along the already painted veins, with a
            // short dust wisp drifting a few millimetres above each vein.
            float phase = petal.Phase+1.1f*r+.53f*c;
            float flow = .5f+.5f*Sin(clock*1.70f-phase);
            float alpha = detail*flow*flow*shine;
            var normal = facing*petal.Normal[Node(2*r,2*c)];
            var dust = p+normal*(.043f+.036f*Cos(phase+clock*.67f));
            Glow(dust,.012f+.007f*flow,RGB(c%2==0 ? Sun : Ice),alpha,Brush.Pearl);
            if (c==2) Glow(dust,.058f,edge,.63f*alpha);
        }
    }

    void LightSeed(Vector3 p, int tint, float radius, float pulse)
    {
        float hot = Heat(p);
        Glow(p,radius*2.16f,RGB(tint),.49f+.21f*power+.25f*hot);
        Glow(p,radius*.96f,RGB(tint),.72f+.21f*pulse);
        Glow(p,radius*(.76f+.26f*pulse),RGB(Sun),.96f,Brush.Flare);
        Glow(p,radius*.20f+stroke*.24f,RGB(0xfff3ca),1,Brush.Pearl);
    }

    void Pollen(bool[] lit)
    {
        for (int i=0;i<10;i++)
        {
            bool centre = i==9;
            for (int j=0;j<9;j++)
            {
                int n = stamens+9*i+j;
                if (!lit[n]) continue;
                var p = view[n];
                if (j>0 && lit[n-1])
                {
                    Thread(view[n-1],p,stroke*(centre ? .68f : .41f),Tint(Rose,Gold,j/8f),.9f);
                    if (centre) Glow(p,.12f,RGB(Gold),.31f);
                }
                else Glow(p,stroke*1.2f,RGB(Gold),.82f,Brush.Pearl);
                if (j!=8) continue;
                float pulse = .5f+.5f*Sin(clock*2.1f+i*2.4f);
                if (centre) LightSeed(p,Gold,.137f,pulse);
                else
                {
                    Glow(p,.106f,RGB(Gold),.57f+.26f*pulse);
                    Glow(p,.023f+stroke*.38f,RGB(Sun),1,Brush.Pearl);
                    Glow(p,.047f,RGB(Sun),.78f*pulse,Brush.Flare);
                }
            }
        }
    }

    void Filament(bool[] lit, int start, int last, int tint)
    {
        for (int j=0;j<=last;j++)
        {
            int i = start+j;
            if (!lit[i]) continue;
            var p = view[i];
            float light = .5f+.5f*Sin(clock*1.8f-.46f*j+start);
            if (j>0 && lit[i-1])
                Thread(view[i-1],p,stroke*.28f,RGB(tint),.35f+.21f*light);
            if (j==last) LightSeed(p,tint,last==12 ? .085f : .054f,light);
            else
            {
                Glow(p,stroke*(j%3==0 ? 1.07f : .63f),RGB(j%3==0 ? Sun : tint),.54f+.42f*light,Brush.Pearl);
                if (j%3==0) Glow(p,.064f,RGB(tint),light*.52f);
            }
        }
    }

    void Dew(bool[] lit)
    {
        int neck = pendant+11, foot = pendant+14;
        for (int j=0;j<4;j++)
        {
            int i = drop+j, nextCorner = drop+(j+1)%4;
            if (!lit[i]) continue;
            var p = view[i];
            Glow(p,.014f,RGB(Ice),.92f,Brush.Pearl);
            if (lit[neck]) Thread(p,view[neck],stroke*.38f,RGB(Sun),.79f,-1);
            if (lit[foot]) Thread(p,view[foot],stroke*.39f,RGB(Ice),.85f,-1);
            if (lit[neck] && lit[foot] && lit[nextCorner])
                Quad(view[neck],p,view[foot],view[nextCorner],Tint(0x4552c8,Ice,j*.28f),.81f);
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
        if(field!=null)
        {
            airCamera=cam;airCentre=centre;airView=inverse;airRadius=radius;
        }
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
        var light = Quaternion.Inverse(facing)*new Vector3(-.47f,.72f,-.51f);
        if(paint!=null) paint(lit,light);
        else
        {
            foreach (var petal in petals) Blade(petal,lit,light);
            Pollen(lit);
            Filament(lit,companions,12,Ice);
            Filament(lit,companions+13,12,Rose);
            Filament(lit,pendant,14,Ice);
            Dew(lit);
        }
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
        field?.Dispose();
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
