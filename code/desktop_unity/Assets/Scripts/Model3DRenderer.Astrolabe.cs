#if UNITY_EDITOR || FX_DAILY
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using FuXuanPet.Core.M4;

// The visible heart is the simulated M18 core. The larger orrery has no
// collider. Its planes hang between the current palm, eye and stellar motion.
internal sealed partial class AstralView : System.IDisposable
{
    const float Tau = Mathf.PI * 2;
    static readonly Color32 Gold = new Color32(255,210,126,242);
    static readonly Color32 Cream = new Color32(255,248,211,255);
    static readonly Color32 Pink = new Color32(255,139,204,220);
    static readonly Color32 Violet = new Color32(154,109,255,198);
    static readonly Color32 Ink = new Color32(84,32,105,245);
    readonly List<Vector3> points = new List<Vector3>(2500);
    readonly List<int> indices = new List<int>(4200);
    readonly List<Color32> colours = new List<Color32>(2500);
    GameObject node;
    Mesh mesh;
    Material material;
    float phase, open, glint, reach, aperture, overlap;
    int lead;
    Vector3 normal = Vector3.up;
    Vector3 axis = Vector3.right;
    public bool Ready => node;

    public AstralView()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) return;
        const HideFlags flags = HideFlags.HideAndDontSave;
        node = new GameObject("Heavenly meridians") { layer = FuXuan3DDefaults.ModelLayer, hideFlags = flags };
        mesh = new Mesh { name = "Moving armillary", hideFlags = flags };
        mesh.MarkDynamic();
        node.AddComponent<MeshFilter>().sharedMesh = mesh;
        material = new Material(shader) { mainTexture = Texture2D.whiteTexture, hideFlags = flags };
        var renderer = node.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    static Color32 Fade(Color32 c, float k)
    {
        c.a = (byte)Mathf.RoundToInt(c.a * Mathf.Clamp01(k));
        return c;
    }

    int Point(Vector3 p, Color32 c)
    {
        points.Add(p);
        colours.Add(c);
        return points.Count - 1;
    }

    void Face(int a, int b, int c)
    {
        indices.Add(a); indices.Add(b); indices.Add(c);
    }

    void Halo(Vector3 p, float r, Color32 colour)
    {
        int center = Point(p, colour);
        for (int i = 0; i <= 14; i++)
        {
            float a = i * Tau / 14;
            int n = Point(p + r * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0), Fade(colour,0));
            if (i > 0) Face(center,n-1,n);
        }
    }

    void Star(Vector3 p, float r, float aspect, float rot, Color32 edge, Color32 heart, float notch)
    {
        int center = Point(p + Vector3.back * (.23f * r), heart);
        float ca = Mathf.Cos(rot), sa = Mathf.Sin(rot);
        for (int i = 0; i <= 8; i++)
        {
            float a = i * Tau / 8;
            float k = (i & 1) == 0 ? r : r * notch;
            float x = Mathf.Cos(a) * aspect, y = Mathf.Sin(a);
            int n = Point(p + k * new Vector3(ca*x - sa*y, sa*x + ca*y, 0), edge);
            if (i > 0) Face(center,n-1,n);
        }
    }

    // A constant apparent line width, with the actual depth of each sample.
    void Ribbon(Vector3 a, Vector3 b, float w, Color32 first, Color32 last)
    {
        Vector3 d = Vector3.Cross(Vector3.forward,b-a).normalized * (.5f*w);
        int n = Point(a+d,first);
        Point(a-d,first); Point(b+d,last); Point(b-d,last);
        Face(n,n+1,n+2); Face(n+1,n+3,n+2);
    }

    static Vector3 Ray(Vector3 x, Vector3 y, float a) => Mathf.Cos(a)*x + Mathf.Sin(a)*y;

    void Arc(Vector3 x, Vector3 y, float from, float angle, float width, Color32 colour, int count)
    {
        Vector3 last = Ray(x,y,from);
        for (int i=1; i<=count; ++i)
        {
            float t = (float)i/count;
            Vector3 next = Ray(x,y,from + t*angle);
            float k = Mathf.Sin(t*Mathf.PI);
            Ribbon(last,next,width*(.38f+.62f*k),Fade(colour,.24f+.76f*k),Fade(colour,.26f+.74f*k));
            last = next;
        }
    }

    void Satellite(Vector3 p, float size, Color32 tint, float light)
    {
        Halo(p,size*2.25f,Fade(tint,light*.42f));
        Star(p,size,.72f,0,Fade(tint,light),Fade(Cream,light),.42f);
        Star(p + Vector3.back*.001f,size*.54f,.62f,0,Fade(Cream,light),Fade(Cream,light),.32f);
    }

    // Decorative triangles don't own desktop input. Test their projection
    // only, leaving the open spaces in the rings available for dragging.
    public bool Covers(Ray ray)
    {
        if (!node || !node.activeSelf || Mathf.Abs(ray.direction.z) < .01f) return false;
        ray.origin -= node.transform.position;
        if (!mesh.bounds.IntersectRay(ray)) return false;
        Vector3 slope = ray.direction / ray.direction.z;
        Vector2 Project(int n)
        {
            Vector3 d = points[n] - ray.origin;
            return d - slope * d.z;
        }
        float Det(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        for (int i = 0; i < indices.Count; i += 3)
        {
            if ((colours[indices[i]].a | colours[indices[i+1]].a | colours[indices[i+2]].a) == 0) continue;
            Vector2 a = Project(indices[i]), b = Project(indices[i+1]), c = Project(indices[i+2]);
            float u = Det(b,c), v = Det(c,a), w = Det(a,b);
            if (Mathf.Abs(u+v+w) < 1e-10f) continue;
            if ((u>=0 && v>=0 && w>=0) || (u<=0 && v<=0 && w<=0)) return true;
        }
        return false;
    }

    // Samples live in the M18 stage. The line she has drawn can remain in
    // the air when the wrist and the free light move apart. A teleport,
    // loss of ownership or drag clears the stroke, including its velocity.
    struct Knot
    {
        public Vector3 position;
        public float life, intensity;
    }
    readonly Knot[] ink = new Knot[32];
    int newest;
    float strokeAge, sweep, bearing, unfurl;
    Vector3 suspended, fingertip;
    bool carried;
    bool writing;
    Vector3 previousTip;
    const float Afterimage = 1.13f;

    void ClearInk()
    {
        System.Array.Clear(ink,0,ink.Length);
        newest = 0;
        writing = carried = false;
        strokeAge = sweep = 0;
    }

    void DrawInk(M18Star core, M21Hand hand, bool active, float dt)
    {
        strokeAge += dt;
        bool draw = active && hand.Active && reach > .17f;
        Vector3 tip = hand.Index;
        Vector3 movement = tip - previousTip;
        bool connected = draw && writing && dt > 0 && movement.magnitude < .07f + 4*dt;
        if (writing && draw && !connected) ClearInk();
        float speed = connected ? Mathf.Clamp01(movement.magnitude / (dt*.8f)) : 0;
        sweep = Mathf.Lerp(sweep,speed,1-Mathf.Exp(-dt*10));
        previousTip = tip;
        writing = draw;
        // Leave knots at stroke-length intervals instead of frame intervals.
        Vector3 mark = Vector3.Lerp(tip,core.Position,.25f);
        if (draw && (!connected || ((mark-ink[newest].position).sqrMagnitude > .00048f && strokeAge > .028f)))
        {
            if (!connected)
            {
                newest = (newest+1)%ink.Length;
                ink[newest] = default;
            }
            newest = (newest+1)%ink.Length;
            ink[newest] = new Knot { position=mark, life=Afterimage, intensity=reach*(.68f+.32f*sweep) };
            strokeAge = 0;
        }
        Vector3 last = mark - core.Position;
        float fade = 0;
        for (int i=0; i<ink.Length; ++i)
        {
            int k = (newest + ink.Length - i)%ink.Length;
            if (ink[k].life <= 0) { fade = 0; continue; }
            ink[k].life = Mathf.Max(0,ink[k].life-dt);
            float age = 1 - ink[k].life / Afterimage;
            float light = ink[k].intensity * (1 - age*age);
            Vector3 point = ink[k].position - core.Position;
            point.y += .065f*age*age;
            if (fade > 0 && (point-last).sqrMagnitude < .023f)
            {
                Ribbon(last,point,.021f*(1-age),Fade(Violet,fade*.39f),Fade(Pink,light*.19f));
                Ribbon(last,point,.0064f*(1-age),Fade(Cream,fade),Fade(Gold,light*.78f));
            }
            if (k%3==0)
                Satellite(point,.021f*(1-.65f*age),k%8==0 ? Pink : Gold,light);
            last = point;
            fade = light;
        }
    }

    // Two facets of a floating jade marker. Colour lies in the actual
    // orbital plane, not in a camera-aligned ring texture.
    void Inlay(Vector3 a, Vector3 b, Vector3 wing, float light)
    {
        Vector3 mid = Vector3.Lerp(a,b,.57f);
        int root = Point(a,Fade(Violet,.30f*light));
        Point(mid+wing,Fade(Pink,.67f*light));
        Point(b,Fade(Cream,light));
        Point(mid-wing,Fade(Ink,.62f*light));
        Face(root,root+1,root+2);
        Face(root,root+2,root+3);
        Color32 gold=Fade(Gold,light), white=Fade(Cream,light);
        for (int k=-1;k<=1;k+=2)
        {
            Vector3 corner=mid+k*wing;
            Ribbon(a,corner,.0055f,Fade(Pink,.76f*light),gold);
            Ribbon(corner,b,.0056f,gold,white);
        }
    }

    // One tip draws a crescent with a moving leading edge. The arc tilts
    // along the line of the knuckles and contracts as the motion slows.
    void Crescent(Vector3 x, Vector3 y, float light, float sense, Vector3 tip)
    {
        if (light < .015f) return;
        float start = bearing - sense*(1.88f+.45f*sweep);
        float length = sense * (2.42f + 1.6f*reach + .45f*sweep);
        Arc(x,y,start,length,.024f,Fade(Violet,light*.39f),34);
        Arc(x,y,start,length,.0095f,Fade(Gold,light),36);
        Arc(x*.88f,y*.88f,start + sense*.26f,length*.83f,.0056f,Fade(Pink,light),30);
        // Unwind from the real fingertip. The outer curve and the
        // inner thread share an endpoint, even if the finger turns inwards.
        Vector3 basePoint=Ray(x,y,start);
        Vector3 prev=tip;
        Vector3 handle = basePoint*.65f - sense*x*.48f;
        for (int j=1; j<=14; ++j)
        {
            float t=j/14f;
            Vector3 next=tip*((1-t)*(1-t)) + handle*(2*t*(1-t)) + basePoint*(t*t);
            Ribbon(prev,next,.0085f,Fade(Pink,light*.79f),Fade(Gold,light));
            prev=next;
        }
        Satellite(basePoint,.019f,Pink,light);
        for (int i=0; i<=4; i++)
        {
            float a=start+length*(.13f+.205f*i);
            Vector3 ray=Ray(x,y,a);
            Vector3 q=ray*(i%2==1 ? .63f : .88f);
            if(i!=0) Ribbon(prev,q,.005f,Fade(Pink,.77f*light),Fade(Cream,light));
            Satellite(q,i==4 ? .029f : .013f,i==4 ? Pink : Cream,light);
            if (i==2 || i==4)
                Inlay(ray*.93f, ray*1.18f, Ray(x,y,a+Tau*.25f)*.066f,light);
            prev=q;
        }
    }

    // Both hands pull open a petalled chart. The six arcs share endpoints
    // on an inclined plane; each petal folds out of it as the palms separate.
    void Chart(Vector3 x, Vector3 y, float light)
    {
        if(light < .015f) return;
        float p = .44f*bearing + phase/6;
        float depth = x.magnitude * (.11f + .11f*unfurl);
        for (int k=0;k<6;k++)
        {
            float centre=p+k*Tau/6;
            Vector3 r=Ray(x,y,centre), w=Ray(x,y,centre+Tau*.25f);
            Vector3 edge=r*(.86f+.16f*unfurl);
            Arc(x,y,centre+.035f,Tau/6-.07f,.0093f,Fade(Gold,light),12);
            Arc(x*.93f,y*.93f,centre+.078f,Tau/6-.156f,.0055f,Fade(Pink,light),11);
            Inlay(r*.83f, r*1.13f, w*.073f,light);
            Vector3 last = r*.32f;
            Vector3 other = last;
            for (int j=1; j<=10; j++)
            {
                float t=j*.10f, v=Mathf.Sin(t*Mathf.PI);
                Vector3 centreline=Vector3.Lerp(r*.32f,edge,t)+normal*(depth*v);
                Vector3 span=w*((.10f+.12f*unfurl)*v);
                Vector3 a=centreline+span,b=centreline-span;
                Color32 shade=Fade(Violet,light*.17f*v);
                int z=Point(last,shade);
                Point(other,shade); Point(a,shade); Point(b,shade);
                Face(z,z+1,z+2); Face(z+2,z+1,z+3);
                Color32 inkA=Fade(Pink,light*(.52f+.48f*t));
                Color32 inkB=Fade(Cream,light*(.40f+.43f*t));
                Ribbon(last,a,.0062f,inkA,inkB);
                Ribbon(other,b,.0058f,Fade(Violet,.97f*light),inkA);
                last=a; other=b;
            }
            Satellite(r*1.11f, .018f,Gold,light);
            Vector3 mid=Ray(x,y,centre+Tau/12);
            Ribbon(mid*.96f,mid*1.04f,.008f,Fade(Gold,light),Fade(Cream,light));
            Satellite(mid*.84f,.010f,Pink,light);
        }
        Arc(x*.43f,y*.43f,-phase,Tau*.94f,.0075f,Fade(Gold,light*.94f),38);
        Arc(x*1.04f,y*1.04f,-phase,Tau*.87f,.031f,Fade(Violet,light*.32f),58);
    }

    public void Hide()
    {
        if (node) node.SetActive(false);
        reach = open = glint = aperture = overlap = 0;
        lead = 0;
        unfurl = 0;
        ClearInk();
    }

    // Dragging moves the camera, not the light. Rebuild the same jewel
    // without a tether; the old regulator must not follow the mouse.
    public void Suspend(Vector3 centre, M18Star core, bool visible)
    {
        Hide();
        if (!node || !visible) return;
        Begin(centre);
        Finish(core);
    }

    void Begin(Vector3 centre)
    {
        if (!node.activeSelf) node.SetActive(true);
        node.transform.position = centre;
        points.Clear(); indices.Clear(); colours.Clear();
    }

    // A beam between actual finger and star, curved away from the other hand.
    void Thread(Vector3 tip, int side, float light)
    {
        float tether = light * Mathf.InverseLerp(.34f,.09f,tip.magnitude);
        if (tether <= .01f || tip.magnitude <= .05f) return;
        Vector3 start = tip * .93f;
        Vector3 bend = tip*.62f + axis*(side*.033f);
        Vector3 last = start;
        for (int i=1; i<=12; i++)
        {
            float t = i/12f;
            Vector3 next = start*((1-t)*(1-t)) + bend*(2*t*(1-t));
            Ribbon(last,next,.0065f,Fade(Cream,tether*.9f),Fade(Pink,tether));
            last = next;
        }
        Satellite(start,.015f,Cream,tether);
    }

    public void Present(float dt, Vector3 centre, Vector3 eyes, M18Star core,
        M18Plan plan, M21Hand left, M21Hand right, float liftL, float liftR,
        bool allowed, float coupling, float room, float presence = 1)
    {
        if (!node) return;
        dt = Mathf.Clamp(dt,0,.08f);
        Begin(centre);
        if (allowed && plan.Reach > 0 && plan.Focus == M18Focus.Object)
        {
            if (lead != plan.Side)
            {
                if (lead != 0) ClearInk();
                bearing = plan.Side > 0 ? .91f : Mathf.PI - .91f;
            }
            lead = plan.Side;
        }
        M21Hand hand = lead > 0 ? left : right;
        float lift = lead == 0 ? 0 : Mathf.Max(0, lead > 0 ? liftL : liftR);
        // Only the submitted arm can open the outer ring. Let the energy
        // dissipate if the wrist falls or direct user control takes over.
        float raised = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.17f,.66f,lift));
        bool guiding = allowed && plan.Reach > 0 && plan.Focus == M18Focus.Object;
        float spread = guiding && left.Active && right.Active && plan.Pair > 0
            ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(.16f,.425f,Mathf.Min(liftL,liftR))) : 0;
        // Hold the last topology as it dissolves. Releasing the second
        // palm must not turn a half-faded chart into a new crescent.
        if (guiding) aperture = Mathf.Lerp(aperture, spread, 1-Mathf.Exp(-dt*10));
        float charge = guiding && hand.Active ? Mathf.Max(coupling, Mathf.Max(raised * .96f, spread*.98f)) : 0;
        reach = Mathf.Lerp(reach, charge, 1-Mathf.Exp(-dt*(charge > reach ? 13f : 2.75f)));
        open = Mathf.Lerp(open, reach, 1-Mathf.Exp(-dt*6f));
        if (open < .012f && !guiding)
        {
            lead = 0;
            aperture = 0;
            carried = false;
        }
        glint = Mathf.Max(glint * Mathf.Exp(-dt * 4), Mathf.Clamp01(core.ImpactDelta.magnitude * 4));
        phase = Mathf.Repeat(phase + dt*(.30f + 1.14f*core.Circulation + .39f*open +
            .18f*Mathf.Clamp(core.Spin,-4,4)),Tau);

        Vector3 toEyes = (eyes-core.Position).normalized;
        Vector3 fromHand = (core.Position-hand.Knuckle).normalized;
        Vector3 aim = (Vector3.up*.94f + toEyes*.74f + fromHand*(.60f*reach)).normalized;
        normal = Vector3.Slerp(normal,aim,1-Mathf.Exp(-dt*6));
        Vector3 lateral = Vector3.Cross(normal,Vector3.forward);
        if (lateral.sqrMagnitude>.01f) axis = Vector3.Slerp(axis,lateral.normalized,1-Mathf.Exp(-dt*8));
        Vector3 second = Vector3.Cross(axis,normal).normalized;
        // Collapse the cut-glass shell to a bead in projection when a
        // fingertip crosses it. Its solid contact core keeps the same radius.
        float Projection(M21Hand palm)
        {
            if (!palm.Active) return 0;
            float gap = Mathf.Min(((Vector2)(palm.Index-core.Position)).magnitude,
                                  ((Vector2)(palm.Knuckle-core.Position)).magnitude);
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(.092f,.036f,gap));
        }
        float crossing = Mathf.Max(Projection(left),Projection(right));
        overlap = Mathf.Lerp(overlap,crossing,1-Mathf.Exp(-dt*17));
        if (!allowed) ClearInk();
        else DrawInk(core, hand, guiding, dt);
        float span = left.Active && right.Active ? (left.Index - right.Index).magnitude : 0;
        unfurl = Mathf.Lerp(unfurl,Mathf.InverseLerp(.052f,.285f,span),1-Mathf.Exp(-dt*8));
        if (guiding && hand.Active)
        {
            float tilt = Vector3.Dot((hand.Index-hand.Knuckle).normalized,Vector3.up);
            float angle = .22f + .29f*tilt + .22f*core.Velocity.y;
            bearing = Mathf.Lerp(bearing,lead>0 ? angle : Mathf.PI-angle,1-Mathf.Exp(-dt*5));
        }
        float r = Mathf.Min(room*.85f, .075f + .123f*open + .035f*sweep +
            .076f*aperture + .042f*unfurl*aperture);
        float strength = Mathf.Min(1,1.22f*open)*Mathf.InverseLerp(.063f,.112f,r);
        if (guiding)
        {
            suspended = core.Position;
            fingertip = hand.Active ? hand.Index-core.Position : Vector3.zero;
            carried = true;
        }
        // The moving light can leave her work behind. Bound the distance
        // so that an interrupted stroke cannot reach another desktop region.
        Vector3 anchor = carried ? Vector3.ClampMagnitude(suspended-core.Position,.19f) : Vector3.zero;
        if (strength > .02f)
        {
            Vector3 x=axis*r, y=second*r;
            // Face the stroke towards the viewer; preserve the hand-defined
            // lateral axis and let the petals fold towards the knuckles.
            Vector3 up = Vector3.Cross(Vector3.forward,axis).normalized * r;
            Vector3 slant = (y*.48f+up*.85f).normalized*r;
            Vector3 table = (y*.88f+up*(.64f+.29f*unfurl)).normalized*r;
            float both = Mathf.SmoothStep(0,1,aperture);
            int origin = points.Count;
            Vector3 finger = fingertip;
            Crescent(x,slant,strength*(1-both),lead>0 ? 1 : -1, finger * .95f);
            Chart(x,table,strength*both);
            if (anchor.sqrMagnitude > 0)
            {
                for (int i=origin; i<points.Count; ++i) points[i]+=anchor;
                Satellite(anchor,.035f,Gold,strength);
            }
            if (guiding && lead != 0 && hand.Active)
            {
                Thread(hand.Index-core.Position,lead,reach);
                M21Hand other = lead > 0 ? right : left;
                if (other.Active) Thread(other.Index-core.Position,-lead,aperture);
            }
        }
        if (points.Count > 0)
        {
            // Fade only ornamentation, never the simulated contact core.
            // Project against the eye line in the orthographic desktop view.
            Vector2 ocular = eyes - core.Position;
            for (int i = 0; i < points.Count; ++i)
            {
                Vector2 delta = (Vector2)points[i] - ocular;
                delta.y *= 1.2f;
                if (delta.sqrMagnitude < .0361f)
                    colours[i] = Fade(colours[i], Mathf.SmoothStep(0, 1,
                        Mathf.InverseLerp(.101f, .19f, delta.magnitude)));
            }
        }
        Finish(core, presence);
    }

    void Finish(M18Star core, float presence = 1)
    {
        // The cut heart stays legible in quiet moments at native desktop scale.
        float halo = .88f + .12f*Mathf.Sin(phase*3);
        Vector3 heart = Vector3.back*.008f;
        float flash = .94f + .11f*halo + .19f*glint - .13f*open - .39f*overlap;
        float turn = core.Roll*.48f + .20f*Mathf.Sin(phase);
        Halo(heart, .085f*flash,Fade(Violet,.73f));
        Halo(heart, .052f*flash,Fade(Pink,.78f));
        Star(heart,.055f*flash,.86f,turn,Ink,Ink,.56f);
        Star(heart,.051f*flash,.87f,turn,Gold,Cream,.48f);
        Star(heart,.040f*flash,.83f,turn,Violet,Ink,.43f);
        Star(heart,.034f*flash,.80f,turn+.74f,Pink,Cream,.24f);
        Star(heart,.026f*flash,.68f,turn,Cream,Cream,.34f);
        if (presence < 1)
        {
            float k = Mathf.SmoothStep(0,1,presence);
            for (int i=0;i<points.Count;++i)
            {
                colours[i] = Fade(colours[i],k);
                points[i] *= .38f + .62f*k;
            }
        }
        mesh.Clear();
        mesh.SetVertices(points);
        mesh.SetColors(colours);
        mesh.SetTriangles(indices,0,true);
    }

    public void Dispose()
    {
        Hide();
        if (node) Object.Destroy(node);
        if (material) Object.Destroy(material);
        if (mesh) Object.Destroy(mesh);
    }
}
#endif
