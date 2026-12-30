using System;
using UnityEngine;

// Limit projection-generated angular impulses to the same angular speed the
// spring already permits. The reference is the last solved rod in the chest
// frame. Every substep and projection pass sees the same frame boundary.
public static class H45Strand
{
    public static bool Enabled(string[] args) => args != null &&
        Array.IndexOf(args,"-h45") >= 0 && Array.IndexOf(args,"-h45strand") >= 0;

    // All inputs are unit vectors. With an antipodal discontinuity there
    // is no measured tangent to preserve, so retain the solved pose.
    static Vector3 Bound(Vector3 from, Vector3 to, float angle)
    {
        float dot = Mathf.Clamp(Vector3.Dot(from,to),-1,1);
        if (dot >= Mathf.Cos(angle)) return to;
        var tangent = to-from*dot;
        if (tangent.sqrMagnitude < 1e-9f) return to;
        return from*Mathf.Cos(angle) + tangent.normalized*Mathf.Sin(angle);
    }

    public static Vector3 Resolve(Vector3 previous, Vector3 current, Vector3 rest,
        float angularSpeed, float dt)
    {
        if (!(dt > 0 && dt <= .05f && angularSpeed > 0 &&
            Mathf.Abs(previous.sqrMagnitude-1) < .001f &&
            Mathf.Abs(current.sqrMagnitude-1) < .001f &&
            Mathf.Abs(rest.sqrMagnitude-1) < .001f)) return current;
        float limit = angularSpeed*dt;
        if (limit >= Mathf.PI || Vector3.Dot(previous,current) >= Mathf.Cos(limit)) return current;
        Vector3 next = Bound(previous,current,limit);

        // The parent may already have moved farther than this budget.
        // Satisfy the H38 bend bound first. A contact that the solver placed
        // outside it may keep its current angle, never a larger excursion.
        float minimum = Mathf.Min(.94765073f,Vector3.Dot(rest,current));
        if (Vector3.Dot(next,rest) >= minimum) return next;
        var clamped = Bound(rest,next,Mathf.Acos(Mathf.Clamp(minimum,-1,1)));
        return Vector3.Dot(rest,clamped) < minimum-.00001f ? current : clamped;
    }
}
