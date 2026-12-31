#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static UnityEngine.Mathf;

/// <summary>
/// 掌中月庭。星点只持有造景坐标与凝聚次序，双掌由提交后的姿态提供。
/// 场景空间的 1 格为 5 mm，约等于日用尺寸的一个桌面像素。
/// </summary>
internal sealed class R38CraftView : IDisposable
{
    const float Unit = .005f;
    const HideFlags Transient = HideFlags.HideAndDontSave;
    const float Tau = 2 * PI;
    const int Gold = 0xffba54, Light = 0xfff3be, Rose = 0xf7668d, Ink = 0x431d53;
    const int Petal = 0xffc7d7, Jade = 0x6feada;
    enum Brush { Point, Haze, Spark, Flower }

    struct Seed
    {
        public Vector3 home, edit;
        public Color32 color;
        public float time, size, phase, front;
        public Brush brush;
    }

    struct Stamp
    {
        public Vector3 point;
        public float width, height;
        public Color32 color;
        public Brush brush;
        public int next;
    }

    readonly List<Seed> seeds = new(7000);
    readonly int[] bins = new int[512];
    readonly System.Random random = new(3841);
    Stamp[] stamps;
    Vector3[] vertices;
    Vector2[] uv;
    Color32[] colors;
    int[] indices;
    Mesh mesh;
    Texture2D atlas;
    Material material;
    GameObject root;
    int count;
    float clock;
    float previousRevision, clearX;
    bool haveRevision;
    Vector3 cameraCentre;

    public R38CraftView()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) return;
        try
        {
            Crescent();
            Pavilion();
            Plum();
            // At most one draw per seed, plus bounded streams and travelling glints.
            int capacity = seeds.Count + 512;
            stamps = new Stamp[capacity];
            vertices = new Vector3[capacity * 4];
            uv = new Vector2[vertices.Length];
            colors = new Color32[vertices.Length];
            indices = new int[capacity * 6];
            for (int i = 0; i < capacity; i++)
            {
                int q = i * 6, a = i * 4;
                indices[q] = a; indices[q + 1] = a + 1; indices[q + 2] = a + 2;
                indices[q + 3] = a; indices[q + 4] = a + 2; indices[q + 5] = a + 3;
            }
            BuildAtlas();
            material = new Material(shader) { mainTexture = atlas, hideFlags = Transient, renderQueue = 3090 };
            mesh = new Mesh { name = "R38 moon garden", hideFlags = Transient };
            if (vertices.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.MarkDynamic();
            root = new GameObject("R38 月庭") { layer = FuXuan3DDefaults.ModelLayer, hideFlags = Transient };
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
        atlas = new Texture2D(4 * n, n, TextureFormat.RGBA32, false)
            { hideFlags = Transient, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        {
            float x = (i - 31.5f) / 31, y = (j - 31.5f) / 31;
            float r = Sqrt(x * x + y * y);
            float tail = Max(0, 1 - r);
            float star = Pow(Abs(x), .47f) + Pow(Abs(y), .47f);
            float flower = .73f + .2f * Cos(5 * Atan2(x, y));
            void Paint(Brush b, float a) => atlas.SetPixel(i + n * (int)b, j, new Color(1, 1, 1, Clamp01(a)));
            Paint(Brush.Point, tail * 2.25f);
            Paint(Brush.Haze, tail * tail * tail);
            Paint(Brush.Spark, Max((1.13f - star) * 4.5f, tail * tail * .5f) * Clamp01(tail * 4));
            Paint(Brush.Flower, (flower - r) * 6);
        }
        atlas.Apply(false, true);
    }

    float Rand() => (float)random.NextDouble();
    static Color32 RGB(int tint) => new((byte)(tint >> 16), (byte)(tint >> 8), (byte)tint, 255);
    static Vector3 P(float x, float y, float z = 0) => new(x, y, z);

    // Use stable seeds. No re-sampling on a turn, interruption or partial recall.
    void Dot(Vector3 p, float r, int tint, float t, float opacity = 1, float front = 0,
        Brush brush = Brush.Point, Vector3 edit = default)
    {
        Color32 c = RGB(tint);
        c.a = (byte)(Clamp01(opacity) * 255);
        seeds.Add(new Seed { home = p, edit = edit, time = t + .038f * Rand(), size = r,
            color = c, brush = brush, front = front, phase = Rand() * Tau });
    }

    void Star(Vector3 p, float r, int tint, float t, Vector3 edit = default)
    {
        Dot(p, r * 2.8f, tint, t, .53f, 2, Brush.Haze, edit);
        Dot(p, r, Light, t, 1, 3, Brush.Spark, edit);
        Dot(p, 1.22f, 0xffffff, t, 1, 3.3f, Brush.Point, edit);
    }

    void Stroke(Vector3 a, Vector3 b, float ra, float rb, int tint, float start, float end, float front = 0)
    {
        int n = Max(1, CeilToInt((b - a).magnitude / Max(.65f, Min(ra, rb))));
        for (int i = 0; i <= n; i++)
        {
            float u = (float)i / n;
            Dot(Vector3.Lerp(a, b, u), Lerp(ra, rb, u), tint, Lerp(start, end, u), 1, front);
        }
    }

    void Crescent()
    {
        // A hollow crescent hull with two gold seams and an inset turquoise medallion.
        for (int i = -94; i <= 94; i++)
        {
            float x = i / 94f, edge = Abs(x), tip = Pow(edge, 4);
            float t = .09f + .2f * edge;
            float y = -19 + tip * (27 - 16 * x);
            float depth = (1 - x * x) * 17;
            float drop = 15 * (1 - x * x);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int k = 0; k <= 7; k++)
                {
                    float u = k / 7f;
                    var p = P(x * 56, y - drop * u, side * depth * (1 - u * u));
                    int tint = k == 0 ? Light : k == 1 ? Gold : k == 2 ? 0xc15464 :
                        k < 6 ? 0x572462 : k == 6 ? 0xc66075 : Gold;
                    Dot(p, k == 0 ? 1.21f : 1.85f - tip, tint, t + .06f * (1 - u));
                }
                var trim = P(x * 56, y - drop * (.52f + .18f * Cos(x * PI * 5)), side * depth);
                Dot(trim, .73f, Gold, t + .085f, 1, .65f);
                if (i % 20 == 0) Star(trim, 3, Rose, t + .1f);
            }
            if (i % 8 == 0)
                Dot(P(x * 56, y, -depth), 9, Gold, t + .06f, .35f, 1, Brush.Haze);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 bottom = P(0, -42), corner = P(6 * s, -34);
            Stroke(P(0, -28), corner, 1.4f, .85f, Gold, .15f, .19f, 1);
            Stroke(corner, bottom, .85f, 1.2f, Light, .19f, .22f, 1);
            Stroke(P(s * 24, -31), P(s * 24, -37), .65f, .58f, Gold, .3f, .34f);
            Dot(P(s * 24, -38), 1.6f, Jade, .34f);
        }
        Dot(P(0, -35), 3.4f, Jade, .2f);
        Star(P(0, -35), 5, Jade, .24f);
        Star(P(-56, 24), 5, Rose, .38f);
        Star(P(56, -8), 4, Gold, .38f);
    }

    static Vector3 Corner(int i, float radius, float y) =>
        P(14 + radius * Cos(i * PI / 3), y, radius * Sin(i * PI / 3));

    void Pavilion()
    {
        Storey(-18, 1, 14.5f, .29f, .45f);
        Roof(1, 28, 13, .46f);
        Storey(11, 19, 9, .56f, .64f);
        Roof(19, 22, 14, .65f);
        Stroke(P(14, 33), P(14, 42), 1.8f, .65f, Gold, .76f, .82f);
        Dot(P(14, 36), 2.4f, Rose, .81f);
        Star(P(14, 42), 8, Gold, .85f);
    }

    void Storey(float y0, float y1, float r, float start, float end)
    {
        for (int side = 0; side < 6; side++)
        {
            Vector3 a = Corner(side, r, y0), b = Corner(side + 1, r, y0);
            Vector3 h = P(0, y1 - y0);
            Stroke(a, a + h, 2.1f, 1.78f, 0x9f3256, start, end);
            Stroke(a, b, 1.8f, 1.8f, Gold, start, start);
            Stroke(a + h, b + h, 1.4f, 1.4f, Ink, end, end);
            Dot(a + h - P(0, 2), 2.23f, Gold, end, 1, .65f);
            // Warm lattice panels sit back from the vermilion posts.
            for (int j = 1; j <= 9; j++)
            {
                var foot = Vector3.Lerp(Corner(side, r * .79f, y0), Corner(side + 1, r * .79f, y0), j / 10f);
                for (int k = 0; k <= 10; k++)
                {
                    int tint = k < 2 || k == 8 || j == 5 ? 0xb7514b : k > 6 ? 0xff9745 : 0xffeb96;
                    Dot(foot + h * (.1f * k), 1.55f, tint, Lerp(start, end, k * .1f), .94f);
                }
            }
            var middle = (a + b + h) * .5f;
            Dot(middle, 13, Gold, end, .47f, 1, Brush.Haze);
        }
    }

    void Roof(float y, float span, float rise, float start)
    {
        // Six concave slopes. The seam jets past the fascia and curls up when she edits.
        for (int face = 0; face < 6; face++)
        {
            for (int i = 0; i <= 12; i++)
            {
                float u = i / 12f;
                float reach = .09f + .91f * u;
                int n = CeilToInt(span * reach / 1.2f);
                for (int j = 0; j < n; j++)
                {
                    float v = (float)j / n;
                    float curl = Pow(Abs(2 * v - 1), 4) * u * u * u;
                    float level = y + rise * (1 - u) * (1 - u) + 5 * curl;
                    float width = reach * span;
                    var p = Vector3.Lerp(Corner(face, width, level), Corner(face + 1, width, level), v);
                    float t = start + (1 - u) * .1f;
                    int tint = i == 12 ? Light : i == 11 ? Gold : j == 0 ? 0xffb650 :
                        i < 4 ? 0x954571 : i < 9 ? 0x633771 : 0x352452;
                    Dot(p, i == 12 ? 1.04f : 1.93f, tint, t, 1, i == 12 ? .9f : 0,
                        Brush.Point, P(0, 4 * curl));
                }
            }
            var hook = Corner(face, span, y + 5);
            Star(hook, 3.7f, Gold, start + .06f, P(0, 4));
            if (y > 5) continue;
            var lantern = Corner(face, span * .83f, y - 6);
            Stroke(lantern, lantern + P(0, 7), .68f, .63f, Gold, start, start);
            Dot(lantern, 9, Rose, start, .68f, 0, Brush.Haze);
            Dot(lantern, 3.1f, 0xff4160, start);
            Dot(lantern, 1.5f, Light, start, 1, 1);
            Stroke(lantern - P(0, 2), lantern - P(0, 6), .93f, .44f, Rose, start, start + .07f);
        }
    }

    void Plum()
    {
        // The dark heartwood and edge light follow the same tapering branch.
        void Branch(Vector3 a, Vector3 b, float width, float t)
        {
            Stroke(a, b, width, width * .61f, Ink, t, t + .084f);
            Stroke(a - P(width * .58f, 0), b - P(width * .28f, 0),
                width * .37f, width * .26f, 0xe08566, t, t + .084f, .9f);
        }
        Vector3 fork = P(-27, -2, 1), bend = P(-21, 9, 2);
        Branch(P(-21, -19), fork, 4.3f, .3f);
        Branch(fork, bend, 3.3f, .38f);
        Branch(bend, P(-29, 20, 1), 2.4f, .46f);

        void Spray(Vector3 stem, Vector3 centre, float span, float t)
        {
            Branch(stem, centre, 1.65f, t);
            for (int i = 0; i < 63; i++)
            {
                float a = i * 2.39996f;
                float r = Sqrt(Rand()) * span;
                var offset = P(Cos(a) * r, Sin(a) * r * .53f + Rand() * 3, (Rand() - .5f) * span);
                float sun = offset.y / span - offset.z * .04f + Rand() * .39f;
                int tint = sun > .67f ? 0xffefcb : sun > .35f ? Petal : sun > -.01f ? Rose : 0x9f2357;
                float time = t + .06f + .1f * (r / span);
                var shift = offset * .32f + P(-1, 1.2f);
                Dot(centre + offset, Rand() * 1.3f + 1.55f, tint, time, .94f, 0, Brush.Flower, shift);
                if (i % 7 == 0) Dot(centre + offset, .98f, Light, time, 1, 1, Brush.Point, shift);
            }
            Dot(centre, span * 1.65f, Rose, t + .1f, .5f, 2, Brush.Haze);
            Star(centre - P(0, 0, 5), 4, Rose, t + .16f);
        }

        Spray(fork, P(-39, 2, -2), 8, .39f);
        Spray(fork, P(-35, 11, 4), 10, .45f);
        Spray(bend, P(-13, 10, -6), 7, .51f);
        Spray(bend, P(-21, 18, 7), 9, .55f);
        Spray(P(-29, 20, 1), P(-39, 20, -3), 8, .59f);
        Spray(P(-29, 20, 1), P(-28, 27, 1), 11, .63f);
        Spray(P(-29, 20, 1), P(-16, 31, 2), 7.5f, .69f);
    }

    static float Ease(float a, float b, float t) => SmoothStep(0, 1, InverseLerp(a, b, t));

    public void Present(Camera camera, Vector3 centre, Vector3 leftPalm, Vector3 rightPalm,
        float bloom, float turn, float revise, float dt, Vector3 head, Vector3 chest)
    {
        if (!root || !camera || !(bloom > .0001f))
        {
            Hide();
            return;
        }
        clock += Clamp(dt, 0, .1f);
        bloom = Clamp01(bloom);
        revise = Clamp01(revise);
        var facing = camera.transform.rotation;
        root.transform.SetPositionAndRotation(centre, facing);
        var inverse = Quaternion.Inverse(facing);
        var hand = inverse * (leftPalm - centre) / Unit;
        var artist = inverse * (rightPalm - centre) / Unit;
        var pose = Quaternion.Euler(-9f, 0, 0) * Quaternion.AngleAxis(turn * Rad2Deg, Vector3.up);
        cameraCentre = camera.orthographic ? Vector3.zero : inverse * (centre - camera.transform.position) / Unit;
        clearX = Max(ProjectX(inverse * (head - centre) / Unit) + 32,
            ProjectX(inverse * (chest - centre) / Unit) + 36);

        count = 0;
        Array.Clear(bins, 0, bins.Length);
        float strength = Ease(0, .09f, bloom);
        for (int i = seeds.Count - 1; i >= 0; i--)
        {
            Seed seed = seeds[i];
            float age = bloom - seed.time;
            bool traveller = i % 13 == 0 && seed.brush == Brush.Point;
            if (age < (traveller ? -.19f : -.04f)) continue;
            Vector3 p = pose * (seed.home + seed.edit * revise);
            float size = seed.size;
            Color32 c = seed.color;
            float alpha = 1;

            if (age < .08f)
            {
                float arrival = Ease(-.04f, .08f, age);
                if (traveller)
                {
                    float u = Ease(-.19f, .08f, age);
                    float arc = Sin(PI * u), a = 5 * u + seed.phase * .45f;
                    p = Vector3.Lerp(hand, p, u) + P(25 * Cos(a), 11, 18 * Sin(a)) * arc;
                    c = Color32.Lerp(RGB(Light), c, arrival);
                    size = Lerp(1.27f, size, arrival);
                    alpha = .65f * Ease(0, .27f, u) + .35f * arrival;
                }
                else
                {
                    p += P(Cos(seed.phase) * 4, -7, 0) * (1 - arrival);
                    alpha = arrival;
                }
            }
            if (seed.brush == Brush.Spark)
                size *= .84f + .23f * Sin(clock * 2.75f + seed.phase);
            if (traveller && age < .08f)
                alpha *= Lerp(Clearance(p, size), 1, Ease(.01f, .08f, age));
            StampAt(p, size, seed.brush == Brush.Spark ? 1.34f * size : size,
                c, alpha * strength, seed.brush, seed.front);
        }

        Weave(hand, pose * P(0, -34), -1, strength * (1 - .8f * Ease(.5f, .98f, bloom)));
        // Revise is accumulated work and survives inspection and a lost hold.
        // Only new work can light the working palm. A hidden hand must never
        // leave a detached length of thread on the other side of the face.
        float rate = haveRevision && dt > 0 ? (revise - previousRevision) / dt : 0;
        previousRevision = revise;
        haveRevision = true;
        float working = Ease(0, .065f, rate) * Ease(.8f, 1, bloom);
        Weave(artist, pose * P(-32, -16), 1, working * Clearance(artist, 3));
        Moonrise(pose, revise * Ease(.25f, .8f, bloom), working);
        Starlight(pose, strength, bloom, revise);
        Upload();
        if (!root.activeSelf) root.SetActive(true);
    }

    // Compare in the plane of the garden. The hands and face can differ in
    // depth enough that their world-space x alone is misleading.
    float ProjectX(Vector3 point)
    {
        if (cameraCentre.z <= 0) return point.x;
        return (point.x * cameraCentre.z - cameraCentre.x * point.z) / Max(1, cameraCentre.z + point.z);
    }

    float Clearance(Vector3 point, float radius) => Ease(0, 9, ProjectX(point) - clearX - radius);

    // Bend toward the garden, never back toward the face.
    void Weave(Vector3 palm, Vector3 tip, float side, float strength)
    {
        if (strength < .005f || palm.sqrMagnitude > 360 * 360) return;
        var tangent = tip - palm;
        var normal = P(-tangent.y, tangent.x).normalized;
        if (normal.x * side < 0) normal = -normal;
        float width = Min(11, tangent.magnitude * .24f);
        for (int i = 0; i < 64; i++)
        {
            float u = Repeat(i * .618034f + clock * .44f, 1);
            float phase = 6 * u + i % 2 * PI + clock * 1.3f;
            float arc = Sin(u * PI);
            float bend = width * (side * .65f + Cos(phase) * .43f);
            var p = Vector3.Lerp(palm, tip, u) + (normal * bend + P(0, 0, Sin(phase) * 7)) * arc;
            float r = i % 19 == 0 ? 3.8f : i % 4 == 0 ? 1.72f : 1;
            StampAt(p, r, r, RGB(i % 2 == 0 ? Light : Rose), arc * strength * Clearance(p, r),
                i % 19 == 0 ? Brush.Spark : Brush.Point);
        }
        StampAt(palm, 12, 11, RGB(Gold), strength * .74f * Clearance(palm, 12), Brush.Haze);
    }

    void Moonrise(Quaternion pose, float edit, float working)
    {
        if (edit < .01f) return;
        // Fixed spacing avoids stacking a whole arc of lights at the tip
        // when only the first few percent of the ornament are complete.
        int last = CeilToInt(119 * edit);
        for (int i = 0; i <= last; i++)
        {
            float u = Min(edit, i / 119f);
            float a = u * 2.09f;
            var p = pose * P(-56 + 60 * (1 - Cos(a)), 24 + 21 * Sin(a) + 5 * Sin(2 * a), 25 * Sin(a));
            float r = Lerp(.7f, 1.45f, Sin(PI * u));
            float alpha = Clearance(p, r) * Ease(.01f, .16f, edit);
            StampAt(p, r, r, RGB(i % 3 == 0 ? Light : Gold), alpha, Brush.Point);
            if (i % 4 == 0)
                StampAt(p, 8, 8, RGB(Gold), edit * .33f * Clearance(p, 8), Brush.Haze);
            if (i == last)
            {
                float pulse = working * (.82f + .18f * Sin(clock * 4.1f));
                float shine = Max(pulse, edit);
                StampAt(p, 14, 14, RGB(Rose), shine * .8f * Clearance(p, 14), Brush.Haze);
                StampAt(p, 6, 9, RGB(Light), shine * Clearance(p, 6), Brush.Spark, 1);
            }
        }
    }

    void Starlight(Quaternion pose, float strength, float bloom, float revise)
    {
        // Broken strands circle in front of and behind the crescent.
        for (int i = 0; i < 118; i++)
        {
            float u = i / 118f;
            float a = u * Tau + clock * .56f;
            float r = 48 + 2.5f * Sin(5 * a + clock * .76f);
            var p = pose * P(11 + r * Cos(a), -17 + 12 * Cos(a) + 5 * Sin(2 * a), r * Sin(a) * .7f);
            float light = Abs(Cos(u * 3 * PI));
            float radius = i % 39 == 0 ? 4.5f : .81f + .78f * light;
            float alpha = strength * light * light * (.95f - .21f * bloom);
            StampAt(p, radius, radius * 1.2f, RGB(i % 5 == 0 ? Jade : Light),
                alpha * Clearance(p, radius), i % 39 == 0 ? Brush.Spark : Brush.Point);
        }
        float petals = Ease(.56f, .92f, bloom);
        if (petals <= 0) return;
        for (int i = 0; i < 30; i++)
        {
            float u = Repeat(clock * (.135f + i % 4 * .015f) + i * .618034f, 1);
            float a = u * 6 + 2.4f * i;
            float x = -30 + 12 * Sin(i * 1.8f) + 9 * Sin(a) + (24 + revise * 27) * u;
            Vector3 p = pose * P(x, 31 - 57 * u + Sin(a) * 3, -12 + 14 * Cos(a));
            StampAt(p, 1.67f, .75f + .6f * Sin(a * 2), RGB(i % 2 == 0 ? Petal : Rose),
                petals * Sin(u * PI) * Clearance(p, 1.67f), Brush.Point);
        }
    }

    // Sprites/Default writes premultiplied colour for the overlay resolve.
    // Bucketed painter order keeps the two sides of the turning roof distinct.
    void StampAt(Vector3 p, float width, float height, Color32 c, float alpha, Brush brush, float front = 0)
    {
        if (alpha < .006f) return;
        int bin = Clamp(RoundToInt((p.z - front) * 3) + 256, 0, bins.Length - 1);
        c.a = (byte)(c.a * Clamp01(alpha));
        stamps[count] = new Stamp { point = p, width = width, height = height,
            color = c, brush = brush, next = bins[bin] };
        bins[bin] = ++count;
    }

    void Upload()
    {
        int v = 0;
        for (int b = bins.Length - 1; b >= 0; b--)
        for (int k = bins[b]; k != 0; k = stamps[k - 1].next)
        {
            var s = stamps[k - 1];
            var p = s.point;
            float x = s.width, y = s.height;
            vertices[v] = (p - P(x, y)) * Unit;
            vertices[v + 1] = (p + P(-x, y)) * Unit;
            vertices[v + 2] = (p + P(x, y)) * Unit;
            vertices[v + 3] = (p + P(x, -y)) * Unit;
            float left = (int)s.brush * .25f;
            uv[v] = new Vector2(left, 0);
            uv[v + 1] = new Vector2(left, 1);
            uv[v + 2] = new Vector2(left + .25f, 1);
            uv[v + 3] = new Vector2(left + .25f, 0);
            colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = s.color;
            v += 4;
        }
        mesh.Clear();
        mesh.SetVertices(vertices, 0, v);
        mesh.SetUVs(0, uv, 0, v);
        mesh.SetColors(colors, 0, v);
        mesh.SetTriangles(indices, 0, count * 6, 0);
    }

    public void Hide()
    {
        haveRevision = false;
        if (root && root.activeSelf) root.SetActive(false);
    }

    public void Dispose()
    {
        Hide();
        Release(root);
        Release(mesh);
        Release(material);
        Release(atlas);
        root = null;
        mesh = null;
        material = null;
        atlas = null;
    }

    static void Release(Object item)
    {
        if (!item) return;
        if (Application.isPlaying) Object.Destroy(item);
        else Object.DestroyImmediate(item);
    }
}
#endif
