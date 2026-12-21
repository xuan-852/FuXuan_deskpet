#if UNITY_EDITOR
using UnityEngine;

// A strict edge crossing excludes coplanar contact and touching a seam.
// For proximity, measure actual points against the closed triangle, not
// against its infinite plane or its centroid.
public readonly struct M19SkinFace
{
    public readonly Vector3 A, B, C, Low, High;
    readonly Vector3 normal;

    public M19SkinFace(Vector3 a, Vector3 b, Vector3 c)
    {
        A = a; B = b; C = c;
        Low = Vector3.Min(a, Vector3.Min(b, c));
        High = Vector3.Max(a, Vector3.Max(b, c));
        normal = Vector3.Cross(b - a, c - a);
    }

    bool Inside(Vector3 p, float tolerance) =>
        Vector3.Dot(Vector3.Cross(B-A, p-A), normal) > tolerance &&
        Vector3.Dot(Vector3.Cross(C-B, p-B), normal) > tolerance &&
        Vector3.Dot(Vector3.Cross(A-C, p-C), normal) > tolerance;

    bool Cuts(Vector3 p, Vector3 q) => Cuts(p, q, out _);

    bool Cuts(Vector3 p, Vector3 q, out Vector3 hit)
    {
        hit = default;
        float d = Vector3.Dot(p-A, normal), e = Vector3.Dot(q-A, normal);
        if (d*e >= 0f) return false;
        float n2 = normal.sqrMagnitude;
        if (n2 < 1e-18f || Mathf.Min(d*d, e*e) <= 1e-12f * n2) return false;
        hit = p + (q-p) * (d / (d-e));
        return Inside(hit, n2 * 1e-6f);
    }

    public bool CrossingPoint(in M19SkinFace t, out Vector3 hit) =>
        Cuts(t.A,t.B,out hit) || Cuts(t.B,t.C,out hit) || Cuts(t.C,t.A,out hit) ||
        t.Cuts(A,B,out hit) || t.Cuts(B,C,out hit) || t.Cuts(C,A,out hit);

    public bool Blocks(Vector3 eye, Vector3 end) => Cuts(eye, end);

    public bool Crosses(in M19SkinFace t) =>
        Cuts(t.A,t.B) || Cuts(t.B,t.C) || Cuts(t.C,t.A) ||
        t.Cuts(A,B) || t.Cuts(B,C) || t.Cuts(C,A);

    static float EdgeSq(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 d = b-a;
        float u = Mathf.Clamp01(Vector3.Dot(p-a, d) / Mathf.Max(1e-20f, d.sqrMagnitude));
        return (p-a-d*u).sqrMagnitude;
    }

    public float PointSq(Vector3 p)
    {
        float n2 = normal.sqrMagnitude;
        if (n2 > 1e-18f && Inside(p, 0f))
        {
            float d = Vector3.Dot(normal, p-A);
            return d*d / n2;
        }
        return Mathf.Min(EdgeSq(p,A,B), Mathf.Min(EdgeSq(p,B,C), EdgeSq(p,C,A)));
    }
}
#endif
