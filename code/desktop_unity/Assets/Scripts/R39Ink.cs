#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static UnityEngine.Mathf;

// World-axis targets in metres. Only the camera-facing brush quads rotate.
// No stroke cursor or reveal state: the caller owns every contact decision.
internal sealed class R39Ink : IDisposable
{
    const float Mm = .001f;
    const HideFlags Temporary = HideFlags.HideAndDontSave;
    const int Gold = 0xffc15c, Light = 0xffefad, Peach = 0xffbfa1, Amber = 0xff933b;
    const int Pink = 0xff659f, Rose = 0xf472c3, Blue = 0x679dff, Ice = 0x83edff;
    enum Brush { Line, Glow, Glint }

    readonly struct Mark
    {
        public readonly Color32 Colour;
        public readonly float Weight;
        public readonly bool Jewel;
        public Mark(Color32 colour, float weight, bool jewel)
        { Colour = colour; Weight = weight; Jewel = jewel; }
    }

    static Color32 RGB(int c) => new((byte)(c >> 16),(byte)(c >> 8),(byte)c,255);

    // Flat artwork is specified in mm. Sample each curve at nearly constant
    // distances so corners and joins do not create piles of contact targets.
    sealed class Drawing
    {
        public readonly List<Vector3> Positions = new(720);
        public readonly List<Mark> Marks = new(720);
        readonly bool moon;
        readonly Vector2[] curve = new Vector2[33];
        readonly float[] arc = new float[33];

        public Drawing(bool alternate)
        {
            moon = alternate;
            if (moon) Crescent();
            else Butterfly();
        }

        void Point(Vector2 p, Color32 tint, float weight, bool jewel = false)
        {
            float depth = moon ? .045f*p.x : 3f-.085f*Abs(p.x);
            var v = new Vector3(p.x,p.y,depth)*Mm;
            for (int i=Positions.Count-1;i>=0;i--)
                if ((Positions[i]-v).sqrMagnitude < .0013f*.0013f) return;
            Positions.Add(v);
            Marks.Add(new Mark(tint,weight,jewel));
        }

        void Gem(float x, float y, int tint, float weight = 1.2f) =>
            Point(new Vector2(x,y),RGB(tint),weight,true);

        void Curve(Vector2 a, Vector2 b, Vector2 c, Vector2 d, int first, int last, float weight)
        {
            curve[0] = a;
            for (int i=1;i<=32;i++)
            {
                float u = i/32f, v = 1-u;
                curve[i] = a*(v*v*v)+b*(3*u*v*v)+c*(3*u*u*v)+d*(u*u*u);
                arc[i] = arc[i-1]+(curve[i]-curve[i-1]).magnitude;
            }
            int count = Max(1,CeilToInt(arc[32]/3f));
            for (int i=0,k=1;i<=count;i++)
            {
                float fraction = (float)i/count;
                float distance = arc[32]*fraction;
                while (k<32 && arc[k]<distance) k++;
                var p = Vector2.Lerp(curve[k-1],curve[k],InverseLerp(arc[k-1],arc[k],distance));
                Point(p,Color32.Lerp(RGB(first),RGB(last),fraction),weight);
            }
        }

        void Butterfly()
        {
            Gem(0,18,Light,1.42f);
            Gem(0,-5,Ice,1.28f);
            for (int s=-1;s<=1;s+=2)
            {
                Vector2 P(float x,float y) => new(s*x,y);
                Gem(s*23,51,Gold,.86f);
                Gem(s*109,98,Light);
                Gem(s*52,-100,Ice,1.05f);
                Gem(s*44,-28,Ice,1.12f);
                // Swept forewing, notched hindwing and long swallowtail.
                Curve(P(5,6),P(30,61),P(84,100),P(109,98),Peach,Gold,1.04f);
                Curve(P(109,98),P(122,96),P(120,52),P(104,40),Gold,Pink,1.04f);
                Curve(P(104,40),P(110,19),P(87,0),P(58,-4),Pink,Rose,1.04f);
                Curve(P(58,-4),P(87,-7),P(95,-39),P(67,-60),Rose,Ice,1);
                Curve(P(67,-60),P(63,-78),P(64,-90),P(52,-100),Ice,Blue,1);
                Curve(P(52,-100),P(56,-66),P(30,-78),P(16,-42),Blue,Ice,1);
                Curve(P(16,-42),P(10,-28),P(8,-11),P(5,-7),Ice,Gold,1);
                // Leave air between the outline, the veins and the eyespot.
                Curve(P(6,-4),P(24,1),P(39,2),P(58,-4),Gold,Rose,.70f);
                Curve(P(18,15),P(36,47),P(71,70),P(96,78),Pink,Peach,.76f);
                Curve(P(96,78),P(88,36),P(55,26),P(18,15),Peach,Pink,.76f);
                Curve(P(51,29),P(80,23),P(86,32),P(104,40),Rose,Gold,.68f);
                Curve(P(22,-15),P(53,-8),P(67,-22),P(59,-36),Pink,Gold,.76f);
                Curve(P(59,-36),P(52,-50),P(32,-43),P(22,-15),Gold,Pink,.76f);
                Curve(P(4,22),P(8,35),P(13,50),P(23,51),Gold,Peach,.67f);
                Curve(P(0,18),P(6,4),P(2,-16),P(0,-38),Gold,Peach,1.06f);
            }
        }

        void Crescent()
        {
            Gem(-6,98,Light);
            Gem(72,-41,Peach);
            Gem(-93,-10,Light,1.55f);
            Gem(53,26,Light,1.46f);
            // Open crescent and a single inset enamel seam.
            Curve(new(-6,98),new(-69,104),new(-117,58),new(-117,0),Gold,Ice,1.12f);
            Curve(new(-117,0),new(-117,-55),new(-73,-99),new(-18,-99),Ice,Blue,1.12f);
            Curve(new(-18,-99),new(24,-99),new(58,-75),new(72,-41),Blue,Rose,1.12f);
            Curve(new(72,-41),new(19,-78),new(-57,-43),new(-57,30),Gold,Ice,1.05f);
            Curve(new(-57,30),new(-57,59),new(-35,85),new(-6,98),Ice,Gold,1.05f);
            Curve(new(-33,84),new(-77,70),new(-97,32),new(-93,-10),Rose,Blue,.72f);
            Curve(new(-93,-10),new(-88,-63),new(-26,-95),new(41,-65),Blue,Rose,.72f);

            var centre = new Vector2(53,26);
            Vector2 Corner(int i)
            {
                float a = i*PI/5+.08f;
                return centre + new Vector2(Sin(a),Cos(a))*(i%2==0 ? 48 : 22);
            }
            for (int i=0;i<10;i++)
            {
                var a = Corner(i);
                var b = Corner(i+1);
                bool valley = i%2==1;
                Curve(a,a,b,b,valley ? Amber : Light,valley ? Light : Amber,1.03f);
                if (valley) Curve(a,a,centre,centre,Amber,Rose,.63f);
            }
            // A smaller four-point satellite on the open side.
            for (int s=-1;s<=1;s+=2)
            for (int t=-1;t<=1;t+=2)
                Curve(new(106+11*s,-17),new(106,-17),new(106,-17),new(106,-17+16*t),Ice,Ice,.79f);
        }
    }

    public static Vector3[] Outline(bool alternate) => new Drawing(alternate).Positions.ToArray();
    public Vector3[] Points { get; }
    readonly Mark[] marks;
    readonly Color32 edge;
    public R39Ink(bool alternate)
    {
        var drawing = new Drawing(alternate);
        Points = drawing.Positions.ToArray();
        marks = drawing.Marks.ToArray();
        edge = RGB(alternate ? 0x202156 : 0x501343);
    }

    GameObject root;
    Texture2D atlas;
    Material material;
    Mesh mesh;
    Vector3[] vertices;
    Vector2[] uv;
    Color32[] colours;
    int[] indices;
    int count;
    Vector3 right, up;
    bool disposed;

    void Build()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) return;
        try
        {
            // A halo, a dark edge, a coloured core and at most one glint
            // per mark. Three additional stamps suffice for the fingertip.
            int capacity = Points.Length*4+3;
            vertices = new Vector3[capacity*4];
            colours = new Color32[vertices.Length];
            uv = new Vector2[vertices.Length];
            indices = new int[capacity*6];
            for (int i=0;i<capacity;i++)
            {
                int q = i*6, v = i*4;
                indices[q] = v; indices[q+1] = v+1; indices[q+2] = v+2;
                indices[q+3] = v; indices[q+4] = v+2; indices[q+5] = v+3;
            }
            BuildBrushes();
            material = new Material(shader) { hideFlags=Temporary, mainTexture=atlas, renderQueue=3090 };
            mesh = new Mesh { name="R39 ink", hideFlags=Temporary };
            mesh.MarkDynamic();
            root = new GameObject("R39 星墨") { layer=FuXuan3DDefaults.ModelLayer, hideFlags=Temporary };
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

    void BuildBrushes()
    {
        const int n = 48;
        atlas = new Texture2D(3*n,n,TextureFormat.RGBA32,false)
            { hideFlags=Temporary, wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear };
        var pixels = new Color32[3*n*n];
        for (int j=0;j<n;j++)
        for (int i=0;i<n;i++)
        {
            float x = Abs(i-23.5f)/23, y = Abs(j-23.5f)/23;
            float r = Sqrt(x*x+y*y);
            float falloff = Max(0,1-r);
            void Mask(Brush brush, float alpha) => pixels[3*n*j+(int)brush*n+i] =
                new Color32(255,255,255,(byte)(255*Clamp01(alpha)));
            Mask(Brush.Line,1-SmoothStep(0,1,InverseLerp(.34f,1,r)));
            Mask(Brush.Glow,falloff*falloff);
            Mask(Brush.Glint,(1.12f-Sqrt(x)-Sqrt(y))*5*Clamp01(6*falloff));
        }
        atlas.SetPixels32(pixels);
        atlas.Apply(false,true);
    }

    float opacity, flash;
    Vector3 contact;
    void Stamp(Vector3 p, float radius, Color32 tint, float alpha, Brush brush)
    {
        int v = count++*4;
        var dx = right*radius;
        var dy = up*(brush == Brush.Glint ? 1.32f*radius : radius);
        vertices[v] = p-dx-dy;
        vertices[v+1] = p-dx+dy;
        vertices[v+2] = p+dx+dy;
        vertices[v+3] = p+dx-dy;
        float a = (int)brush/3f, b = a+1/3f;
        uv[v] = new Vector2(a,0);
        uv[v+1] = new Vector2(a,1);
        uv[v+2] = new Vector2(b,1);
        uv[v+3] = new Vector2(b,0);
        tint.a = (byte)(255*alpha*opacity);
        colours[v] = colours[v+1] = colours[v+2] = colours[v+3] = tint;
    }

    public void Present(Camera cam, Vector3 centre, bool[] lit, Vector3 tip, bool active, float dt, float visibility)
    {
        if (disposed || !cam || lit == null || lit.Length != Points.Length)
        { Hide(); return; }
        if (!root) Build();
        if (!root) return;
        opacity=Clamp01(visibility);
        root.transform.position = centre;
        right = cam.transform.right*Mm;
        up = cam.transform.up*Mm;
        count = 0;
        // Separate passes prevent nearby halos from washing out fine veins.
        // Unmarked regions have only a faint, cool outline, never jewels.
        for (int i=0;i<marks.Length;i++)
        {
            var m = marks[i];
            if (lit[i]) Stamp(Points[i],18*m.Weight,m.Colour,m.Jewel ? .56f : .13f,Brush.Glow);
            else if (m.Weight >= 1 && !m.Jewel)
                Stamp(Points[i],3.9f,RGB(0xc3bcf2),.068f,Brush.Line);
        }
        for (int i=0;i<marks.Length;i++)
            if (lit[i]) Stamp(Points[i],7.2f*marks[i].Weight,edge,.78f,Brush.Line);
        for (int i=0;i<marks.Length;i++)
        {
            if (!lit[i]) continue;
            var m = marks[i];
            Stamp(Points[i],Max(3.65f,4.65f*m.Weight),m.Colour,1,Brush.Line);
        }
        for (int i=0;i<marks.Length;i++)
            if (lit[i] && marks[i].Jewel)
                Stamp(Points[i],10.5f*marks[i].Weight,RGB(0xfff4cf),.94f,Brush.Glint);

        // Only the last actual hit can leave a short afterglow.
        if (active) { contact=tip-centre; flash=1; }
        else flash=MoveTowards(flash,0,dt*6);
        if (flash>0)
        {
            Stamp(contact,31,RGB(0xff9c40),.82f*flash,Brush.Glow);
            Stamp(contact,22,RGB(0xffd469),flash,Brush.Glint);
            Stamp(contact,6,RGB(0xfff5d5),flash,Brush.Line);
        }
        int size = count*4;
        mesh.Clear();
        mesh.SetVertices(vertices,0,size);
        mesh.SetUVs(0,uv,0,size);
        mesh.SetColors(colours,0,size);
        mesh.SetTriangles(indices,0,count*6,0);
        if (!root.activeSelf) root.SetActive(true);
    }

    public void Hide()
    {
        flash=0;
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
