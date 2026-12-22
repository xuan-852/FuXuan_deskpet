using System;
using System.Collections.Generic;
using UnityEngine;

namespace FuXuanPet.StarMaking
{
    /// <summary>
    /// 纯程序化 3D 星光原语网格工厂（不依赖外部 Prefab/FBX 资产）。
    /// 支持 core-star、orb、polyhedron、prism、ring、disc、lattice、arch 八种通用立体图元。
    /// </summary>
    public static class StarMakingProceduralMeshes
    {
        private const float Tau = Mathf.PI * 2f;

        public static Mesh BuildFormMesh(StarFormKind form)
        {
            Mesh mesh = new Mesh
            {
                name = "StarMaking_" + form.ToString(),
                hideFlags = HideFlags.HideAndDontSave
            };

            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();
            List<Color32> colors = new List<Color32>();

            switch (form)
            {
                case StarFormKind.CoreStar:
                    BuildOctaStarGem(verts, tris, colors);
                    break;
                case StarFormKind.Orb:
                    BuildIcosphereApprox(verts, tris, colors, 2);
                    break;
                case StarFormKind.Polyhedron:
                    BuildOctahedron(verts, tris, colors);
                    break;
                case StarFormKind.Prism:
                    BuildHexPrism(verts, tris, colors);
                    break;
                case StarFormKind.Ring:
                    BuildTorusRing(verts, tris, colors, 0.5f, 0.045f, 28, 8);
                    break;
                case StarFormKind.Disc:
                    BuildThinDisc(verts, tris, colors, 0.5f, 0.03f, 24);
                    break;
                case StarFormKind.Lattice:
                    BuildLatticeBars(verts, tris, colors);
                    break;
                case StarFormKind.Arch:
                    BuildArchRibbon(verts, tris, colors, 0.5f, 0.038f, 18);
                    break;
                default:
                    BuildOctahedron(verts, tris, colors);
                    break;
            }

            Vector2[] uvs = new Vector2[verts.Count];
            for (int i = 0; i < uvs.Length; i++)
            {
                uvs[i] = new Vector2(0.5f, 0.5f);
            }

            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.SetColors(colors);
            mesh.SetUVs(0, new List<Vector2>(uvs));
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddTri(List<Vector3> v, List<int> t, List<Color32> c, Vector3 a, Vector3 b, Vector3 p, Color32 ca, Color32 cb, Color32 cp)
        {
            int idx = v.Count;
            v.Add(a); v.Add(b); v.Add(p);
            c.Add(ca); c.Add(cb); c.Add(cp);
            t.Add(idx); t.Add(idx + 1); t.Add(idx + 2);
        }

        private static void BuildOctaStarGem(List<Vector3> v, List<int> t, List<Color32> c)
        {
            Color32 bright = new Color32(255, 255, 255, 255);
            Color32 rimCol = new Color32(220, 220, 255, 235);
            Vector3 frontApex = new Vector3(0f, 0f, -0.28f);
            Vector3 backApex = new Vector3(0f, 0f, 0.28f);

            const int sectors = 8;
            for (int i = 0; i < sectors; i++)
            {
                float a0 = i * Tau / sectors;
                float a1 = (i + 1) * Tau / sectors;
                float r0 = (i % 2 == 0) ? 0.55f : 0.24f;
                float r1 = ((i + 1) % 2 == 0) ? 0.55f : 0.24f;
                Vector3 p0 = new Vector3(Mathf.Sin(a0) * r0, Mathf.Cos(a0) * r0, 0f);
                Vector3 p1 = new Vector3(Mathf.Sin(a1) * r1, Mathf.Cos(a1) * r1, 0f);
                AddTri(v, t, c, frontApex, p1, p0, bright, rimCol, rimCol);
                AddTri(v, t, c, backApex, p0, p1, rimCol, rimCol, bright);
            }
        }

        private static void BuildOctahedron(List<Vector3> v, List<int> t, List<Color32> c)
        {
            Color32 hi = new Color32(255, 255, 255, 255);
            Color32 mid = new Color32(215, 215, 240, 235);
            Vector3 top = new Vector3(0f, 0.52f, 0f);
            Vector3 bot = new Vector3(0f, -0.52f, 0f);
            const int sides = 6;
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Tau / sides;
                float a1 = (i + 1) * Tau / sides;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * 0.44f, 0f, Mathf.Sin(a0) * 0.44f);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * 0.44f, 0f, Mathf.Sin(a1) * 0.44f);
                AddTri(v, t, c, top, p1, p0, hi, mid, mid);
                AddTri(v, t, c, bot, p0, p1, mid, mid, hi);
            }
        }

        private static void BuildIcosphereApprox(List<Vector3> v, List<int> t, List<Color32> c, int latSteps)
        {
            Color32 white = new Color32(255, 255, 255, 255);
            int rings = Math.Max(4, latSteps * 4);
            int segs = rings * 2;
            float radius = 0.46f;
            for (int r = 0; r < rings; r++)
            {
                float phi0 = Mathf.PI * r / rings;
                float phi1 = Mathf.PI * (r + 1) / rings;
                for (int s = 0; s < segs; s++)
                {
                    float th0 = Tau * s / segs;
                    float th1 = Tau * (s + 1) / segs;
                    Vector3 p00 = SpherePoint(radius, phi0, th0);
                    Vector3 p01 = SpherePoint(radius, phi0, th1);
                    Vector3 p10 = SpherePoint(radius, phi1, th0);
                    Vector3 p11 = SpherePoint(radius, phi1, th1);
                    if (r > 0) AddTri(v, t, c, p00, p01, p10, white, white, white);
                    if (r + 1 < rings) AddTri(v, t, c, p01, p11, p10, white, white, white);
                }
            }
        }

        private static Vector3 SpherePoint(float r, float phi, float theta)
        {
            float sp = Mathf.Sin(phi);
            return new Vector3(r * sp * Mathf.Cos(theta), r * Mathf.Cos(phi), r * sp * Mathf.Sin(theta));
        }

        private static void BuildHexPrism(List<Vector3> v, List<int> t, List<Color32> c)
        {
            Color32 topC = new Color32(255, 255, 255, 255);
            Color32 sideC = new Color32(215, 225, 250, 240);
            const int sides = 6;
            float h = 0.46f;
            float rad = 0.36f;
            Vector3 topCenter = new Vector3(0f, h, 0f);
            Vector3 botCenter = new Vector3(0f, -h, 0f);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Tau / sides;
                float a1 = (i + 1) * Tau / sides;
                Vector3 t0 = new Vector3(Mathf.Cos(a0) * rad, h, Mathf.Sin(a0) * rad);
                Vector3 t1 = new Vector3(Mathf.Cos(a1) * rad, h, Mathf.Sin(a1) * rad);
                Vector3 b0 = new Vector3(t0.x, -h, t0.z);
                Vector3 b1 = new Vector3(t1.x, -h, t1.z);

                AddTri(v, t, c, topCenter, t1, t0, topC, topC, topC);
                AddTri(v, t, c, botCenter, b0, b1, topC, topC, topC);
                AddTri(v, t, c, t0, t1, b0, sideC, sideC, sideC);
                AddTri(v, t, c, t1, b1, b0, sideC, sideC, sideC);
            }
        }

        private static void BuildTorusRing(List<Vector3> v, List<int> t, List<Color32> c, float majorR, float minorR, int majorSegs, int minorSegs)
        {
            Color32 col = new Color32(255, 255, 255, 240);
            for (int i = 0; i < majorSegs; i++)
            {
                float u0 = Tau * i / majorSegs;
                float u1 = Tau * (i + 1) / majorSegs;
                for (int j = 0; j < minorSegs; j++)
                {
                    float w0 = Tau * j / minorSegs;
                    float w1 = Tau * (j + 1) / minorSegs;
                    Vector3 p00 = TorusPoint(majorR, minorR, u0, w0);
                    Vector3 p01 = TorusPoint(majorR, minorR, u0, w1);
                    Vector3 p10 = TorusPoint(majorR, minorR, u1, w0);
                    Vector3 p11 = TorusPoint(majorR, minorR, u1, w1);
                    AddTri(v, t, c, p00, p10, p01, col, col, col);
                    AddTri(v, t, c, p10, p11, p01, col, col, col);
                }
            }
        }

        private static Vector3 TorusPoint(float R, float r, float u, float w)
        {
            float ring = R + r * Mathf.Cos(w);
            return new Vector3(ring * Mathf.Cos(u), r * Mathf.Sin(w), ring * Mathf.Sin(u));
        }

        private static void BuildThinDisc(List<Vector3> v, List<int> t, List<Color32> c, float rad, float halfThick, int segs)
        {
            Color32 edge = new Color32(230, 235, 255, 210);
            Color32 center = new Color32(255, 255, 255, 160);
            Vector3 topC = new Vector3(0f, halfThick, 0f);
            Vector3 botC = new Vector3(0f, -halfThick, 0f);
            for (int i = 0; i < segs; i++)
            {
                float a0 = Tau * i / segs;
                float a1 = Tau * (i + 1) / segs;
                Vector3 t0 = new Vector3(Mathf.Cos(a0) * rad, halfThick, Mathf.Sin(a0) * rad);
                Vector3 t1 = new Vector3(Mathf.Cos(a1) * rad, halfThick, Mathf.Sin(a1) * rad);
                Vector3 b0 = new Vector3(t0.x, -halfThick, t0.z);
                Vector3 b1 = new Vector3(t1.x, -halfThick, t1.z);
                AddTri(v, t, c, topC, t1, t0, center, edge, edge);
                AddTri(v, t, c, botC, b0, b1, center, edge, edge);
                AddTri(v, t, c, t0, t1, b0, edge, edge, edge);
                AddTri(v, t, c, t1, b1, b0, edge, edge, edge);
            }
        }

        private static void BuildLatticeBars(List<Vector3> v, List<int> t, List<Color32> c)
        {
            Color32 col = new Color32(255, 255, 255, 220);
            float[] offsets = new[] { -0.35f, 0f, 0.35f };
            float half = 0.44f;
            float bar = 0.022f;
            for (int i = 0; i < offsets.Length; i++)
            {
                AddBox(v, t, c, new Vector3(0f, 0f, offsets[i]), new Vector3(half, bar, bar), col);
                AddBox(v, t, c, new Vector3(offsets[i], 0f, 0f), new Vector3(bar, bar, half), col);
            }
        }

        private static void AddBox(List<Vector3> v, List<int> t, List<Color32> c, Vector3 center, Vector3 halfExtents, Color32 col)
        {
            Vector3 p000 = center + new Vector3(-halfExtents.x, -halfExtents.y, -halfExtents.z);
            Vector3 p001 = center + new Vector3(-halfExtents.x, -halfExtents.y, halfExtents.z);
            Vector3 p010 = center + new Vector3(-halfExtents.x, halfExtents.y, -halfExtents.z);
            Vector3 p011 = center + new Vector3(-halfExtents.x, halfExtents.y, halfExtents.z);
            Vector3 p100 = center + new Vector3(halfExtents.x, -halfExtents.y, -halfExtents.z);
            Vector3 p101 = center + new Vector3(halfExtents.x, -halfExtents.y, halfExtents.z);
            Vector3 p110 = center + new Vector3(halfExtents.x, halfExtents.y, -halfExtents.z);
            Vector3 p111 = center + new Vector3(halfExtents.x, halfExtents.y, halfExtents.z);

            AddTri(v, t, c, p000, p010, p100, col, col, col); AddTri(v, t, c, p100, p010, p110, col, col, col);
            AddTri(v, t, c, p001, p101, p011, col, col, col); AddTri(v, t, c, p101, p111, p011, col, col, col);
            AddTri(v, t, c, p010, p011, p110, col, col, col); AddTri(v, t, c, p110, p011, p111, col, col, col);
            AddTri(v, t, c, p000, p100, p001, col, col, col); AddTri(v, t, c, p100, p101, p001, col, col, col);
            AddTri(v, t, c, p000, p001, p010, col, col, col); AddTri(v, t, c, p001, p011, p010, col, col, col);
            AddTri(v, t, c, p100, p110, p101, col, col, col); AddTri(v, t, c, p101, p110, p111, col, col, col);
        }

        private static void BuildArchRibbon(List<Vector3> v, List<int> t, List<Color32> c, float rad, float halfWidth, int segs)
        {
            Color32 ends = new Color32(235, 225, 255, 190);
            Color32 crest = new Color32(255, 255, 255, 255);
            for (int i = 0; i < segs; i++)
            {
                float a0 = Mathf.PI * i / segs;
                float a1 = Mathf.PI * (i + 1) / segs;
                Vector3 c0 = new Vector3(Mathf.Cos(a0) * rad, Mathf.Sin(a0) * rad, 0f);
                Vector3 c1 = new Vector3(Mathf.Cos(a1) * rad, Mathf.Sin(a1) * rad, 0f);
                Vector3 n0 = new Vector3(Mathf.Cos(a0) * halfWidth, Mathf.Sin(a0) * halfWidth, 0f);
                Vector3 n1 = new Vector3(Mathf.Cos(a1) * halfWidth, Mathf.Sin(a1) * halfWidth, 0f);
                Vector3 f0 = c0 - n0 + new Vector3(0f, 0f, -halfWidth);
                Vector3 b0 = c0 + n0 + new Vector3(0f, 0f, halfWidth);
                Vector3 f1 = c1 - n1 + new Vector3(0f, 0f, -halfWidth);
                Vector3 b1 = c1 + n1 + new Vector3(0f, 0f, halfWidth);

                AddTri(v, t, c, f0, f1, b0, crest, ends, crest);
                AddTri(v, t, c, f1, b1, b0, ends, ends, crest);
                AddTri(v, t, c, b0, f1, f0, crest, ends, crest);
                AddTri(v, t, c, b0, b1, f1, crest, ends, ends);
            }
        }
    }
}
