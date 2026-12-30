using System;
using System.Collections.Generic;
using UnityEngine;

namespace FuXuanPet.StarArray
{
    public sealed class StarFormationPlan
    {
        public int Count;
        public Vector3[] Positions = Array.Empty<Vector3>();   // normalized local coords
        public float[] Weights = Array.Empty<float>();         // brightness/size weight
        public int[] Groups = Array.Empty<int>();               // rotation group index 0..2
        public Vector3[] GroupAxes = { Vector3.up, Vector3.up, Vector3.up };
        public float[] GroupSpinMultipliers = { 0f, 0f, 0f };   // group angular speed multiplier (rad/s base outside)
        public Vector3 WholeSpinAxis = Vector3.zero;            // optional whole-motif spin axis
        public float WholeSpinSpeed;                           // rad/s
        public int[] Edges = Array.Empty<int>();                // flat pairs: meridian lines with flowing beads
        public int[] BarEdges = Array.Empty<int>();             // flat pairs: solid glowing seal/rim bars (no beads)
    }

    // Deterministic formation generator. Same (motif, count, seed) always yields identical plans.
    // No UnityEngine.Random global state; safe for pure EditMode tests.
    public static class StarFormationLibrary
    {
        struct Rng
        {
            uint s;
            public Rng(int seed) { s = unchecked((uint)(seed * 2654435761u + 1013904223u)); if (s == 0) s = 1u; }
            public uint NextU() { s += 0x6D2B79F5u; uint t = s; t = (t ^ (t >> 15)) * (1u | t); t ^= t + ((t ^ (t >> 7)) * (61u | t)); return t ^ (t >> 14); }
            public float Next01() => (NextU() & 0xFFFFFFu) / 16777216f;
            public float Signed() => Next01() * 2f - 1f;
        }

        public static StarFormationPlan Generate(StarMotif motif, int count, int seed)
        {
            int n = Mathf.Clamp(count, 64, StarArrayContract.MaxParticles);
            switch (motif)
            {
                case StarMotif.BaguaMandala: return Bagua(n, seed);
                case StarMotif.OrbitalRings: return Rings(n, seed);
                case StarMotif.CraneConstellation: return Crane(n, seed);
                case StarMotif.TaijiSpiral: return Taiji(n, seed);
                case StarMotif.AstralSpire: return Spire(n, seed);
                case StarMotif.StarfallLoom: return Loom(n, seed);
                case StarMotif.NeuralConstellation: return Constellation(n, seed);
                default: return CondenseHalo(n, seed);
            }
        }

        // Opt-in geometry only. Never synthesize a missing stroke or claim these
        // targets are measured hand positions. No change to motif selection.
        public static bool TryRecallPlan(PetMemory memory, string role, int epoch,
            string eventId, string receipt, out StarFormationPlan plan)
        {
            plan = null;
            if (memory == null || !memory.TryRecallStar(role, epoch, eventId, receipt, out var points))
                return false;
            plan = NewPlan(points.Length);
            plan.BarEdges = new int[(points.Length - 1) * 2];
            for (int i = 0; i < points.Length; i++)
            {
                plan.Positions[i] = new Vector3(points[i].x, points[i].y, 0f);
                plan.Weights[i] = 1f;
                if (i == 0) continue;
                plan.BarEdges[2 * i - 2] = i - 1;
                plan.BarEdges[2 * i - 1] = i;
            }
            return true;
        }

        static StarFormationPlan NewPlan(int n)
        {
            return new StarFormationPlan
            {
                Count = n,
                Positions = new Vector3[n],
                Weights = new float[n],
                Groups = new int[n]
            };
        }

        // Classic 先天八卦 clockwise from top: 乾兑离震 坤艮坎巽
        public static readonly int[] Trigrams = { 7, 6, 5, 4, 0, 1, 2, 3 }; // bit2=top bar, bit0=bottom bar

        static StarFormationPlan Bagua(int n, int seed)
        {
            var rng = new Rng(seed ^ 0x5117);
            var p = NewPlan(n);
            p.GroupAxes[1] = Vector3.forward; p.GroupSpinMultipliers[1] = -0.14f; // inner ring counter-rotates
            p.GroupAxes[2] = Vector3.forward; p.GroupSpinMultipliers[2] = 0.09f;   // outer degree ring slow clockwise
            int outerN = 64;
            int innerN = 28;
            int guardianN = 8;
            int coreN = 1;
            int fixedN = outerN + innerN + guardianN + coreN;
            int trigramBudget = Mathf.Max(8 * 3 * 8, n - fixedN);
            int actualTotal = Mathf.Min(n, fixedN + trigramBudget);
            p.Count = actualTotal;
            p.Positions = new Vector3[actualTotal];
            p.Weights = new float[actualTotal];
            p.Groups = new int[actualTotal];

            int idx = 0;
            // Outer 周天 64 刻度（每 8 颗一亮，暗合六十四卦宫位）
            for (int i = 0; i < outerN; i++)
            {
                float a = Mathf.PI * 0.5f + i * Mathf.PI * 2f / outerN;
                p.Positions[idx] = new Vector3(Mathf.Cos(a) * 0.99f, Mathf.Sin(a) * 0.99f, 0.04f);
                p.Weights[idx] = (i % 8 == 0) ? 1.65f : 0.78f;
                p.Groups[idx++] = 2;
            }
            // Inner 内环
            for (int i = 0; i < innerN; i++)
            {
                float a = i * Mathf.PI * 2f / innerN;
                p.Positions[idx] = new Vector3(Mathf.Cos(a) * 0.28f, Mathf.Sin(a) * 0.28f, -0.03f);
                p.Weights[idx] = 1.0f;
                p.Groups[idx++] = 1;
            }
            // 8 宫守星（与八卦方位对齐，Group 0 固定不随内环转，保持方位可读）
            int guardianStart = idx;
            for (int g = 0; g < guardianN; g++)
            {
                float a = Mathf.PI * 0.5f - g * Mathf.PI * 2f / 8f;
                p.Positions[idx] = new Vector3(Mathf.Cos(a) * 0.85f, Mathf.Sin(a) * 0.85f, -0.02f);
                p.Weights[idx] = 1.95f;
                p.Groups[idx++] = 0;
            }
            // 中心太极星核
            int coreIdx = idx;
            p.Positions[idx] = Vector3.zero;
            p.Weights[idx] = 2.3f;
            p.Groups[idx++] = 0;

            var edges = new List<int>();
            for (int g = 0; g < guardianN; g++)
            {
                edges.Add(guardianStart + g);
                edges.Add(guardianStart + (g + 1) % guardianN);
                // 八宫主星放射线连太极星核（八芒星枢）
                edges.Add(guardianStart + g);
                edges.Add(coreIdx);
            }

            var barEdges = new List<int>();
            // 外周天 64 刻度圆环与内环星圈闭合成完整星盘轮廓
            for (int i = 0; i < outerN; i++)
            {
                barEdges.Add(i);
                barEdges.Add((i + 1) % outerN);
            }
            for (int i = 0; i < innerN; i++)
            {
                barEdges.Add(outerN + i);
                barEdges.Add(outerN + (i + 1) % innerN);
            }

            int remaining = actualTotal - idx;
            int baseSlots = remaining / 24;
            int extraSlots = remaining - baseSlots * 24;
            for (int t = 0; t < 8 && idx < actualTotal; t++)
            {
                float angle = Mathf.PI * 0.5f - t * Mathf.PI * 2f / 8f;
                Vector2 radialDir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 tanDir = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle));
                Vector2 center = radialDir * 0.56f;
                int pattern = Trigrams[t];
                for (int bar = 0; bar < 3 && idx < actualTotal; bar++)
                {
                    bool solid = ((pattern >> (2 - bar)) & 1) == 1;
                    // 卦爻沿切线环绕排布：上爻最外、下爻靠内，形成标准环形八卦盘
                    float radialOff = (1 - bar) * 0.074f;
                    int barIndex = t * 3 + bar;
                    int slotsThisBar = Mathf.Min(actualTotal - idx,
                        baseSlots + (barIndex < extraSlots ? 1 : 0));
                    int firstSlot = idx;
                    float prevXOff = 0f;
                    for (int k = 0; k < slotsThisBar && idx < actualTotal; k++)
                    {
                        float u = (k + 0.5f) / slotsThisBar;
                        float xOff;
                        if (solid) xOff = Mathf.Lerp(-0.145f, 0.145f, u);
                        else
                        {
                            // 断爻：左右两段留中宫间隙
                            float halfU = u * 2f;
                            xOff = halfU < 1f
                                ? Mathf.Lerp(-0.145f, -0.034f, halfU)
                                : Mathf.Lerp(0.034f, 0.145f, halfU - 1f);
                        }
                        Vector2 local = center + radialDir * radialOff + tanDir * xOff;
                        p.Positions[idx] = new Vector3(local.x, local.y, rng.Signed() * 0.008f);
                        p.Weights[idx] = 1.12f;
                        if (k > 0 && Mathf.Abs(xOff - prevXOff) < 0.035f)
                        {
                            barEdges.Add(idx - 1);
                            barEdges.Add(idx);
                        }
                        prevXOff = xOff;
                        p.Groups[idx++] = 0;
                    }
                    // 阳爻首尾连微光端点，让爻线两端利落收束
                    _ = firstSlot;
                }
            }
            p.Count = idx;
            p.Edges = edges.ToArray();
            p.BarEdges = barEdges.ToArray();
            return p;
        }

        static StarFormationPlan Rings(int n, int seed)
        {
            var rng = new Rng(seed ^ 0x3309);
            var p = NewPlan(n);
            Quaternion q0 = Quaternion.Euler(66f, 0f, 0f);
            Quaternion q1 = Quaternion.Euler(-56f, 40f, 22f);
            Quaternion q2 = Quaternion.Euler(72f, -28f, 54f);
            p.GroupAxes[0] = (q0 * Vector3.up).normalized; p.GroupSpinMultipliers[0] = 0.42f;
            p.GroupAxes[1] = (q1 * Vector3.up).normalized; p.GroupSpinMultipliers[1] = -0.30f;
            p.GroupAxes[2] = (q2 * Vector3.up).normalized; p.GroupSpinMultipliers[2] = 0.21f;

            int coreN = Mathf.Max(16, Mathf.RoundToInt(n * 0.12f));
            int r0 = Mathf.RoundToInt(n * 0.25f);
            int r1 = Mathf.RoundToInt(n * 0.28f);
            int r2 = Mathf.Max(16, n - coreN - r0 - r1);
            float[] radii = { 0.48f, 0.72f, 0.96f };
            Quaternion[] rots = { q0, q1, q2 };
            int[] counts = { r0, r1, r2 };
            int idx = 0;
            // Bright central star cluster
            for (int i = 0; i < coreN; i++)
            {
                Vector3 dir = RandomOnSphere(ref rng);
                float rr = Mathf.Pow(rng.Next01(), 0.65f) * 0.11f;
                p.Positions[idx] = dir * rr;
                p.Weights[idx] = i == 0 ? 2.4f : 1.45f;
                p.Groups[idx++] = 0;
            }
            for (int ring = 0; ring < 3; ring++)
            {
                int c = counts[ring];
                for (int k = 0; k < c; k++)
                {
                    float a = k * Mathf.PI * 2f / c + (ring * 0.37f);
                    Vector3 local = new Vector3(Mathf.Cos(a) * radii[ring], 0f, Mathf.Sin(a) * radii[ring]);
                    p.Positions[idx] = rots[ring] * local;
                    p.Weights[idx] = (k % Mathf.Max(8, c / 12) == 0) ? 1.75f : (0.88f + 0.22f * rng.Next01());
                    p.Groups[idx++] = ring;
                }
            }
            p.Count = idx;
            p.Edges = Array.Empty<int>();
            return p;
        }

        static Vector3 Bezier3(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
        {
            float it = 1f - t;
            return a * (it * it * it) + b * (3f * it * it * t) + c * (3f * it * t * t) + d * (t * t * t);
        }

        static Vector3 Quad3(Vector3 a, Vector3 b, Vector3 c, float t)
        {
            float it = 1f - t;
            return a * (it * it) + b * (2f * it * t) + c * (t * t);
        }

        static StarFormationPlan Crane(int n, int seed)
        {
            var rng = new Rng(seed ^ 0xC7A3);
            var curves = new List<Vector3[]>();
            var spine = new List<Vector3>();
            // Body ellipse rotated slightly
            for (int i = 0; i <= 32; i++)
            {
                float a = i * Mathf.PI * 2f / 32f;
                Vector2 v = new Vector2(Mathf.Cos(a) * 0.13f, Mathf.Sin(a) * 0.20f);
                float ca = Mathf.Cos(-0.32f), sa = Mathf.Sin(-0.32f);
                spine.Add(new Vector3(v.x * ca - v.y * sa - 0.06f, v.x * sa + v.y * ca - 0.06f, 0f));
            }
            curves.Add(spine.ToArray());

            // Neck + head + beak (rising gracefully to upper right)
            var neck = new List<Vector3>();
            for (int i = 0; i <= 34; i++)
            {
                Vector3 v = Bezier3(new Vector3(0.03f, 0.06f, -0.06f), new Vector3(0.30f, 0.28f, -0.06f),
                    new Vector3(0.38f, 0.64f, -0.07f), new Vector3(0.56f, 0.70f, -0.07f), i / 34f);
                neck.Add(v);
            }
            curves.Add(neck.ToArray());
            curves.Add(new[] { new Vector3(0.56f, 0.70f, -0.07f), new Vector3(0.63f, 0.73f, -0.07f),
                new Vector3(0.77f, 0.66f, -0.07f) });
            // Little crest
            curves.Add(new[] { new Vector3(0.60f, 0.73f, -0.07f), new Vector3(0.52f, 0.79f, -0.07f) });

            // Two sweeping wings: leading edge bezier + feather fingers
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 root = new Vector3(side * 0.03f, 0.03f, side * 0.04f);
                Vector3 elbow = new Vector3(side * 0.40f, 0.46f, side * 0.05f);
                Vector3 tip = new Vector3(side * 0.96f, 0.82f, side * 0.06f);
                var lead = new List<Vector3>();
                for (int i = 0; i <= 30; i++) lead.Add(Quad3(root, elbow, tip, i / 30f));
                curves.Add(lead.ToArray());

                // Trailing edge curve and 7 feather fans between leading and trailing
                Vector3 trIn = root + new Vector3(side * 0.02f, -0.17f, 0.02f);
                Vector3 trMid = elbow + new Vector3(-side * 0.10f, -0.22f, 0.02f);
                Vector3 trTip = tip + new Vector3(-side * 0.30f, -0.34f, 0.02f);
                var trail = new List<Vector3>();
                for (int i = 0; i <= 20; i++) trail.Add(Quad3(trIn, trMid, trTip, i / 20f));
                curves.Add(trail.ToArray());

                for (int f = 0; f < 7; f++)
                {
                    float u = (f + 1f) / 8.5f;
                    Vector3 top = Quad3(root, elbow, tip, u);
                    Vector3 bot = Quad3(trIn, trMid, trTip, Mathf.Clamp01(u * 1.06f));
                    var fan = new List<Vector3>();
                    Vector3 mid = Vector3.Lerp(top, bot, 0.55f) + new Vector3(side * 0.05f, -0.02f, 0f);
                    for (int k = 0; k <= 10; k++) fan.Add(Quad3(top, mid, bot, k / 10f));
                    curves.Add(fan.ToArray());
                }
            }

            // Trailing tail feathers and two slender legs
            for (int f = -1; f <= 1; f++)
                curves.Add(new[] { new Vector3(-0.12f, -0.12f, 0.03f), new Vector3(-0.34f, -0.18f + f * 0.06f, 0.04f),
                    new Vector3(-0.52f, -0.14f + f * 0.11f, 0.05f) });
            curves.Add(new[] { new Vector3(-0.05f, -0.22f, 0.03f), new Vector3(-0.26f, -0.44f, 0.05f), new Vector3(-0.44f, -0.58f, 0.06f) });
            curves.Add(new[] { new Vector3(0.0f, -0.23f, 0.02f), new Vector3(-0.18f, -0.50f, 0.04f), new Vector3(-0.33f, -0.68f, 0.05f) });

            // Distribute samples along curves proportional to length
            float totalLen = 0f;
            var lens = new float[curves.Count];
            for (int c = 0; c < curves.Count; c++)
            {
                for (int i = 1; i < curves[c].Length; i++) lens[c] += Vector3.Distance(curves[c][i - 1], curves[c][i]);
                totalLen += lens[c];
            }
            int bodyReserve = Mathf.RoundToInt(n * 0.12f);
            int curveBudget = n - bodyReserve;
            var pts = new List<Vector3>(n);
            var wts = new List<float>(n);
            for (int c = 0; c < curves.Count; c++)
            {
                int samples = Mathf.Max(4, Mathf.RoundToInt(curveBudget * lens[c] / totalLen));
                float[] poly = new float[curves[c].Length];
                for (int i = 1; i < poly.Length; i++) poly[i] = poly[i - 1] + Vector3.Distance(curves[c][i - 1], curves[c][i]);
                for (int k = 0; k < samples; k++)
                {
                    float targetLen = (k + rng.Next01() * 0.85f) / samples * poly[poly.Length - 1];
                    int seg = 1;
                    while (seg < poly.Length - 1 && poly[seg] < targetLen) seg++;
                    float segLen = Mathf.Max(1e-5f, poly[seg] - poly[seg - 1]);
                    float t = Mathf.Clamp01((targetLen - poly[seg - 1]) / segLen);
                    Vector3 p = Vector3.Lerp(curves[c][seg - 1], curves[c][seg], t);
                    p += new Vector3(rng.Signed() * 0.009f, rng.Signed() * 0.009f, rng.Signed() * 0.012f);
                    pts.Add(p);
                    wts.Add(0.85f + 0.25f * rng.Next01());
                }
            }
            // Halo stardust around the crane silhouette
            for (int k = 0; k < bodyReserve && pts.Count < n; k++)
            {
                Vector3 p = curves[0][k % curves[0].Length] + RandomOnSphere(ref rng) * (0.22f + 0.35f * rng.Next01());
                pts.Add(new Vector3(p.x, p.y + 0.15f, p.z * 1.5f));
                wts.Add(0.55f + 0.2f * rng.Next01());
            }
            // Bright constellation anchor stars + calligraphic skeleton edges
            var edges = new List<int>();
            Vector3[] anchors =
            {
                new Vector3(-0.06f, -0.06f, 0f), new Vector3(0.03f, 0.06f, -0.06f),
                new Vector3(0.30f, 0.38f, -0.06f), new Vector3(0.56f, 0.70f, -0.07f),
                new Vector3(0.77f, 0.66f, -0.07f),
                new Vector3(-0.03f, 0.03f, 0.04f), new Vector3(-0.40f, 0.46f, 0.05f), new Vector3(-0.96f, 0.82f, 0.06f),
                new Vector3(0.03f, 0.03f, -0.04f), new Vector3(0.40f, 0.46f, -0.05f), new Vector3(0.96f, 0.82f, -0.06f),
                new Vector3(-0.44f, -0.58f, 0.06f), new Vector3(-0.33f, -0.68f, 0.05f),
                new Vector3(-0.52f, -0.14f, 0.05f)
            };
            var anchorIdx = new int[anchors.Length];
            for (int a = 0; a < anchorIdx.Length; a++) anchorIdx[a] = -1;
            for (int a = 0; a < anchors.Length; a++)
            {
                if (pts.Count >= n) break;
                anchorIdx[a] = pts.Count;
                pts.Add(anchors[a]);
                wts.Add(2.1f);
            }
            int[][] links =
            {
                new[] {0,1,2,3,4}, new[] {5,6,7}, new[] {8,9,10}, new[] {0,11}, new[] {0,12}, new[] {0,13}
            };
            foreach (var chain in links)
                for (int i = 0; i + 1 < chain.Length; i++)
                    if (anchorIdx[chain[i]] >= 0 && anchorIdx[chain[i + 1]] >= 0)
                    {
                        edges.Add(anchorIdx[chain[i]]);
                        edges.Add(anchorIdx[chain[i + 1]]);
                    }

            var plan = NewPlan(Mathf.Min(n, pts.Count));
            for (int i = 0; i < plan.Count; i++)
            {
                plan.Positions[i] = pts[i];
                plan.Weights[i] = wts[i];
                plan.Groups[i] = 0;
            }
            plan.WholeSpinAxis = Vector3.up;
            plan.WholeSpinSpeed = 0.07f; // slow sculptural turn to show 3D depth without losing silhouette
            plan.Edges = edges.ToArray();
            return plan;
        }

        static StarFormationPlan Taiji(int n, int seed)
        {
            var rng = new Rng(seed ^ 0x7719);
            var p = NewPlan(n);
            p.WholeSpinAxis = Vector3.forward;
            p.WholeSpinSpeed = -0.28f;
            int armN = Mathf.RoundToInt(n * 0.38f);
            int eyeN = Mathf.RoundToInt(n * 0.06f);
            int idx = 0;
            for (int arm = 0; arm < 2; arm++)
            {
                float phase = arm * Mathf.PI;
                for (int k = 0; k < armN && idx < n; k++)
                {
                    float u = (k + rng.Next01()) / armN;
                    float r = 0.07f + 0.88f * u;
                    float a = phase + u * Mathf.PI * 2.25f;
                    float spread = (0.07f * (0.35f + u)) * Gaussian(ref rng);
                    Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    Vector3 tang = new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0f);
                    p.Positions[idx] = radial * r + tang * spread + new Vector3(0, 0, -0.14f * (1f - r * r) + rng.Signed() * 0.015f);
                    p.Weights[idx] = 0.85f + 0.3f * u;
                    p.Groups[idx++] = 0;
                }
                // Taiji eye cluster
                Vector3 eye = new Vector3(Mathf.Cos(phase + 1.57f) * 0.42f, Mathf.Sin(phase + 1.57f) * 0.42f, 0f);
                for (int k = 0; k < eyeN && idx < n; k++)
                {
                    Vector3 d = RandomOnSphere(ref rng) * (Mathf.Pow(rng.Next01(), 0.6f) * 0.09f);
                    p.Positions[idx] = eye + d;
                    p.Weights[idx] = k == 0 ? 2.1f : 1.2f;
                    p.Groups[idx++] = 1;
                }
            }
            while (idx < n)
            {
                float a = rng.Next01() * Mathf.PI * 2f;
                p.Positions[idx] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), rng.Signed() * 0.12f) * 1.0f;
                p.Weights[idx] = 0.75f;
                p.Groups[idx++] = 2;
            }
            p.Edges = Array.Empty<int>();
            return p;
        }

        static StarFormationPlan Spire(int n, int seed)
        {
            var rng = new Rng(seed ^ 0x9D41);
            var p = NewPlan(n);
            p.GroupAxes[0] = Vector3.up; p.GroupSpinMultipliers[0] = 0.22f;
            p.GroupAxes[1] = Vector3.up; p.GroupSpinMultipliers[1] = -0.30f;
            p.GroupAxes[2] = Vector3.up; p.GroupSpinMultipliers[2] = 0.36f;
            int ringsN = Mathf.RoundToInt(n * 0.24f);
            int crownN = Mathf.RoundToInt(n * 0.10f);
            int helixN = Mathf.Max(36, n - ringsN - crownN - 1);
            int idx = 0;
            for (int strand = 0; strand < 6; strand++)
            {
                int per = Mathf.Max(6, (helixN - idx) / (6 - strand));
                per = Mathf.Min(per, helixN - idx);
                for (int k = 0; k < per && idx < helixN; k++)
                {
                    float u = (k + rng.Next01() * 0.4f) / per;
                    float a = strand * Mathf.PI / 3f + u * Mathf.PI * 3.4f;
                    float r = Mathf.Lerp(0.62f, 0.18f, u) + 0.04f * Mathf.Sin(u * 12f);
                    p.Positions[idx] = new Vector3(Mathf.Cos(a) * r, Mathf.Lerp(-0.78f, 0.78f, u), Mathf.Sin(a) * r);
                    p.Weights[idx] = (k % 9 == 0) ? 1.5f : 0.95f;
                    p.Groups[idx++] = u < 0.33f ? 0 : (u < 0.66f ? 1 : 2);
                }
            }
            // 3 horizontal ring platforms
            float[] ry = { -0.52f, 0f, 0.48f };
            float[] rr = { 0.76f, 0.58f, 0.40f };
            int platEach = ringsN / 3;
            for (int ring = 0; ring < 3; ring++)
            {
                int c = ring == 2 ? (ringsN - platEach * 2) : platEach;
                for (int k = 0; k < c && idx < n; k++)
                {
                    float a = k * Mathf.PI * 2f / c;
                    p.Positions[idx] = new Vector3(Mathf.Cos(a) * rr[ring], ry[ring], Mathf.Sin(a) * rr[ring]);
                    p.Weights[idx] = (k % 6 == 0) ? 1.6f : 0.9f;
                    p.Groups[idx++] = ring % 2 == 0 ? 2 : 1;
                }
            }
            // Star crown halo + apex star
            for (int k = 0; k < crownN && idx < n - 1; k++)
            {
                float a = k * Mathf.PI * 2f / crownN;
                Vector3 pos = new Vector3(Mathf.Cos(a) * 0.36f, 0.86f + 0.07f * Mathf.Sin(a * 6f), Mathf.Sin(a) * 0.36f);
                p.Positions[idx] = pos;
                p.Weights[idx] = 1.3f;
                p.Groups[idx++] = 2;
            }
            p.Positions[idx] = new Vector3(0f, 1.02f, 0f);
            p.Weights[idx] = 2.5f;
            p.Groups[idx++] = 2;
            while (idx < n) p.Positions[idx++] = Vector3.zero;
            p.Edges = Array.Empty<int>();
            return p;
        }

        static StarFormationPlan Loom(int n, int seed)
        {
            var rng = new Rng(seed ^ 0x4E2B);
            var p = NewPlan(n);
            int warpCount = 7;
            int warpBudget = Mathf.RoundToInt(n * 0.48f);
            int perWarp = Mathf.Max(12, warpBudget / warpCount);
            int idx = 0;
            var warpIndices = new List<int>();
            var edges = new List<int>();
            for (int w = 0; w < warpCount; w++)
            {
                float x0 = (w - 3) * 0.30f;
                int prev = -1;
                int c = (w < warpCount - 1) ? perWarp : Mathf.Max(12, warpBudget - idx);
                for (int k = 0; k < c && idx < n; k++)
                {
                    float u = (k + 0.5f) / c;
                    float y = Mathf.Lerp(-0.86f, 0.86f, u);
                    float x = x0 + 0.026f * Mathf.Sin(y * 5f + w * 0.7f);
                    p.Positions[idx] = new Vector3(x, y, rng.Signed() * 0.004f);
                    bool knot = k % 6 == 0;
                    p.Weights[idx] = knot ? 1.55f : 0.9f;
                    p.Groups[idx] = 0;
                    if (knot && prev >= 0) { edges.Add(prev); edges.Add(idx); }
                    if (knot) prev = idx;
                    idx++;
                }
            }
            // Weft arcs weaving over and under the warp threads (period 0.60 -> sin hits +/-1 at x0 = -0.9,-0.6,...)
            int weftCount = 6;
            int weftBudget = Mathf.Max(24, n - idx);
            int perWeft = Mathf.Max(8, weftBudget / weftCount);
            for (int row = 0; row < weftCount && idx < n; row++)
            {
                float y0 = Mathf.Lerp(-0.72f, 0.72f, row / (float)(weftCount - 1));
                int c = row == weftCount - 1 ? (n - idx) : perWeft;
                for (int k = 0; k < c && idx < n; k++)
                {
                    float u = (k + 0.5f) / c;
                    float x = Mathf.Lerp(-0.95f, 0.95f, u);
                    float z = -0.075f * Mathf.Sin(x * Mathf.PI / 0.30f + Mathf.PI * 0.5f);
                    float y = y0 + 0.028f * Mathf.Cos(x * Mathf.PI / 0.30f);
                    p.Positions[idx] = new Vector3(x, y, z + rng.Signed() * 0.003f);
                    p.Weights[idx] = (k % 11 == 0) ? 1.5f : 0.95f;
                    p.Groups[idx] = 1;
                    idx++;
                }
            }
            p.Count = idx;
            p.WholeSpinAxis = Vector3.up;
            p.WholeSpinSpeed = 0.11f;
            p.GroupAxes[1] = Vector3.up;
            p.GroupSpinMultipliers[1] = 0f;
            p.Edges = edges.ToArray();
            return p;
        }

        static StarFormationPlan Constellation(int n, int seed)
        {
            var rng = new Rng(seed ^ 0x60B7);
            var p = NewPlan(n);
            Vector3[] hubs = new Vector3[9];
            for (int c = 0; c < 9; c++)
            {
                if (c == 0) { hubs[c] = new Vector3(0f, 0f, -0.05f); continue; }
                float a = c * 2.39996323f;
                float r = 0.36f + 0.44f * Mathf.Sqrt((c - 1f) / 7.5f);
                hubs[c] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, rng.Signed() * 0.14f);
            }
            var edges = new List<int>();
            int idx = 0;
            int[] coreIndices = new int[9];
            for (int c = 0; c < 9 && idx < n; c++)
            {
                int members = Mathf.Max(8, Mathf.RoundToInt(n * (c == 0 ? 0.15f : 0.106f)));
                coreIndices[c] = idx;
                for (int k = 0; k < members && idx < n; k++)
                {
                    Vector3 offset = k == 0 ? Vector3.zero : RandomOnSphere(ref rng) * (0.06f + 0.08f * rng.Next01());
                    p.Positions[idx] = hubs[c] + offset;
                    p.Weights[idx] = k == 0 ? 2.2f : (0.85f + 0.35f * rng.Next01());
                    p.Groups[idx++] = c % 3;
                }
            }
            while (idx < n)
            {
                p.Positions[idx] = hubs[idx % 9] + RandomOnSphere(ref rng) * 0.25f;
                p.Weights[idx] = 0.7f;
                p.Groups[idx++] = 0;
            }
            for (int c = 1; c < 9; c++)
            {
                edges.Add(coreIndices[0]); edges.Add(coreIndices[c]);
                int next = (c % 8) + 1;
                edges.Add(coreIndices[c]); edges.Add(coreIndices[next]);
            }
            p.WholeSpinAxis = Vector3.up;
            p.WholeSpinSpeed = 0.10f;
            p.Edges = edges.ToArray();
            return p;
        }

        static StarFormationPlan CondenseHalo(int n, int seed)
        {
            var rng = new Rng(seed ^ 0x88F1);
            var p = NewPlan(n);
            p.GroupAxes[0] = Vector3.up; p.GroupSpinMultipliers[0] = 0.5f;
            p.GroupAxes[1] = Vector3.up; p.GroupSpinMultipliers[1] = -0.7f;
            p.GroupAxes[2] = Vector3.up; p.GroupSpinMultipliers[2] = 0.25f;
            Quaternion q0 = Quaternion.Euler(22f, 0f, 0f);
            Quaternion q1 = Quaternion.Euler(-26f, 30f, 12f);
            int r0 = Mathf.RoundToInt(n * 0.56f);
            int r1 = Mathf.RoundToInt(n * 0.30f);
            int idx = 0;
            for (int k = 0; k < r0; k++)
            {
                float a = k * Mathf.PI * 2f / r0;
                Vector3 pos = q0 * new Vector3(Mathf.Cos(a) * 0.94f, 0f, Mathf.Sin(a) * 0.94f);
                pos += RandomOnSphere(ref rng) * 0.028f;
                p.Positions[idx] = pos;
                p.Weights[idx] = (k % 12 == 0) ? 1.8f : 1.05f;
                p.Groups[idx++] = 0;
            }
            for (int k = 0; k < r1; k++)
            {
                float a = k * Mathf.PI * 2f / r1;
                Vector3 pos = q1 * new Vector3(Mathf.Cos(a) * 0.74f, 0f, Mathf.Sin(a) * 0.74f);
                p.Positions[idx] = pos;
                p.Weights[idx] = 1.0f;
                p.Groups[idx++] = 1;
            }
            while (idx < n)
            {
                p.Positions[idx] = RandomOnSphere(ref rng) * (1.08f + 0.1f * rng.Next01());
                p.Weights[idx] = 0.75f;
                p.Groups[idx++] = 2;
            }
            p.Edges = Array.Empty<int>();
            return p;
        }

        static Vector3 RandomOnSphere(ref Rng rng)
        {
            float z = rng.Signed();
            float a = rng.Next01() * Mathf.PI * 2f;
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
            return new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), z);
        }

        static float Gaussian(ref Rng rng)
        {
            float u1 = Mathf.Max(1e-4f, rng.Next01());
            float u2 = rng.Next01();
            return Mathf.Sqrt(-2f * Mathf.Log(u1)) * Mathf.Cos(2f * Mathf.PI * u2);
        }
    }
}
