#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

internal sealed partial class AstralView
{
    // point includes the caller's isolatedWorldOrigin. The submitted level
    // alone sets radiance and aperture; a stationary signal stays still.
    public void FieldMote(Vector3 point, float level, float dt)
    {
        if (!Ready) return;
        Begin(point);
        float light = Mathf.Clamp01(level);
        float radius = Mathf.Lerp(.061f, .079f, light);
        float pearl = Mathf.Lerp(.017f, .028f, light);
        Color32 jade = Color32.Lerp(new Color32(29, 138, 152, 239),
            new Color32(68, 228, 215, 252), light);
        Color32 ice = Color32.Lerp(new Color32(134, 223, 207, 255),
            new Color32(219, 255, 242, 255), light);
        Color32 deep = new Color32(17, 68, 94, 245);
        Color32 gilt = new Color32(255, 221, 148, 245);
        Halo(Vector3.zero, radius * 1.46f, Fade(jade, .21f + .30f * light));

        // An open jade crescent, cut across a rounded ridge. Keep the
        // reflected edge on the inside legible at native desktop scale.
        const int cuts = 32;
        for (int j = 0; j <= cuts; ++j)
        {
            float t = (float)j / cuts;
            float a = (.245f + .765f * t) * Tau;
            float mass = Mathf.Sin(t * Mathf.PI);
            Vector3 ray = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
            var rim = ray * radius + Vector3.forward * (ray.x - ray.y) * .011f;
            var width = ray * (radius * (.054f + .45f * mass));
            var crest = rim - width * .40f + Vector3.back * (.021f * mass);
            float key = .5f + .35f * (ray.y - ray.x);
            Color32 edge = Color32.Lerp(gilt, deep, Mathf.Clamp01(4 * mass));
            int n = Point(rim, edge);
            Point(crest, Color32.Lerp(jade, ice, key));
            Point(rim - width * .83f, Color32.Lerp(deep, jade, 1 - key));
            Point(rim - width, Color32.Lerp(gilt, Cream, key));
            if (j == 0) continue;
            for (int k = n; k < n + 3; ++k)
            {
                Face(k - 4, k - 3, k);
                Face(k, k - 3, k + 1);
            }
        }

        // A separate pearl with a domed surface, dark lower rim and a
        // single offset catchlight. Its centre is the supplied field point.
        Halo(Vector3.zero, pearl * 2.2f, Fade(ice, .28f + .50f * light));
        int crown = Point(Vector3.back * pearl, Color32.Lerp(ice, Cream, light));
        for (int j = 0; j <= 16; ++j)
        {
            float a = Tau * j / 16;
            var ray = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
            float key = .5f + .35f * (ray.y - ray.x);
            int n = Point((ray * .70f + Vector3.back * .71f) * pearl,
                Color32.Lerp(jade, ice, key));
            Point(ray * pearl, Color32.Lerp(deep, jade, key));
            if (j == 0) continue;
            Face(crown, n - 2, n);
            Face(n - 2, n - 1, n);
            Face(n, n - 1, n + 1);
        }
        Halo(new Vector3(-.31f, .36f, -.93f) * pearl, pearl * .55f, Cream);
        mesh.Clear();
        mesh.SetVertices(points);
        mesh.SetColors(colours);
        mesh.SetTriangles(indices, 0, true);
    }
}
#endif
