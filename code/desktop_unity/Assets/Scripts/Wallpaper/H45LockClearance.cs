using System;
using UnityEngine;

// Optional refinement of the existing H38 front-lock solve only. The next
// link has its own cone: once its root is buried it cannot move that root
// back out. Share some of that clearance with the parent while it can bend.
public static class H45LockClearance
{
    public static bool Enabled(string[] args) => args != null &&
        Array.IndexOf(args, "-h45lockclear") >= 0;

    // H38 clavicle coordinates, +Z in front. Positions, lengths and radii
    // are in shoulder half-spans. Direction and rest are unit vectors. No state is
    // written to bones or velocity. The normal spring solver owns both.
    public static Vector3 Project(Vector3 anchor, Vector3 direction, float length,
        Vector3 rest, Vector3 a, Vector3 b, float radius, float childLength)
    {
        // Keep the existing H38 angular limit. Never re-clamp a free link
        // that has already been moved outside it by another collision.
        const float cosLimit = .94765073f, sinLimit = .31930879f; // 0.325 rad
        float alignment = Vector3.Dot(rest, direction);
        if (!(length > 1e-6f && radius > 1e-6f &&
            length < float.PositiveInfinity && radius < float.PositiveInfinity &&
            Mathf.Abs(direction.sqrMagnitude - 1) < .001f &&
            Mathf.Abs(rest.sqrMagnitude - 1) < .001f &&
            alignment > cosLimit)) return direction;

        Vector3 rod = b - a;
        float inv = rod.sqrMagnitude > 1e-12f ? 1 / rod.sqrMagnitude : 0;
        Vector3 offset = anchor - a;
        Vector3 Separation(Vector3 p) => p - rod * Mathf.Clamp01(Vector3.Dot(p, rod) * inv);
        float Need(Vector3 p)
        {
            var delta = Separation(p);
            // A capsule contact alone can be intentional. Only act when
            // THIS sample also falls behind the current collar surface.
            // Don't pull a lock on the back of a shoulder through its centre.
            float deficit = radius * radius - delta.sqrMagnitude;
            if (!(deficit > 0 && delta.z > 0)) return 0;
            float front = Behind(p + a);
            // The squared-distance deficit divided by the diameter never
            // exceeds the radial overlap. Fade out near the tangent plane.
            return Mathf.Min(front, deficit / (2 * radius)) * Mathf.Clamp01(delta.z / radius);
        }
        float Behind(Vector3 q) => Mathf.Max(0, H38Collar.Depth(q.x, q.y) - q.z);

        Vector3 step = direction * length;
        float mid = Need(offset + .5f * step), tip = Need(offset + step);
        float depth = Mathf.Max(2 * mid, tip);
        float span = childLength > 0 && childLength < float.PositiveInfinity
            ? Mathf.Min(1, childLength / length) : 0;
        float middle = 1 + .5f * span, end = 1 + span;
        if (span > 0)
        {
            // Extrapolate only one link. Divide by reach once for the lever
            // arm and once for the uncertainty about the child's direction.
            depth = Mathf.Max(depth, Need(offset + middle * step) / (middle * middle));
            depth = Mathf.Max(depth, Need(offset + end * step) / (end * end));
        }
        if (!(depth > 0)) return direction;

        // Use the remaining cone smoothly. A saturated parent keeps its
        // solved tangent even when a neighbouring contact comes and goes.
        float room = Mathf.Clamp01((alignment - cosLimit) / (1 - cosLimit));
        float lift = Mathf.Min(sinLimit * room, depth / length);
        Vector3 next = (direction + Vector3.forward * lift).normalized;
        float dot = Vector3.Dot(next, rest);
        if (dot < cosLimit)
            next = rest * cosLimit + (next - rest * dot).normalized * sinLimit;
        if (!(next.z > direction.z)) return direction;

        // At an oblique shoulder, moving the tip forward can put the
        // middle of the same link deeper in the capsule. Keep V2 if any
        // of the sampled gaps would be worse, including on the far side.
        bool Safe(float t)
        {
            float prior = Separation(offset + t * step).sqrMagnitude;
            float after = Separation(offset + (t * length) * next).sqrMagnitude;
            return after >= Mathf.Min(prior, radius * radius) &&
                Behind(anchor + (t * length) * next) <= Behind(anchor + t * step);
        }
        return Safe(.5f) && Safe(1) && (span <= 0 || (Safe(middle) && Safe(end))) ? next : direction;
    }
}
