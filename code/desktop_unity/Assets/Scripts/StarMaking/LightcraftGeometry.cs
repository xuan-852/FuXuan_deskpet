using System;
using System.Collections.Generic;
using UnityEngine;

namespace FuXuanPet.StarMaking
{
    internal struct LightcraftVertexSample
    {
        public Vector3 LocalPos;
        public Vector3 LocalNormal;
        public float U;
        public float V;
        public bool IsAccentRib;
    }

    internal struct LightcraftTriTemplate
    {
        public int A;
        public int B;
        public int C;
        public bool IsInnerCore;
        public float FacetShade;
    }

    internal struct LightcraftSeamEdge
    {
        public int A;
        public int B;
        public float Weight;
        public bool IsRim;
    }

    internal struct LightcraftDustMote
    {
        public float BasePhase;
        public float AxialV;
        public float RadiusBias;
        public float OrbitSpeed;
        public float SizeScale;
        public float ArcLift;
        public float SideSign;
        public byte ColorMixKind; // 0=base, 1=rim, 2=ivory, 3=rose-violet accent
    }

    /// <summary>
    /// 通用声明式回转曲面几何展开器（无题型、无固定物件假设）。
    /// 将下到上的 [y, r, ...] 轮廓线、周向分段 facets、波瓣 lobes 与扭转角 twist 展开为双层立体网格与光尘锚点。
    /// </summary>
    internal sealed class LightcraftShapeMeshData
    {
        public readonly List<LightcraftVertexSample> OuterVertices = new List<LightcraftVertexSample>();
        public readonly List<LightcraftVertexSample> InnerVertices = new List<LightcraftVertexSample>();
        public readonly List<LightcraftTriTemplate> Triangles = new List<LightcraftTriTemplate>();
        public readonly List<LightcraftSeamEdge> SeamEdges = new List<LightcraftSeamEdge>();
        public readonly List<LightcraftDustMote> DustMotes = new List<LightcraftDustMote>();

        public int RingCount;
        public int Stride;
        public bool Valid;

        public static LightcraftShapeMeshData Build(
            float[] profile,
            int facets,
            int lobes,
            float twistDeg,
            int seed)
        {
            LightcraftShapeMeshData data = new LightcraftShapeMeshData();
            if (profile == null || profile.Length < 4)
            {
                return data;
            }

            int pairCount = profile.Length / 2;
            List<Vector2> cleanProfile = new List<Vector2>(pairCount);
            float prevY = 0f;
            for (int i = 0; i < pairCount; i++)
            {
                float y = SanitizeFinite(profile[i * 2], i == 0 ? 0f : prevY);
                float r = SanitizeFinite(profile[i * 2 + 1], 0.1f);
                y = Mathf.Clamp01(y);
                if (i > 0 && y < prevY) y = prevY;
                r = Mathf.Clamp(r, 0f, 0.5f);
                cleanProfile.Add(new Vector2(y, r));
                prevY = y;
            }

            if (cleanProfile.Count < 2)
            {
                return data;
            }

            int segs = Mathf.Clamp(facets, 3, 48);
            int lobeCount = Mathf.Clamp(lobes, 0, 24);
            float twistRad = SanitizeFinite(twistDeg, 0f) * Mathf.Deg2Rad;
            int stride = segs + 1;

            data.RingCount = cleanProfile.Count;
            data.Stride = stride;

            float lobeDepth = lobeCount > 0 ? 0.16f : 0f;
            int ribStep = Mathf.Max(2, segs >= 12 ? segs / 4 : (segs >= 6 ? segs / 3 : 1));

            for (int iy = 0; iy < cleanProfile.Count; iy++)
            {
                Vector2 pt = cleanProfile[iy];
                float y = pt.x - 0.5f;
                float baseR = pt.y;

                // Estimate axial slope tangent for smooth analytical normals
                int yPrev = Math.Max(0, iy - 1);
                int yNext = Math.Min(cleanProfile.Count - 1, iy + 1);
                float dy = Math.Max(1e-4f, cleanProfile[yNext].x - cleanProfile[yPrev].x);
                float dr = cleanProfile[yNext].y - cleanProfile[yPrev].y;

                for (int iseg = 0; iseg <= segs; iseg++)
                {
                    float u = (float)iseg / segs;
                    float theta = u * Mathf.PI * 2f + twistRad * pt.x;
                    float wave = lobeCount > 0 ? Mathf.Cos(lobeCount * (u * Mathf.PI * 2f)) : 0f;
                    float r = baseR * (1f + lobeDepth * wave);
                    if (baseR <= 1e-4f) r = 0f;

                    float ct = Mathf.Cos(theta);
                    float st = Mathf.Sin(theta);
                    Vector3 radialDir = new Vector3(ct, 0f, st);

                    Vector3 pos = new Vector3(r * ct, y, r * st);
                    Vector3 n = (radialDir * dy - Vector3.up * dr).normalized;
                    if (n.sqrMagnitude < 1e-4f) n = Vector3.up;

                    bool isRib = (iseg % ribStep == 0) || (lobeCount > 0 && wave > 0.72f);

                    data.OuterVertices.Add(new LightcraftVertexSample
                    {
                        LocalPos = pos,
                        LocalNormal = n,
                        U = u,
                        V = pt.x,
                        IsAccentRib = isRib
                    });

                    // Inner luminous core shell (56% radial scale, vertically centered) gives translucent depth
                    Vector3 innerPos = new Vector3(r * 0.56f * ct, y * 0.84f, r * 0.56f * st);
                    data.InnerVertices.Add(new LightcraftVertexSample
                    {
                        LocalPos = innerPos,
                        LocalNormal = n,
                        U = u,
                        V = pt.x,
                        IsAccentRib = false
                    });
                }
            }

            // Inner core triangles first (smaller facet count look is clean; same topology allows exact correspondence)
            for (int iy = 0; iy < cleanProfile.Count - 1; iy++)
            {
                for (int iseg = 0; iseg < segs; iseg++)
                {
                    int i00 = iy * stride + iseg;
                    int i10 = i00 + 1;
                    int i01 = (iy + 1) * stride + iseg;
                    int i11 = i01 + 1;

                    float checker = ((iy + iseg) & 1) == 0 ? 1.0f : 0.88f;

                    if (cleanProfile[iy].y > 1e-4f)
                    {
                        data.Triangles.Add(new LightcraftTriTemplate { A = i00, B = i01, C = i10, IsInnerCore = true, FacetShade = checker });
                        data.Triangles.Add(new LightcraftTriTemplate { A = i00, B = i01, C = i10, IsInnerCore = false, FacetShade = checker });
                    }
                    if (cleanProfile[iy + 1].y > 1e-4f)
                    {
                        data.Triangles.Add(new LightcraftTriTemplate { A = i10, B = i01, C = i11, IsInnerCore = true, FacetShade = checker * 0.96f });
                        data.Triangles.Add(new LightcraftTriTemplate { A = i10, B = i01, C = i11, IsInnerCore = false, FacetShade = checker * 0.96f });
                    }
                }
            }

            // Crisp meridian ribs (so spin rotation reads immediately at 45px..140px) + rim / belly rings
            for (int iseg = 0; iseg < segs; iseg++)
            {
                bool rib = (iseg % ribStep == 0);
                for (int iy = 0; iy < cleanProfile.Count - 1; iy++)
                {
                    int a = iy * stride + iseg;
                    int b = (iy + 1) * stride + iseg;
                    if (rib)
                    {
                        data.SeamEdges.Add(new LightcraftSeamEdge { A = a, B = b, Weight = 1.0f, IsRim = false });
                    }
                }
            }

            // Key horizontal rings at top/bottom rims and widest belly / sharp slope transitions
            int widestIdx = 0;
            float widestR = -1f;
            for (int iy = 0; iy < cleanProfile.Count; iy++)
            {
                if (cleanProfile[iy].y > widestR)
                {
                    widestR = cleanProfile[iy].y;
                    widestIdx = iy;
                }
            }

            for (int iy = 0; iy < cleanProfile.Count; iy++)
            {
                if (cleanProfile[iy].y <= 1e-3f) continue;
                bool isRim = (iy == 0) || (iy == cleanProfile.Count - 1) || (iy == widestIdx);
                if (!isRim && cleanProfile.Count > 5 && (iy % 2 != 0)) continue;

                float w = (iy == widestIdx || iy == cleanProfile.Count - 1) ? 1.15f : 0.78f;
                for (int iseg = 0; iseg < segs; iseg++)
                {
                    int a = iy * stride + iseg;
                    int b = a + 1;
                    data.SeamEdges.Add(new LightcraftSeamEdge { A = a, B = b, Weight = w, IsRim = isRim });
                }
            }

            // Multi-colored celestial dust motes seeded deterministically around the shape
            System.Random rng = new System.Random(seed ^ (segs * 397) ^ (lobeCount * 73));
            const int dustCount = 42;
            for (int d = 0; d < dustCount; d++)
            {
                float rMix = (float)rng.NextDouble();
                byte colorKind = rMix < 0.34f ? (byte)0 : (rMix < 0.68f ? (byte)1 : (rMix < 0.86f ? (byte)2 : (byte)3));
                data.DustMotes.Add(new LightcraftDustMote
                {
                    BasePhase = (float)(rng.NextDouble() * Mathf.PI * 2.0),
                    AxialV = (float)(0.05 + rng.NextDouble() * 0.90),
                    RadiusBias = (float)(0.92 + rng.NextDouble() * 0.38),
                    OrbitSpeed = (float)(0.55 + rng.NextDouble() * 1.15) * (d % 2 == 0 ? 1f : -0.65f),
                    SizeScale = (float)(0.55 + rng.NextDouble() * 0.95),
                    ArcLift = (float)(0.06 + rng.NextDouble() * 0.22),
                    SideSign = (d % 2 == 0) ? 1f : -1f,
                    ColorMixKind = colorKind
                });
            }

            data.Valid = true;
            return data;
        }

        public Vector3 SampleSurfacePoint(float axialV, float angleRad, float radialBias)
        {
            if (RingCount < 2 || OuterVertices.Count == 0) return Vector3.zero;

            float fIdx = Mathf.Clamp01(axialV) * (RingCount - 1);
            int i0 = Math.Min(RingCount - 2, (int)Math.Floor(fIdx));
            int i1 = i0 + 1;
            float tv = fIdx - i0;

            float u = (angleRad / (Mathf.PI * 2f));
            u = u - Mathf.Floor(u);
            float fSeg = u * (Stride - 1);
            int s0 = Math.Min(Stride - 2, (int)Math.Floor(fSeg));
            int s1 = s0 + 1;
            float tu = fSeg - s0;

            Vector3 p00 = OuterVertices[i0 * Stride + s0].LocalPos;
            Vector3 p10 = OuterVertices[i0 * Stride + s1].LocalPos;
            Vector3 p01 = OuterVertices[i1 * Stride + s0].LocalPos;
            Vector3 p11 = OuterVertices[i1 * Stride + s1].LocalPos;

            Vector3 p0 = Vector3.Lerp(p00, p10, tu);
            Vector3 p1 = Vector3.Lerp(p01, p11, tu);
            Vector3 p = Vector3.Lerp(p0, p1, tv);
            return new Vector3(p.x * radialBias, p.y, p.z * radialBias);
        }

        private static float SanitizeFinite(float v, float fallback)
        {
            return (float.IsNaN(v) || float.IsInfinity(v)) ? fallback : v;
        }
    }
}
