using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FuXuanPet.StarMaking
{
    /// <summary>
    /// Procedural additive-looking alpha-blended halo and crisp star-seal geometry
    /// on ModelLayer (30), rendered by the existing overlay camera. Two draw calls
    /// total (soft radial halos + crisp vector strokes), rebuilt per frame from
    /// Begin()/primitive calls/End(). Never writes to animator bones.
    /// </summary>
    public sealed class StarSealView : IDisposable
    {
        private readonly int _layer;
        private readonly GameObject _node;
        private readonly Mesh _haloMesh, _lineMesh;
        private readonly Material _haloMat, _lineMat;
        private readonly MeshRenderer _haloRenderer, _lineRenderer;
        private static Texture2D _radialTexture;

        private readonly List<Vector3> _haloVerts = new List<Vector3>(256);
        private readonly List<Color> _haloColors = new List<Color>(256);
        private readonly List<Vector2> _haloUvs = new List<Vector2>(256);
        private readonly List<int> _haloTris = new List<int>(512);

        private readonly List<Vector3> _lineVerts = new List<Vector3>(2048);
        private readonly List<Color> _lineColors = new List<Color>(2048);
        private readonly List<Vector2> _lineUvs = new List<Vector2>(2048);
        private readonly List<int> _lineTris = new List<int>(4096);
        private bool _disposed;

        public StarSealView(int layer)
        {
            _layer = layer;
            Shader shader = Shader.Find("Sprites/Default");
            const HideFlags flags = HideFlags.HideAndDontSave;
            _node = new GameObject("FuXuanStarSealView") { layer = _layer, hideFlags = flags };
            _node.transform.position = Vector3.zero;

            _haloMesh = new Mesh { name = "StarSealHalos", hideFlags = flags };
            _haloMesh.MarkDynamic();
            _lineMesh = new Mesh { name = "StarSealLines", hideFlags = flags };
            _lineMesh.MarkDynamic();

            EnsureRadialTexture();
            _haloMat = new Material(shader) { mainTexture = _radialTexture, renderQueue = 3090, hideFlags = flags };
            _lineMat = new Material(shader) { mainTexture = Texture2D.whiteTexture, renderQueue = 3095, hideFlags = flags };

            _haloRenderer = CreateRendererPart("StarSealHalos", _haloMesh, _haloMat);
            _lineRenderer = CreateRendererPart("StarSealLines", _lineMesh, _lineMat);
            _haloRenderer.gameObject.layer = _layer;
            _lineRenderer.gameObject.layer = _layer;
        }

        private MeshRenderer CreateRendererPart(string name, Mesh mesh, Material material)
        {
            var child = new GameObject(name) { layer = _layer, hideFlags = HideFlags.HideAndDontSave };
            child.transform.SetParent(_node.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            return renderer;
        }

        private static void EnsureRadialTexture()
        {
            if (_radialTexture != null) return;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "StarSealRadialGlow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size * 2f - 1f;
                float ny = (y + 0.5f) / size * 2f - 1f;
                float r2 = nx * nx + ny * ny;
                float falloff = r2 >= 1f ? 0f : Mathf.Pow(1f - r2, 2.2f);
                // Slight core lift so small motes stay legible after alpha blending.
                float a = Mathf.Clamp01(falloff * 1.25f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            _radialTexture = tex;
        }

        public bool Available => !_disposed && _node != null;

        public void Begin()
        {
            _haloVerts.Clear(); _haloColors.Clear(); _haloUvs.Clear(); _haloTris.Clear();
            _lineVerts.Clear(); _lineColors.Clear(); _lineUvs.Clear(); _lineTris.Clear();
        }

        public void Glow(Vector3 center, Vector3 right, Vector3 up, float radius, Color color)
        {
            if (color.a <= 0.002f || radius <= 0f) return;
            Vector3 r = right * radius, u = up * radius;
            Vector3 p0 = center - r - u, p1 = center + r - u, p2 = center + r + u, p3 = center - r + u;
            int baseIndex = _haloVerts.Count;
            _haloVerts.Add(p0); _haloVerts.Add(p1); _haloVerts.Add(p2); _haloVerts.Add(p3);
            for (int i = 0; i < 4; i++) _haloColors.Add(color);
            _haloUvs.Add(new Vector2(0, 0)); _haloUvs.Add(new Vector2(1, 0));
            _haloUvs.Add(new Vector2(1, 1)); _haloUvs.Add(new Vector2(0, 1));
            AddQuadIndices(_haloTris, baseIndex);
        }

        public void Segment(Vector3 a, Vector3 b, float width, Color color, Vector3 forward)
        {
            if (color.a <= 0.002f) return;
            Vector3 delta = b - a;
            float len = delta.magnitude;
            if (len < 1e-5f) return;
            Vector3 perp = Vector3.Cross(forward, delta / len).normalized * (width * 0.5f);
            AddLineQuad(a - perp, a + perp, b + perp, b - perp, color);
        }

        public void Diamond(Vector3 center, Vector3 right, Vector3 up, float radius, Color color)
        {
            if (color.a <= 0.002f) return;
            Vector3 top = center + up * radius, rightP = center + right * radius;
            Vector3 bottom = center - up * radius, left = center - right * radius;
            int baseIndex = _lineVerts.Count;
            _lineVerts.Add(center); _lineVerts.Add(top); _lineVerts.Add(rightP); _lineVerts.Add(bottom); _lineVerts.Add(left);
            for (int i = 0; i < 5; i++) { _lineColors.Add(color); _lineUvs.Add(new Vector2(0.5f, 0.5f)); }
            _lineTris.Add(baseIndex); _lineTris.Add(baseIndex + 1); _lineTris.Add(baseIndex + 2);
            _lineTris.Add(baseIndex); _lineTris.Add(baseIndex + 2); _lineTris.Add(baseIndex + 3);
            _lineTris.Add(baseIndex); _lineTris.Add(baseIndex + 3); _lineTris.Add(baseIndex + 4);
            _lineTris.Add(baseIndex); _lineTris.Add(baseIndex + 4); _lineTris.Add(baseIndex + 1);
        }

        public void Mote(Vector3 center, Vector3 right, Vector3 up, float size, Color color)
        {
            if (color.a <= 0.002f) return;
            Glow(center, right, up, size * 3.2f, new Color(color.r, color.g, color.b, color.a * 0.5f));
            Diamond(center, right, up, size, color);
        }

        public void Ring(Vector3 center, Vector3 right, Vector3 up, float radius, float thickness,
            Color color, int segments, float arcStart = 0f, float arcSweep = 6.2831853f)
        {
            if (color.a <= 0.002f || radius <= 0f || segments <= 0 || arcSweep <= 0f) return;
            int count = Mathf.Max(1, Mathf.RoundToInt(segments * Mathf.Clamp01(arcSweep / 6.2831853f)));
            float step = arcSweep / count;
            Vector3 normal = Vector3.Cross(right, up).normalized;
            for (int i = 0; i < count; i++)
            {
                float a0 = arcStart + step * i;
                float a1 = a0 + step * 0.92f; // tiny gap reads as astrolabe rune dashes
                Vector3 p0 = center + right * (Mathf.Cos(a0) * radius) + up * (Mathf.Sin(a0) * radius);
                Vector3 p1 = center + right * (Mathf.Cos(a1) * radius) + up * (Mathf.Sin(a1) * radius);
                Segment(p0, p1, thickness, color, normal);
            }
        }

        /// <summary>Four-pointed astrolabe seal (✦) outline plus inner diamond.</summary>
        public void FourStar(Vector3 center, Vector3 right, Vector3 up, float outer, float inner,
            float angleRad, Color color, float thickness, Vector3 forward)
        {
            if (color.a <= 0.002f) return;
            var points = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                float angle = angleRad + i * Mathf.PI * 0.25f;
                float r = (i % 2 == 0) ? outer : inner;
                points[i] = center + right * (Mathf.Cos(angle) * r) + up * (Mathf.Sin(angle) * r);
            }
            for (int i = 0; i < 8; i++)
                Segment(points[i], points[(i + 1) % 8], thickness, color, forward);
            Ring(center, right, up, inner * 1.32f, thickness * 0.7f, color, 16, angleRad * 0.5f, 5.5f);
            Diamond(center, right, up, inner * 0.85f, new Color(color.r, color.g, color.b, color.a * 0.85f));
        }

        private void AddLineQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Color color)
        {
            int baseIndex = _lineVerts.Count;
            _lineVerts.Add(p0); _lineVerts.Add(p1); _lineVerts.Add(p2); _lineVerts.Add(p3);
            for (int i = 0; i < 4; i++) { _lineColors.Add(color); _lineUvs.Add(new Vector2(0.5f, 0.5f)); }
            AddQuadIndices(_lineTris, baseIndex);
        }

        private static void AddQuadIndices(List<int> tris, int baseIndex)
        {
            tris.Add(baseIndex); tris.Add(baseIndex + 2); tris.Add(baseIndex + 1);
            tris.Add(baseIndex); tris.Add(baseIndex + 3); tris.Add(baseIndex + 2);
        }

        public void End()
        {
            if (_disposed) return;
            Upload(_haloMesh, _haloVerts, _haloColors, _haloUvs, _haloTris, _haloRenderer);
            Upload(_lineMesh, _lineVerts, _lineColors, _lineUvs, _lineTris, _lineRenderer);
        }

        private static void Upload(Mesh mesh, List<Vector3> verts, List<Color> colors,
            List<Vector2> uvs, List<int> tris, MeshRenderer renderer)
        {
            mesh.Clear();
            if (verts.Count == 0 || tris.Count == 0)
            {
                renderer.enabled = false;
                return;
            }
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, false);
            mesh.RecalculateBounds();
            renderer.enabled = true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_haloRenderer != null) _haloRenderer.enabled = false;
            if (_lineRenderer != null) _lineRenderer.enabled = false;
            foreach (var obj in new Object[] { _haloMesh, _lineMesh, _haloMat, _lineMat, _node })
                if (obj != null) Object.Destroy(obj);
        }
    }
}
