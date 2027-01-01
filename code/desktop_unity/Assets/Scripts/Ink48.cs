#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

internal sealed partial class R41Bloom
{
    [FxExport("ink.stars48")]
    static FxUnit Stars48() => FxUnit.Provide("ink.stars48", FxDomain.Startup, FxRuntime.Ink41,
        _ => GalleryFactory48(() => Packet47("local")));

    static Func<R41Bloom> GalleryFactory48(Func<byte[]> local) => new Gallery47(local, Orrery48).Next;

    // A model in the same unit ball as the rest of the gallery. Its only
    // outputs are markable sites and real features on those sites. The studio
    // decides what to look at, where to reach and whether the sphere turns.
    static Design47 Orrery48()
    {
        var dust = new List<Site47>(820);
        var stars = new List<int>(10);
        void Add(Vector3 p, Color32 hue, float intensity, float scale, bool rim = true) =>
            dust.Add(new Site47 { Point = p, Hue = hue, Power = intensity, Scale = scale, Edge = rim });

        // Three differently inclined bands. Keep the space between them dark.
        var ecliptic = Quaternion.AngleAxis(-17, Vector3.forward) * Quaternion.AngleAxis(29, Vector3.right);
        var lunar = Quaternion.AngleAxis(36, Vector3.forward) * Quaternion.AngleAxis(-58, Vector3.right);
        var polar = Quaternion.AngleAxis(75, Vector3.forward) * Quaternion.AngleAxis(54, Vector3.right);
        static Vector3 Ray(Quaternion plane, float angle) => plane * new Vector3(Cos(angle), Sin(angle), 0);

        Vector3 Star(Quaternion plane, float radius, float angle, int hue, float size)
        {
            var p = radius * Ray(plane, angle);
            stars.Add(dust.Count);
            Add(p, RGB(hue), 1, size);
            return p;
        }

        // All ten anchors sit off-axis. Pulling at the sun itself would have
        // zero leverage and give no useful direction for a better view.
        var azure = Star(ecliptic, .842f, 3.77f, 0x52cffd, 1.69f);
        Star(ecliptic, .842f, 2.62f, 0xffcc89, 1.08f);
        Star(ecliptic, .842f, 1.42f, 0xffdfad, 1.27f);
        Star(ecliptic, .842f, .15f, 0xffb479, 1.03f);
        Star(ecliptic, .842f, 5.04f, 0xffdd9a, 1.13f);
        var rose = Star(lunar, .703f, .56f, 0xff8ba4, 1.49f);
        Star(lunar, .703f, 1.99f, 0x8deaff, 1.13f);
        Star(lunar, .703f, 3.38f, 0xb4cfff, 1.06f);
        Star(lunar, .703f, 4.86f, 0x86dcff, 1.24f);
        Star(polar, .501f, 5.83f, 0xf3c1ff, 1.21f);

        void Band(Quaternion plane, float radius, int count, int shade, int glint, float power)
        {
            var normal = plane * Vector3.forward;
            for (int i = 0; i < count; ++i)
            {
                int n = dust.Count;
                float a = Tau * (i + .4f * Noise43(n, 48)) / count;
                float ribbon = .5f + .5f * Cos(3 * a + 12 * radius);
                float grain = Noise43(n, 49);
                // Mostly a fine arc, with occasional grains lifting out of plane.
                float spread = .007f + .069f * Pow(Noise43(n, 50), 6);
                var p = (radius + spread * (2 * Noise43(n, 51) - 1)) * Ray(plane, a)
                    + spread * (2 * Noise43(n, 52) - 1) * normal;
                Add(p, Tint(shade, glint, .63f * ribbon + .37f * grain),
                    power * (.31f + .38f * ribbon + .31f * grain), .67f + .44f * grain * grain);
            }
        }
        Band(ecliptic, .842f, 184, 0xda704a, 0xffe89c, 1);
        Band(lunar, .703f, 148, 0x466bda, 0x81fcff, .94f);
        Band(polar, .501f, 96, 0x8845af, 0xf8baff, .71f);

        // Gilded divisions on the outside of the astrolabe. Every grain
        // still needs its own brush receipt and can lift off the rim.
        for (int i = 0; i < 48; ++i)
        {
            var ray = Ray(ecliptic, Tau * i / 48);
            bool major = i % 4 == 0;
            Add(.912f * ray, RGB(major ? 0xffedac : 0xf3995a), major ? .98f : .61f, major ? 1.25f : .76f);
            if (major) Add(.882f * ray, RGB(0xffc276), .75f, .82f);
        }

        // Fibonacci shells give the sun and its moons volume even edge-on.
        // Moonlight falls off towards the hemisphere facing away from the sun.
        void Globe(Vector3 centre, float radius, int count, int shade, int glow, bool sun = false)
        {
            var inward = -centre.normalized;
            for (int i = 0; i < count; ++i)
            {
                float y = 1 - (2f * i + 1) / count;
                float r = Sqrt(1 - y * y);
                float a = i * 2.399963f;
                var normal = new Vector3(r * Cos(a), y, r * Sin(a));
                float light = sun ? Noise43(i, 53) : .5f + .5f * Vector3.Dot(normal, inward);
                float shell = sun ? .25f + .75f * Noise43(i, 54) : .96f;
                Add(centre + radius * shell * normal, Tint(shade, glow, light),
                    sun ? .65f + .35f * light : .14f + .86f * light * light,
                    .68f + .45f * light, sun || light > .62f);
            }
        }
        Globe(azure, .081f, 58, 0x326bd6, 0xa0ffec);
        Globe(rose, .063f, 42, 0x982f94, 0xffc48e);
        Globe(Vector3.zero, .114f, 88, 0xff7d36, 0xffefa0, true);
        for (int arm = 0; arm < 8; ++arm)
        {
            var ray = Ray(ecliptic, arm * PI / 4);
            float length = arm % 4 == 2 ? .299f : arm % 2 == 0 ? .232f : .15f;
            for (int j = 0; j < 8; ++j)
            {
                float u = j / 7f;
                Add(ray * Lerp(.045f, length, u), Tint(0xfff5bf, 0xff853d, u),
                    1 - .67f * u, 1.32f - .73f * u);
            }
        }

        return new Design47("orrery", dust.ToArray(), stars.ToArray());
    }
}
#endif
