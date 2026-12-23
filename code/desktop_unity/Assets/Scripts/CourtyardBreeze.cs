#if UNITY_EDITOR || FX_DAILY
using System.Collections.Generic;
using UnityEngine;

/// <summary>The plum branch holds a brass armillary and a silk tassel.
/// The six meshes are immutable. Only joint transforms and wind vary per frame.</summary>
internal sealed class CourtyardBreeze : System.IDisposable
{
    const float Tau = 2f * Mathf.PI;
    const float Hinge = .83f;
    static readonly int Weather = Shader.PropertyToID("_Weather");
    static readonly int Drifters = Shader.PropertyToID("_Drifters");
    static readonly int FallTime = Shader.PropertyToID("_FallTime");
    readonly Vector4[] _near = new Vector4[4];
    int _interest = -1;
    readonly float _season = (LifeReview.Seed(31) % 977) / 977f;
    readonly int _airSeed = LifeReview.Seed(31);
    readonly Material _material;
    readonly Mesh _frame, _meridian, _orbit, _drop, _silk, _petals, _mist;
    readonly bool _roomPath, _still;
    float _windTime, _lastSeconds, _field;
    bool _haveTime;

    public CourtyardBreeze()
    {
        // The old look is the default. FX_ROOM_LOAD non-empty opts into the
        // isolated wind/mist field; FX_ROOM_STILL=1 (--still-air) is explicit still air.
        _roomPath = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("FX_ROOM_LOAD"));
        _still = _roomPath && System.Environment.GetEnvironmentVariable("FX_ROOM_STILL") == "1";
        var shader = Resources.Load<Shader>("M4/CourtyardBreeze");
        if (!shader || !shader.isSupported) throw new System.InvalidOperationException("Wind shader unavailable");
        _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        var b = new Form();

        // All lengths use 1/9 of the screen height. The branch knot is the pivot.
        b.Stem(0, .02f, -.47f, .013f, Red);
        b.Bead(0, 0, .031f, .035f, Red);
        b.Bead(0, -.235f, .038f, .049f, Jade);
        b.Bead(0, -.275f, .034f, .023f, Gold);
        b.Bead(0, -.184f, .027f, .016f, Gold);
        b.Bead(0, -.375f, .055f, .075f, Brass, 6);
        b.Bead(0, -.453f, .066f, .023f, Gold);
        b.Ring(-Hinge, .344f, .019f, Brass);
        b.Ring(-Hinge, .309f, .009f, Gold);
        b.Stem(0, -.472f, -1.208f, .009f, Brass);
        for (int i = 0; i < 12; ++i)
        {
            float a = i * Tau / 12;
            b.Bead(.328f * Mathf.Cos(a), .328f * Mathf.Sin(a) - Hinge,
                .019f, .021f, Gold, 6);
        }
        for (int sign = -1; sign <= 1; sign += 2)
        {
            b.Bead(sign * .344f, -Hinge, .046f, .04f, Gold);
            b.Bead(sign * .389f, -Hinge, .031f, .023f, Brass, 6);
        }
        b.Bead(0, -1.188f, .055f, .037f, Gold);
        _frame = b.Finish("Armillary • suspension");

        b.Ring(0, .285f, .014f, Gold);
        b.Bead(0, 0, .076f, .111f, Jade, 8);
        b.Bead(0, .091f, .036f, .023f, Gold);
        b.Bead(0, -.091f, .036f, .023f, Gold);
        _meridian = b.Finish("Armillary • meridian");

        b.Ring(0, .373f, .014f, Gold);
        b.Bead(.373f, 0, .038f, .038f, Jade);
        b.Bead(-.373f, 0, .028f, .028f, Gold);
        _orbit = b.Finish("Armillary • ecliptic");

        b.Stem(0, 0, -.44f, .012f, Red);
        b.Bead(0, -.08f, .035f, .038f, Gold);
        b.Bead(0, -.227f, .074f, .14f, Jade, 8);
        b.Bead(0, -.354f, .051f, .035f, Brass);
        b.Bead(0, -.421f, .072f, .055f, Red);
        b.Bead(0, -.465f, .074f, .018f, Gold);
        _drop = b.Finish("Armillary • carved jade");

        for (int i = 0; i < 11; ++i)
        {
            float u = (i - 5) * .2f;
            b.Thread(u, i % 4 == 0 ? Silk : Red);
        }
        _silk = b.Finish("Armillary • silk");
        for (int i = 0; i < 24; ++i) b.Petal(i);
        _petals = b.Finish("Courtyard • drifting blossom");
        _mist = _roomPath ? b.ScreenQuad() : null;
    }

    // Seeded, aperiodic, smooth low-frequency noise. It is not a timer or a
    // fixed cycle: some stretches fall below threshold and are exactly calm.
    internal static float LocalWindEnvelope(float seconds, int seed)
    {
        if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return 0f;
        float t = seconds + 40f;
        float n = .52f * SmoothNoise(t * .11f + seed * .17f, seed)
                + .30f * SmoothNoise(t * .27f + seed * .31f, seed ^ 0x51)
                + .18f * SmoothNoise(t * .53f + seed * .47f, seed ^ 0xA3);
        float raw = Mathf.Clamp01((n - .42f) / .18f);
        return raw * raw * (3f - 2f * raw);
    }

    static float SmoothNoise(float x, int seed)
    {
        int cell = (int)Mathf.Floor(x);
        float f = x - cell;
        f = f * f * (3f - 2f * f);
        float a = Hash(cell, seed), b = Hash(cell + 1, seed);
        return a + (b - a) * f;
    }

    static float Hash(int cell, int seed)
    {
        uint h = unchecked((uint)(cell * 374761393) + (uint)seed * 668265263u);
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        h ^= h >> 16;
        return (h & 0xffffff) / 16777215f;
    }

    // The only foreground petals eligible for attention use the very same
    // positions for perception and rendering. Distant particles are scenery.
    void Advect(float fallTime, float gust)
    {
        for (int i=0; i<_near.Length; ++i)
        {
            float phase = Mathf.Repeat((i+1)*.618034f + _season,1);
            float f = Mathf.Repeat(fallTime/(9+5*phase)+i*.259f+_season,1);
            float wave=Tau*(phase+f*(2+phase));
            float x=14.8f-.9f*phase - (7.5f+5.5f*phase)*f
                + .61f*Mathf.Sin(wave) + .44f*gust*f;
            float y=8.6f-7.25f*f+.32f*Mathf.Sin(wave*1.67f);
            float opacity=Mathf.SmoothStep(0,1,f*12)*(1-Mathf.SmoothStep(0,1,(f-.80f)*5));
            _near[i]=new Vector4(x,y,wave,opacity);
        }
        _material.SetVectorArray(Drifters,_near);
    }
    public bool TryNotice(Vector2 anchor, out Vector2 target, out float strength)
    {
        target = default;
        strength = 0;
        if (_roomPath && (_still || _field <= .18f))
        {
            _interest = -1;
            return false;
        }
        int next = -1;
        // A falling petal matters for a moment when crossing the actor's sightline.
        // Hysteresis keeps the same target until it has really moved away.
        for (int i=0;i<_near.Length;i++)
        {
            Vector4 p=_near[i];
            Vector2 point=new Vector2(p.x/16,p.y/9);
            Vector2 delta=point-anchor;
            delta.x*=16f/9;
            delta.y-=CourtyardProjection.Body*.79f;
            float score = (1-Mathf.SmoothStep(0,1,delta.magnitude/.255f))*p.w;
            if (score < (i==_interest ? .16f : .43f)) continue;
            if (score <= strength && i!=_interest) continue;
            next=i;
            strength=score;
            target=point;
            if (i==_interest) break;
        }
        _interest=next;
        if (next >= 0 && _roomPath) strength *= .72f;
        return next>=0;
    }

    public void Draw(float seconds, float wind)
    {
        if (!_material) return;
        float t = seconds, gust = Mathf.Clamp(wind, -1f, 1f), field = 0, fallTime = seconds;
        if (_roomPath)
        {
            if (_still)
            {
                t = 0; gust = 0; field = 0; fallTime = 0;
                _windTime = 0; _lastSeconds = 0; _haveTime = false;
            }
            else
            {
                float dt = _haveTime ? Mathf.Clamp(seconds - _lastSeconds, 0f, .1f) : 0f;
                _lastSeconds = seconds;
                _haveTime = true;
                field = LocalWindEnvelope(seconds, _airSeed);
                _windTime += dt * field * 1.35f;
                t = _windTime;
                fallTime = seconds;
                gust = field * (.62f * Mathf.Sin(seconds * .57f + .35f) +
                    .38f * Mathf.Sin(seconds * 1.31f));
            }
            _field = field;
        }
        Advect(fallTime,gust);
        float sway = _roomPath ? field : 1f;
        float rootX, rootY, rootZ, tailZ, fringeZ, orbitX;
        if (_roomPath)
        {
            rootX = sway * 2 * Mathf.Sin(1.07f * t);
            rootY = sway * 10 * Mathf.Sin(.42f * t);
            rootZ = -2.5f * gust + sway * (1.6f * Mathf.Sin(1.81f * t) + .65f * Mathf.Sin(2.7f * t));
            tailZ = sway * 2.3f * Mathf.Sin(1.81f * t - .84f) - 2 * gust;
            fringeZ = -5 * gust + sway * (3 * Mathf.Sin(1.81f * t - 1.6f) + Mathf.Sin(3.42f * t));
            orbitX = 69 + sway * 6 * Mathf.Sin(.65f * t);
        }
        else
        {
            // Exact legacy path when FX_ROOM_LOAD is empty.
            rootX = 2 * Mathf.Sin(1.07f * t);
            rootY = 10 * Mathf.Sin(.42f * t);
            rootZ = -2.5f * gust + 1.6f * Mathf.Sin(1.81f * t) + .65f * Mathf.Sin(2.7f * t);
            tailZ = 2.3f * Mathf.Sin(1.81f * t - .84f) - 2 * gust;
            fringeZ = -5 * gust + 3 * Mathf.Sin(1.81f * t - 1.6f) + Mathf.Sin(3.42f * t);
            orbitX = 69 + 6 * Mathf.Sin(.65f * t);
        }
        var root = Matrix4x4.TRS(new Vector3(14.81f, 6.68f, -8),
            Quaternion.Euler(rootX, rootY, rootZ), Vector3.one);
        var axis = root * Matrix4x4.Translate(Vector3.down * Hinge);
        var tail = root * Matrix4x4.TRS(Vector3.down * 1.188f,
            Quaternion.Euler(0, 0, tailZ), Vector3.one);
        var fringe = tail * Matrix4x4.TRS(Vector3.down * .47f, Quaternion.Euler(0, 0, fringeZ), Vector3.one);
        _material.SetVector(Weather, _roomPath
            ? new Vector4(t, gust, field, 1f)
            : new Vector4(t, gust, 0, 0));
        _material.SetFloat(FallTime, fallTime);
        GL.PushMatrix();
        try
        {
            GL.LoadIdentity();
            GL.LoadProjectionMatrix(Matrix4x4.Ortho(0, 16, 0, 9, .1f, 20));
            if (_material.SetPass(0))
            {
                Graphics.DrawMeshNow(_frame, root);
                Graphics.DrawMeshNow(_meridian, axis * Matrix4x4.Rotate(
                    Quaternion.Euler(0, 37 + t * 9 + 4 * gust, 0)));
                Graphics.DrawMeshNow(_orbit, axis * Matrix4x4.Rotate(
                    Quaternion.Euler(orbitX, 0, -19) *
                    Quaternion.AngleAxis(12 * t, Vector3.forward)));
                Graphics.DrawMeshNow(_drop, tail);
                Graphics.DrawMeshNow(_silk, fringe);
            }
            if ((!_roomPath || !_still) && _material.SetPass(1))
                Graphics.DrawMeshNow(_petals, Matrix4x4.identity);
            if (_roomPath && _material.SetPass(2))
                Graphics.DrawMeshNow(_mist, Matrix4x4.identity);
        }
        finally { GL.PopMatrix(); }
    }

    public void Dispose()
    {
        Release(_frame); Release(_meridian); Release(_orbit); Release(_drop);
        Release(_silk); Release(_petals); Release(_mist); Release(_material);
    }

    static void Release(Object resource)
    {
        if (!resource) return;
        if (Application.isPlaying) Object.Destroy(resource);
        else Object.DestroyImmediate(resource);
    }

    // Alpha stores the fraction of specular reflection on opaque surfaces.
    static readonly Color32 Gold = new Color32(245, 187, 111, 235);
    static readonly Color32 Brass = new Color32(191, 123, 68, 216);
    static readonly Color32 Jade = new Color32(83, 201, 187, 163);
    static readonly Color32 Red = new Color32(164, 37, 54, 24);
    static readonly Color32 Silk = new Color32(233, 87, 76, 45);

    sealed class Form
    {
        readonly List<Vector3> _v = new List<Vector3>();
        readonly List<Vector3> _n = new List<Vector3>();
        readonly List<Color32> _c = new List<Color32>();
        readonly List<Vector2> _uv = new List<Vector2>();
        readonly List<int> _i = new List<int>();

        public Mesh Finish(string name)
        {
            var m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(_v); m.SetNormals(_n); m.SetColors(_c); m.SetUVs(0, _uv);
            m.SetTriangles(_i, 0);
            m.UploadMeshData(true);
            _v.Clear(); _n.Clear(); _c.Clear(); _uv.Clear(); _i.Clear();
            return m;
        }

        public Mesh ScreenQuad()
        {
            Vertex(new Vector3(0, 0, 0), Vector3.forward, new Color32(255, 255, 255, 255), 0, 0);
            Vertex(new Vector3(16, 0, 0), Vector3.forward, new Color32(255, 255, 255, 255), 1, 0);
            Vertex(new Vector3(16, 9, 0), Vector3.forward, new Color32(255, 255, 255, 255), 1, 1);
            Vertex(new Vector3(0, 9, 0), Vector3.forward, new Color32(255, 255, 255, 255), 0, 1);
            _i.Add(0); _i.Add(1); _i.Add(2); _i.Add(0); _i.Add(2); _i.Add(3);
            return Finish("Courtyard • window mist");
        }

        void Vertex(Vector3 point, Vector3 normal, Color32 color, float u = 0, float v = 0)
        {
            _v.Add(point); _n.Add(normal); _c.Add(color); _uv.Add(new Vector2(u, v));
        }

        void Join(int row, int stride, int count)
        {
            int end = _v.Count - stride;
            if (row == 0) return;
            for (int j = 0; j < count; ++j)
            {
                int a = end + j, b = end + (j + 1) % stride;
                _i.Add(a); _i.Add(b); _i.Add(a - stride);
                _i.Add(a - stride); _i.Add(b); _i.Add(b - stride);
            }
        }

        public void Ring(float y, float radius, float tube, Color32 color)
        {
            const int around = 72, sides = 8;
            for (int i = 0; i <= around; ++i)
            {
                float a = i * Tau / around;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                for (int j = 0; j < sides; ++j)
                {
                    float r = j * Tau / sides;
                    var n = dir * Mathf.Cos(r) + Vector3.forward * Mathf.Sin(r);
                    Vertex(Vector3.up * y + dir * radius + n * tube, n, color);
                }
                Join(i, sides, sides);
            }
        }

        public void Bead(float x, float y, float width, float height, Color32 color, int sides = 12)
        {
            for (int i = 0; i <= 8; ++i)
            {
                float a = i * Mathf.PI / 8;
                for (int j = 0; j < sides; ++j)
                {
                    float r = j * Tau / sides;
                    var n = new Vector3(Mathf.Cos(r) * Mathf.Sin(a), Mathf.Cos(a), Mathf.Sin(r) * Mathf.Sin(a));
                    Vertex(new Vector3(x + n.x * width, y + n.y * height, n.z * width), n, color);
                }
                Join(i, sides, sides);
            }
        }

        public void Stem(float x, float start, float finish, float radius, Color32 color)
        {
            for (int row = 0; row < 2; ++row)
            {
                for (int j = 0; j < 6; ++j)
                {
                    float r = j * Tau / 6;
                    var n = new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));
                    Vertex(new Vector3(x, row == 0 ? start : finish, 0) + n * radius, n, color);
                }
                Join(row, 6, 6);
            }
        }

        public void Thread(float strand, Color32 color)
        {
            for (int row = 0; row <= 10; ++row)
            {
                float t = row * .1f;
                float mid = strand * (.042f + t * .024f);
                float y = -t * (.74f - .065f * Mathf.Abs(strand) + .037f * Mathf.Cos(29 * strand));
                for (int j = -1; j <= 1; ++j)
                    Vertex(new Vector3(mid + .011f * j, y, .013f * Mathf.Sin(27 * strand)),
                        new Vector3(.78f * j, .05f, 1).normalized, color, strand, t);
                Join(row, 3, 2);
            }
        }

        public void Petal(int index)
        {
            // Folded, gently notched lip. Independent phase without changing Unity's RNG.
            for (int row = 0; row <= 6; ++row)
            {
                float t = row / 6f;
                float w = .34f * Mathf.Sqrt(Mathf.Max(0, Mathf.Sin(t * Mathf.PI))) * (.75f + t * .44f);
                for (int j = -2; j <= 2; ++j)
                {
                    float u = j * .5f;
                    float y = t - .5f - (row == 6 && j == 0 ? .095f : 0);
                    float x = row == 6 ? .16f * u : w * u;
                    Vertex(new Vector3(x, y, .18f * t * t + .14f * u * u), Vector3.forward,
                        new Color32(255, 255, 255, 255), index, t);
                }
                Join(row, 5, 4);
            }
        }
    }
}
#endif
