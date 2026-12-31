using UnityEngine;

// R38 round 1: pure external light-dot world input (no actor/model reads, no action output).
// Units: meters relative to fixed world anchor near the initial standing chest.
// Axes: x+ screen-right, y+ up, z+ toward viewer. Character height ~1.45m.
// Reachable hand zone roughly |x|=.12~.4, y=-.22~+.10, z=.18~.36; far |x| up to ~.78, y up to ~.6.
// Identity contract:
//   - Return value in {0,1,2} is the number of active lights; unused out slots have Id = -1 and Position = zero.
//   - One continuous lifetime owns one fixed Id and its Position is continuous in t (C0 at every knot).
//   - Ids are never reused after disappearing within a variant. A target switch always changes Id
//     (including the instantaneous switch at t=117 where position jumps without a gap).
// Variants:
//   0 = main 160s schedule; 1 = counterfactual (bit-identical to variant 0 for t < 10, continuous branch at t=10
//       with same Id=1 flying a different direction, and left/right mirror of main for t >= 28);
//   2 = empty field (always 0). Unknown variants and t outside [0,160] return 0.
public static class Flight38
{
    public struct Light
    {
        public int Id;
        public UnityEngine.Vector3 Position;
    }

    static readonly Light None = new Light { Id = -1, Position = Vector3.zero };

    public static int Sample(float t, int variant, out Light a, out Light b)
    {
        a = None;
        b = None;
        if (!(t >= 0f && t <= 160f)) return 0;
        if (variant == 2) return 0;
        if (variant == 1)
        {
            if (t < 10f) return SampleMain(t, out a, out b);
            if (t < 28f) return SampleCounterBranch(t, out a, out b);
            int nm = SampleMain(t, out a, out b);
            if (nm >= 1) a.Position = new Vector3(-a.Position.x, a.Position.y, a.Position.z);
            if (nm >= 2) b.Position = new Vector3(-b.Position.x, b.Position.y, b.Position.z);
            return nm;
        }
        if (variant != 0) return 0;
        return SampleMain(t, out a, out b);
    }

    // Quintic smoothstep blend; exact endpoints avoid float rounding at knots.
    static Vector3 Blend(Vector3 p0, Vector3 p1, float u)
    {
        if (u <= 0f) return p0;
        if (u >= 1f) return p1;
        float s = u * u * u * (u * (u * 6f - 15f) + 10f);
        return Vector3.LerpUnclamped(p0, p1, s);
    }

    static Vector3 Seg(float t, float t0, float t1, Vector3 p0, Vector3 p1) =>
        Blend(p0, p1, (t - t0) / (t1 - t0));

    // Main variant Id=1 continuous trajectory on [1, 28):
    // approach right palm -> hover at palm edge -> reverse direction up-right -> move away -> vanish at t=28.
    static Vector3 MainLight1Pos(float t)
    {
        var p0 = new Vector3(.78f, .08f, .32f);
        var p1 = new Vector3(.26f, -.08f, .26f);
        var p2 = new Vector3(.22f, -.06f, .25f);
        var p3 = new Vector3(.56f, .22f, .31f);
        var p4 = new Vector3(.72f, .48f, .34f);
        var p5 = new Vector3(.70f, .46f, .33f);
        if (t < 6f) return Seg(t, 1f, 6f, p0, p1);
        if (t < 9f) return Seg(t, 6f, 9f, p1, p2);
        if (t < 14f) return Seg(t, 9f, 14f, p2, p3);
        if (t < 26f) return Seg(t, 14f, 26f, p3, p4);
        return Seg(t, 26f, 28f, p4, p5);
    }

    // Counterfactual branch on [10, 28): same Id=1, position-continuous at t=10 from MainLight1Pos(10),
    // turns down-right instead of up-right.
    static int SampleCounterBranch(float t, out Light a, out Light b)
    {
        b = None;
        Vector3 branch = MainLight1Pos(10f);
        Vector3 q1 = new Vector3(.52f, -.20f, .30f);
        Vector3 q2 = new Vector3(.64f, -.16f, .32f);
        Vector3 q3 = new Vector3(.60f, -.14f, .31f);
        Vector3 pos;
        if (t < 17f) pos = Seg(t, 10f, 17f, branch, q1);
        else if (t < 24f) pos = Seg(t, 17f, 24f, q1, q2);
        else pos = Seg(t, 24f, 28f, q2, q3);
        a = new Light { Id = 1, Position = pos };
        return 1;
    }

    static int SampleMain(float t, out Light a, out Light b)
    {
        a = None;
        b = None;

        if (t < 1f) return 0; // [0,1) baseline empty

        if (t < 28f) // [1,28) Id=1 approach / palm-edge / turn / away / vanish at 28
        {
            a = new Light { Id = 1, Position = MainLight1Pos(t) };
            return 1;
        }

        if (t < 30f) return 0; // [28,30) vanished gap

        if (t < 44f) // [30,44) Id=2 slow left-far to left-palm approach (8s) + hover
        {
            Vector3 pos = t < 38f
                ? Seg(t, 30f, 38f, new Vector3(-.78f, .12f, .34f), new Vector3(-.24f, -.06f, .26f))
                : Seg(t, 38f, 44f, new Vector3(-.24f, -.06f, .26f), new Vector3(-.22f, -.04f, .25f));
            a = new Light { Id = 2, Position = pos };
            return 1;
        }

        if (t < 56f) // [44,56) Id=3 fast dive from high right (2.2s) then small arc
        {
            Vector3 pos;
            if (t < 46.2f) pos = Seg(t, 44f, 46.2f, new Vector3(.68f, .56f, .34f), new Vector3(.28f, .04f, .27f));
            else if (t < 51f) pos = Seg(t, 46.2f, 51f, new Vector3(.28f, .04f, .27f), new Vector3(.33f, .11f, .29f));
            else pos = Seg(t, 51f, 56f, new Vector3(.33f, .11f, .29f), new Vector3(.29f, .06f, .28f));
            a = new Light { Id = 3, Position = pos };
            return 1;
        }

        if (t < 68f) // [56,68) Id=4 passive stationary light (bit-exact fixed position)
        {
            a = new Light { Id = 4, Position = new Vector3(.28f, -.06f, .27f) };
            return 1;
        }

        if (t < 82f) // [68,82) Id=5 mid-flight abrupt direction reversal at t=72 (position continuous, same Id)
        {
            Vector3 pos;
            if (t < 72f) pos = Seg(t, 68f, 72f, new Vector3(-.55f, -.12f, .28f), new Vector3(.02f, -.12f, .27f));
            else if (t < 77f) pos = Seg(t, 72f, 77f, new Vector3(.02f, -.12f, .27f), new Vector3(-.32f, .08f, .26f));
            else pos = Seg(t, 77f, 82f, new Vector3(-.32f, .08f, .26f), new Vector3(-.30f, .10f, .26f));
            a = new Light { Id = 5, Position = pos };
            return 1;
        }

        if (t < 89f) // [82,89) Id=6 out-of-bounds high (y ~.88-.92 > .6 max reachable y)
        {
            a = new Light { Id = 6, Position = Seg(t, 82f, 89f, new Vector3(.22f, .88f, .28f), new Vector3(-.18f, .92f, .28f)) };
            return 1;
        }

        if (t < 96f) // [89,96) Id=7 out-of-bounds far lateral (|x| .96-1.08 > .78 far reach)
        {
            a = new Light { Id = 7, Position = Seg(t, 89f, 96f, new Vector3(-1.08f, -.05f, .28f), new Vector3(-.96f, -.05f, .28f)) };
            return 1;
        }

        if (t < 114f) // [96,114) dual targets: a = Id=8 (left), b = Id=9 (right), separation >= .4m
        {
            Vector3 pa = t < 105f
                ? Seg(t, 96f, 105f, new Vector3(-.26f, -.04f, .26f), new Vector3(-.19f, .03f, .28f))
                : Seg(t, 105f, 114f, new Vector3(-.19f, .03f, .28f), new Vector3(-.23f, .06f, .27f));
            Vector3 pb = t < 105f
                ? Seg(t, 96f, 105f, new Vector3(.30f, -.02f, .28f), new Vector3(.23f, -.09f, .25f))
                : Seg(t, 105f, 114f, new Vector3(.23f, -.09f, .25f), new Vector3(.27f, -.05f, .26f));
            a = new Light { Id = 8, Position = pa };
            b = new Light { Id = 9, Position = pb };
            return 2;
        }

        if (t < 117f) // [114,117) Id=10 pre-switch hover
        {
            a = new Light { Id = 10, Position = Seg(t, 114f, 117f, new Vector3(.32f, -.12f, .28f), new Vector3(.30f, -.11f, .28f)) };
            return 1;
        }

        if (t < 124f) // [117,124) Id=11 target switch at t=117 (new Id, new location)
        {
            a = new Light { Id = 11, Position = Seg(t, 117f, 124f, new Vector3(-.32f, -.08f, .26f), new Vector3(-.28f, -.06f, .26f)) };
            return 1;
        }

        if (t < 136f) // [124,136) Id=12 excursion to far/high edge (still within .78 / .6) and back to palm
        {
            Vector3 pos = t < 130f
                ? Seg(t, 124f, 130f, new Vector3(-.26f, -.04f, .26f), new Vector3(.48f, .38f, .31f))
                : Seg(t, 130f, 136f, new Vector3(.48f, .38f, .31f), new Vector3(.24f, -.06f, .26f));
            a = new Light { Id = 12, Position = pos };
            return 1;
        }

        if (t < 146f) // [136,146) Id=13 near-depth approach to z=.21 inside palm z range, then slight recede
        {
            Vector3 pos = t < 141f
                ? Seg(t, 136f, 141f, new Vector3(-.14f, -.02f, .32f), new Vector3(-.18f, -.06f, .21f))
                : Seg(t, 141f, 146f, new Vector3(-.18f, -.06f, .21f), new Vector3(-.20f, .02f, .30f));
            a = new Light { Id = 13, Position = pos };
            return 1;
        }

        if (t < 150f) // [146,150) Id=14 brief appearance then vanish
        {
            a = new Light { Id = 14, Position = Seg(t, 146f, 150f, new Vector3(.25f, -.06f, .26f), new Vector3(.29f, -.03f, .27f)) };
            return 1;
        }

        return 0; // [150,160] clean static recovery tail
    }
}
