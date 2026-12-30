using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FuXuanPet.StarArray
{
    // Batched billboard glow renderer for the star swarm (model layer 30, camera facing -Z toward viewer).
    // Consumes pure particle arrays; never touches character bones or desktop pixels.
    public sealed partial class StarArrayRenderer : IDisposable
    {
        readonly int layer;
        readonly GameObject root;
        readonly Mesh mesh;
        readonly Material material;
        readonly Texture2D falloff;

        readonly List<Vector3> verts = new List<Vector3>(24000);
        readonly List<Vector2> uvs = new List<Vector2>(24000);
        readonly List<Color> colors = new List<Color>(24000);
        readonly List<int> tris = new List<int>(72000);

        // Condensed star crystal (procedural double-pyramid star core)
        readonly GameObject coreGo;
        readonly Mesh coreMesh;
        readonly Material coreMat;
        readonly GameObject coreInnerGo;
        readonly Mesh coreInnerMesh;
        readonly Material coreInnerMat;

        float clock;

        public bool Ready { get; }
        internal Vector3? NameStar { get; set; }
        float starReveal;

        public StarArrayRenderer(int modelLayer)
        {
            layer = modelLayer;
            Shader shader = Shader.Find("Sprites/Default");
            Ready = shader != null;
            const HideFlags flags = HideFlags.HideAndDontSave;
            root = new GameObject("StarArraySwarm") { layer = layer, hideFlags = flags };

            falloff = new Texture2D(64, 64, TextureFormat.RGBA32, false)
            { hideFlags = flags, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float d = new Vector2(x - 31.5f, y - 31.5f).magnitude / 31.5f;
                // Flat hot core out to d=0.30 then smooth exponential-like falloff: crisp star pinpoints, not blurry squares
                float a = d >= 1f ? 0f : (d < 0.30f ? 1f : Mathf.Pow(1f - (d - 0.30f) / 0.70f, 2.1f));
                falloff.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(a)));
            }
            falloff.Apply(false, false);

            material = new Material(shader) { mainTexture = falloff, hideFlags = flags, renderQueue = 3100 };
            mesh = new Mesh { name = "StarArrayDynamicGlow", hideFlags = flags, indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = root.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            root.SetActive(false);

            // Outer golden star crystal
            coreMesh = BuildOctaStar(0.024f, 0.042f, 0.018f);
            coreMat = new Material(shader) { mainTexture = Texture2D.whiteTexture, hideFlags = flags, renderQueue = 3095 };
            coreGo = new GameObject("StarArrayCoreOuter") { layer = layer, hideFlags = flags };
            coreGo.transform.SetParent(root.transform, false);
            coreGo.AddComponent<MeshFilter>().sharedMesh = coreMesh;
            var cr = coreGo.AddComponent<MeshRenderer>();
            cr.sharedMaterial = coreMat;
            cr.shadowCastingMode = ShadowCastingMode.Off;

            coreInnerMesh = BuildOctaStar(0.013f, 0.026f, 0.011f);
            coreInnerMat = new Material(shader) { mainTexture = Texture2D.whiteTexture, hideFlags = flags, renderQueue = 3096 };
            coreInnerGo = new GameObject("StarArrayCoreInner") { layer = layer, hideFlags = flags };
            coreInnerGo.transform.SetParent(coreGo.transform, false);
            coreInnerGo.AddComponent<MeshFilter>().sharedMesh = coreInnerMesh;
            var cir = coreInnerGo.AddComponent<MeshRenderer>();
            cir.sharedMaterial = coreInnerMat;
            cir.shadowCastingMode = ShadowCastingMode.Off;
            coreInnerGo.SetActive(false);
            coreGo.SetActive(false);
        }

        static Mesh BuildOctaStar(float rx, float halfH, float rz)
        {
            // 4 side points on diamond ring + top/bottom apex
            var m = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            Vector3 top = new Vector3(0, halfH, 0), bot = new Vector3(0, -halfH * 0.72f, 0);
            Vector3 p0 = new Vector3(rx, 0, 0), p1 = new Vector3(0, 0, -rz), p2 = new Vector3(-rx, 0, 0), p3 = new Vector3(0, 0, rz);
            var v = new List<Vector3>();
            var tr = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c) { int i = v.Count; v.Add(a); v.Add(b); v.Add(c); tr.Add(i); tr.Add(i + 1); tr.Add(i + 2); }
            Vector3[] ring = { p0, p1, p2, p3 };
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = ring[i], b = ring[(i + 1) % 4];
                Tri(top, a, b); Tri(bot, b, a);
            }
            m.SetVertices(v);
            var uv = new Vector2[v.Count];
            for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(0.5f, 0.5f);
            m.SetUVs(0, new List<Vector2>(uv));
            m.SetTriangles(tr, 0); m.RecalculateNormals();
            return m;
        }

        static Color[] PaletteColors(StarPalette p)
        {
            switch (p)
            {
                case StarPalette.GoldenLotus:
                    return new[] { new Color(1f, 0.74f, 0.32f), new Color(1f, 0.36f, 0.25f), new Color(1f, 0.90f, 0.62f) };
                case StarPalette.LunarViolet:
                    return new[] { new Color(0.66f, 0.50f, 1f), new Color(0.42f, 0.90f, 1f), new Color(0.96f, 0.66f, 0.94f) };
                default:
                    return new[] { new Color(0.36f, 0.94f, 0.85f), new Color(1f, 0.80f, 0.36f), new Color(0.42f, 0.64f, 1f) };
            }
        }

        void Quad(Vector3 center, Vector3 right, Vector3 up, float rx, float ry, Color c)
        {
            int v = verts.Count;
            Vector3 x = right * rx, y = up * ry;
            verts.Add(center - x - y); verts.Add(center - x + y);
            verts.Add(center + x + y); verts.Add(center + x - y);
            uvs.Add(Vector2.zero); uvs.Add(Vector2.up); uvs.Add(Vector2.one); uvs.Add(Vector2.right);
            for (int i = 0; i < 4; i++) colors.Add(c);
            tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
            tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
        }

        void Beam(Vector3 a, Vector3 b, float halfWidth, Color c)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            Vector3 dir = d / len;
            Vector3 perp = Vector3.Cross(dir, Vector3.forward).normalized;
            if (perp.sqrMagnitude < 0.01f) perp = Vector3.up;
            Vector3 x = perp * halfWidth;
            int v = verts.Count;
            verts.Add(a - x); verts.Add(a + x); verts.Add(b + x); verts.Add(b - x);
            for (int i = 0; i < 4; i++) { uvs.Add(new Vector2(0.5f, 0.5f)); colors.Add(c); }
            tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
            tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
        }

        // Drift in a shallow helical updraft from the tracked supporting hand.
        // These sparse highlights are decoration, never targets or progress.
        void RisingDust(StarArraySwarmEngine engine)
        {
            Vector3 palm = engine.MeasuredPalm;
            Vector3 center = engine.FormationCenter;
            float settle = engine.State.WeaveProgress;
            float lit = engine.KindleCharge * Mathf.Clamp01(settle * 3f);
            if (lit < .01f) return;
            for (int i = 0; i < 52; i++)
            {
                float phase = Mathf.Repeat(clock * (.28f + (i % 7) * .025f) + i * .618034f, 1f);
                float theta = phase * Mathf.PI * 2.1f + i * 2.39996f;
                float soft = Mathf.Sin(phase * Mathf.PI);
                float spread = Mathf.Lerp(.022f,.35f,phase) * (.55f + (i % 5) * .12f);
                Vector3 p = Vector3.Lerp(palm, center + Vector3.up * .117f, phase) +
                    new Vector3(Mathf.Cos(theta)*spread, soft * .014f, Mathf.Sin(theta)*spread*.68f);
                var col = Color.Lerp(new Color(.55f,.80f,1f), new Color(1f,.84f,.45f),phase);
                col.a = lit * soft * (.58f + .28f * Mathf.Sin(theta));
                float radius = .009f + (i%6)*.0016f;
                Quad(p,Vector3.right,Vector3.up,radius,radius,col);
                if (i % 7 == 0)
                {
                    Quad(p,Vector3.right,Vector3.up,.025f,.003f,col);
                    Quad(p,Vector3.right,Vector3.up,.003f,.032f,col);
                }
            }
        }

        void NameMarker(Vector3 star, Vector3 camRight, Vector3 camUp, float intensity)
        {
            var gold = new Color(1f,.78f,.35f,.92f * intensity);
            float glow = .09f + .009f * Mathf.Sin(clock * 2f);
            Quad(star, camRight, camUp, glow, glow, new Color(1f,.49f,.18f,.46f * intensity));
            Quad(star, camRight, camUp, .09f, .012f, gold);
            Quad(star, camRight, camUp, .012f, .115f, gold);
            Quad(star, camRight, camUp, .032f, .032f, new Color(1f, 1f, 1f, intensity));
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI/6f + clock*.22f;
                var ring = star + (camRight * Mathf.Cos(a) + camUp * Mathf.Sin(a)) * .075f;
                Quad(ring, camRight, camUp, .006f, .006f, gold);
            }
        }

        public void Render(StarArraySwarmEngine engine, Vector3 viewDir, float dt, float departingLine = 0f)
        {
            if (mesh == null) return;
            if (dt > 0f && dt < 0.2f) clock += dt;
            mesh.Clear();
            if (engine == null || !Ready) { root.SetActive(false); return; }

            Vector3 vd = viewDir.sqrMagnitude > 1e-4f ? viewDir.normalized : Vector3.forward;
            Vector3 camRight = Vector3.right;
            Vector3 camUp = Vector3.up;
            Color[] pal = PaletteColors(engine.Palette);
            bool hold = engine.State.IsOccludedHold;

            verts.Clear(); uvs.Clear(); colors.Clear(); tris.Clear();

            if (NameStar.HasValue && !engine.ShowingName)
            {
                var star = NameStar.Value;
                starReveal = Mathf.MoveTowards(starReveal, 1f, dt * 3.2f);
                float intensity = Mathf.SmoothStep(0, 1, starReveal);
                NameMarker(star, camRight, camUp, intensity);
            }

            else starReveal = 0f;

            if (engine.ShowingName) RisingDust(engine);
            Vector3[] pos = engine.Positions;
            Vector3[] vel = engine.Velocities;
            float[] alpha = engine.Alphas;
            float[] arrival = engine.Arrivals;
            int maxN = StarArrayContract.MaxParticles;

            // 1) Meridian lines + glowing seal bars between live star positions (appear as stars arrive).
            int[] edges = engine.Plan != null ? engine.Plan.Edges : null;
            int[] barEdges = engine.Plan != null ? engine.Plan.BarEdges : null;
            bool linesVisible = engine.Phase == StarArrayPhase.Sustaining || engine.Phase == StarArrayPhase.Weaving ||
                                engine.Phase == StarArrayPhase.Condensing;
            if (barEdges != null && linesVisible)
            {
                Color sealCol = Color.Lerp(pal[0], pal[1], 0.28f);
                sealCol = Color.Lerp(sealCol, Color.white, 0.18f);
                float halfW = Mathf.Clamp(engine.WorldRadius * 0.012f, 0.0022f, 0.0045f);
                for (int e = 0; e + 1 < barEdges.Length; e += 2)
                {
                    int a = barEdges[e], b = barEdges[e + 1];
                    if (a < 0 || b < 0 || a >= engine.ActiveTargetCount || b >= engine.ActiveTargetCount || a >= maxN || b >= maxN) continue;
                    // Fade the old stroke along the actual motes only during a verified handover.
                    float w = alpha[a] * alpha[b] * Mathf.Max(arrival[a] * arrival[b], departingLine);
                    if (w < 0.04f) continue;
                    Color lc = sealCol; lc.a = w * 0.76f * (hold ? 0.55f : 1f);
                    Beam(pos[a] + vd * 0.010f, pos[b] + vd * 0.010f, halfW, lc);
                }
            }
            if (edges != null && linesVisible)
            {
                for (int e = 0; e + 1 < edges.Length; e += 2)
                {
                    int a = edges[e], b = edges[e + 1];
                    if (a < 0 || b < 0 || a >= engine.ActiveTargetCount || b >= engine.ActiveTargetCount || a >= maxN || b >= maxN) continue;
                    float w = alpha[a] * alpha[b] * arrival[a] * arrival[b];
                    if (w < 0.04f) continue;
                    Color lc = Color.Lerp(pal[1], Color.white, 0.25f);
                    lc.a = w * 0.68f * (hold ? 0.6f : 1f);
                    Beam(pos[a] + vd * 0.012f, pos[b] + vd * 0.012f, 0.0026f, lc);

                    // Flowing starlight bead along meridian lines.
                    float u = Mathf.Repeat(clock * 0.32f + e * 0.071f, 1f);
                    Vector3 bead = Vector3.Lerp(pos[a], pos[b], u) + vd * 0.016f;
                    Color bc = Color.Lerp(pal[1], Color.white, 0.55f);
                    bc.a = w * 0.9f;
                    Quad(bead, camRight, camUp, 0.0075f, 0.0075f, bc);
                }
            }

            // 2) Particles: soft halo + bright white-tinted core (+ cross glints for anchor stars, motion tails while flying).
            for (int i = 0; i < maxN; i++)
            {
                float a = alpha[i];
                if (engine.ShowingName)
                {
                    float dispersed = engine.Phase == StarArrayPhase.Kindling ? 0f :
                        Mathf.SmoothStep(0f,1f,Mathf.Clamp01(engine.State.WeaveProgress*2.4f));
                    a *= Mathf.Lerp(.045f,1f,dispersed);
                }
                if (a < 0.01f) continue;
                Vector3 p = pos[i];
                float weight = engine.WeightOf(i);
                float hueMix = Mathf.Clamp01((p.y - engine.FormationCenter.y) / Mathf.Max(0.05f, engine.WorldRadius) * 0.5f + 0.5f);
                Color baseCol = hueMix < 0.5f
                    ? Color.Lerp(pal[2], pal[0], hueMix * 2f)
                    : Color.Lerp(pal[0], pal[1], (hueMix - 0.5f) * 2f);

                // Coherent radial breathing wave (calm frequency ~0.55 Hz, never strobing)
                float radialDist = Vector3.Distance(p, engine.FormationCenter);
                float wave = 0.86f + 0.14f * Mathf.Sin(radialDist * 26f - clock * 3.2f);
                float dim = hold ? 0.55f : 1f;

                Vector3 tailVel = vel[i];
                float speed = tailVel.magnitude;
                if (speed > 0.32f)
                {
                    Vector3 dir = tailVel / speed;
                    Vector3 perp = Vector3.Cross(dir, vd).normalized * 0.0045f;
                    Vector3 along = dir * Mathf.Min(0.055f, speed * 0.04f);
                    Color tc = baseCol; tc.a = a * Mathf.Min(0.45f, speed * 0.16f) * dim;
                    // Elongated comet quad along motion direction
                    int v0 = verts.Count;
                    verts.Add(p - perp); verts.Add(p + perp);
                    verts.Add(p - along + perp * 0.3f); verts.Add(p - along - perp * 0.3f);
                    uvs.Add(Vector2.zero); uvs.Add(Vector2.up); uvs.Add(Vector2.one); uvs.Add(Vector2.right);
                    for (int k = 0; k < 4; k++) colors.Add(tc);
                    tris.Add(v0); tris.Add(v0 + 1); tris.Add(v0 + 2);
                    tris.Add(v0); tris.Add(v0 + 2); tris.Add(v0 + 3);
                }

                float size = Mathf.Lerp(0.0055f, 0.0098f, Mathf.Clamp01((weight - 0.6f) / 1.4f)) * (0.92f + 0.16f * wave);
                if (engine.ShowingName)
                {
                    float depth = engine.Plan.Positions[i].z;
                    bool front = depth < -.02f;
                    baseCol = front ? new Color(1f,.74f,.30f) : new Color(.26f,.77f,1f);
                    dim *= (front ? 1f : .45f) * (.89f + .11f * Mathf.Sin(clock * 3f + i));
                    size *= front ? 1.24f : .99f;
                }
                Color halo = baseCol; halo.a = Mathf.Clamp01(a * 0.26f * wave * dim);
                Quad(p, camRight, camUp, size * 2.3f, size * 2.3f, halo);

                Color core = Color.Lerp(baseCol, Color.white, 0.72f); core.a = Mathf.Clamp01(a * 0.98f * dim);
                Quad(p + vd * 0.003f, camRight, camUp, size * 0.98f, size * 0.98f, core);

                if (weight >= 1.5f)
                {
                    float tw = 0.75f + 0.25f * Mathf.Sin(clock * 1.7f + i * 0.83f);
                    Color gc = Color.Lerp(baseCol, Color.white, 0.75f);
                    gc.a = a * 0.46f * tw * dim;
                    Quad(p + vd * 0.006f, camRight, camUp, size * 4.2f, size * 0.42f, gc);
                    Quad(p + vd * 0.006f, camRight, camUp, size * 0.42f, size * 4.2f, gc);
                }
            }

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0, true);
            root.SetActive(verts.Count > 0 || engine.CoreReveal > 0.35f);

            // 3) Condensed star crystal above palm
            float cReveal = engine.CoreReveal;
            if (cReveal > 0.34f && !hold)
            {
                float s = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.34f, 1f, cReveal));
                coreGo.transform.position = engine.CoreWorldPosition + vd * 0.02f;
                coreGo.transform.rotation = Quaternion.Euler(clock * 26f, clock * 68f, 18f);
                coreGo.transform.localScale = Vector3.one * s * (1f + 0.06f * Mathf.Sin(clock * 3f));
                Color oc = Color.Lerp(pal[1], Color.white, 0.18f); oc.a = 0.82f;
                coreMat.color = oc;
                coreInnerGo.transform.localPosition = Vector3.zero;
                coreInnerGo.transform.localRotation = Quaternion.identity;
                Color ic = new Color(1f, 1f, 1f, Mathf.Clamp01(0.85f * s));
                coreInnerMat.color = ic;
                coreGo.SetActive(true);
                coreInnerGo.SetActive(true);
            }
            else
            {
                coreGo.SetActive(false);
                coreInnerGo.SetActive(false);
            }
        }

        public void Dispose()
        {
            if (root) Object.Destroy(root);
            if (mesh) Object.Destroy(mesh);
            if (material) Object.Destroy(material);
            if (falloff) Object.Destroy(falloff);
            if (coreMesh) Object.Destroy(coreMesh);
            if (coreMat) Object.Destroy(coreMat);
            if (coreInnerMesh) Object.Destroy(coreInnerMesh);
            if (coreInnerMat) Object.Destroy(coreInnerMat);
        }
    }
}
