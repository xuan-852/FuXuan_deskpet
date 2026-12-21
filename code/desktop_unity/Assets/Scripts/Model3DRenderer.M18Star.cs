#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// A separate object in the overlay camera's depth buffer. No animator,
// colliders, additional camera or changes to the avatar's materials.
internal sealed class M18StarView : IDisposable
{
    public M18Star Body { get; } = new M18Star();
    public bool Available => node != null;

    GameObject node;
    Mesh mesh;
    Texture2D palette;
    Material material;

    public M18StarView()
    {
        var shader = Shader.Find("FuXuan/AnimeToon");
        if (shader == null || !shader.isSupported) return;
        try
        {
            const HideFlags flags = HideFlags.HideAndDontSave;
            node = new GameObject("M18 faceted star") { layer = FuXuan3DDefaults.ModelLayer, hideFlags = flags };
            node.SetActive(false);
            mesh = new Mesh { name = "M18 star-cut gem", hideFlags = flags };
            CutGem(mesh);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;

            // One texel per facet colour: plum enamel edge, alternating gold
            // bevels and a contrasting cut aquamarine inset. No emission.
            palette = new Texture2D(8, 1, TextureFormat.RGBA32, false)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = flags };
            palette.SetPixels32(new[]
            {
                new Color32(62, 28, 83, 255), new Color32(125, 54, 101, 255),
                new Color32(255, 228, 156, 255), new Color32(210, 119, 55, 255),
                new Color32(255, 249, 212, 255), new Color32(31, 59, 107, 255),
                new Color32(26, 170, 176, 255), new Color32(172, 255, 243, 255)
            });
            palette.Apply(false, true);
            material = new Material(shader) { mainTexture = palette, hideFlags = flags };
            material.SetFloat("_OutlineEnable", 0);
            material.SetFloat("_ToonRampStrength", 0);
            material.SetFloat("_RimStrength", 0);
            material.SetFloat("_Warmth", 0);
            material.SetFloat("_Saturation", 1);
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Clockwise as seen from the overlay camera at -Z. Split vertices keep
    // the normals hard, so turning the solid changes each facet's shading.
    static void CutGem(Mesh gem)
    {
        const int sectors = 8;
        const int count = sectors * 6 * 3;
        var vertices = new Vector3[count];
        var triangles = new int[count];
        var uv = new Vector2[count];
        int cursor = 0;

        void Vertex(Vector3 v, int colour)
        {
            vertices[cursor] = v;
            triangles[cursor] = cursor;
            uv[cursor++] = new Vector2((colour + .5f) / 8, .5f);
        }
        void Face(Vector3 a, Vector3 b, Vector3 c, int colour)
        {
            Vertex(a, colour);
            Vertex(b, colour);
            Vertex(c, colour);
        }
        Vector3 Ring(int i, float radius, float depth)
        {
            float angle = (i % sectors) * Mathf.PI * .25f;
            return new Vector3(Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius, depth);
        }
        Vector3 Rim(int i, float scale, float depth) =>
            Ring(i, M18Star.Radius * scale * (i % 2 != 0 ? .54f : i % 4 == 0 ? 1f : .89f), depth);
        Vector3 Inset(int i) => Ring(i, M18Star.CoreRadius * (i % 2 == 0 ? 1.04f : .86f), -.020f);

        for (int i = 0; i < sectors; i++)
        {
            Vector3 a = Rim(i, 1, 0), b = Rim(i + 1, 1, 0);
            Vector3 c = Rim(i, .82f, -.008f), d = Rim(i + 1, .82f, -.008f);
            Vector3 e = Inset(i), f = Inset(i + 1);
            Face(Vector3.forward * .034f, b, a, i % 2);
            Face(a, b, d, 0);
            Face(a, d, c, i % 2);
            Face(c, d, f, i % 2 == 0 ? 3 : 2);
            Face(c, f, e, i == 7 || i == 1 ? 4 : i % 2 == 0 ? 2 : 3);
            Face(new Vector3(-.003f, .005f, -.034f), e, f, i >= 6 ? 7 : i >= 2 && i < 5 ? 5 : 6);
        }
        gem.vertices = vertices;
        gem.uv = uv;
        gem.triangles = triangles;
        gem.RecalculateNormals();
        gem.RecalculateBounds();
        gem.UploadMeshData(true);
    }

    public void Present(Vector3 stageOrigin, bool visible = true)
    {
        if (node == null) return;
        bool show = visible && Body.Ready;
        if (show) node.transform.SetPositionAndRotation(stageOrigin + Body.Position,
            Quaternion.Euler(Body.Tilt) * Quaternion.AngleAxis(Body.Roll * Mathf.Rad2Deg, Vector3.forward));
        if (node.activeSelf != show) node.SetActive(show);
    }

    public void Dispose()
    {
        if (node != null) node.SetActive(false);
        Release(node);
        Release(mesh);
        Release(material);
        Release(palette);
        node = null;
        mesh = null;
        material = null;
        palette = null;
        Body.Reset();
    }

    static void Release(Object item)
    {
        if (item == null) return;
        if (Application.isPlaying) Object.Destroy(item);
        else Object.DestroyImmediate(item);
    }
}
#endif
