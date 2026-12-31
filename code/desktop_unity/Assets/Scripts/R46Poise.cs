#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// Balance against the planted feet. The camera never supplies an arm target.
public sealed class R46Poise : IPoseLayer
{
    [FxExport("pose.poise46")]
    static FxUnit Create() => FxPose.Extra("pose.poise46", "poise", () => new R46Poise());

    readonly R45Poise stance = new R45Poise(
        new R37Poise { PrecisePlant = true, FollowStance = true }, RestArms);

    public int Order => stance.Order;
    public void ApplyPose(PoseFrame frame) => Step(frame, Time.frameCount, Time.unscaledDeltaTime);
    internal void Step(PoseFrame frame, int tick, float dt) => stance.Step(frame, tick, dt);

    static Vector3 At(PoseFrame f, H bone) => f.WorldMatrix(bone).GetColumn(3);

    static void RestArms(PoseFrame f)
    {
        var shoulders = At(f, H.LeftUpperArm) - At(f, H.RightUpperArm);
        var across = Vector3.ProjectOnPlane(shoulders, Vector3.up);
        if (across.sqrMagnitude < .0001f) return;
        across.Normalize();
        var front = Vector3.Cross(Vector3.up, across);
        var left = At(f, H.LeftFoot);
        var right = At(f, H.RightFoot);
        float span = Mathf.Max(.02f, Mathf.Abs(Vector3.Dot(left - right, across)));
        float offset = Vector3.Dot(At(f, H.Hips) - .5f * (left + right), across);
        float load = Mathf.Clamp(4f * offset / span, -1f, 1f);
        Relax(f, true, across, front, load);
        Relax(f, false, -across, front, -load);
    }

    // Apply a bounded swing to the current segment. Leave its roll, authored
    // hand shape and all individual finger rotations to the source.
    static void Swing(PoseFrame f, H bone, Vector3 from, Vector3 toward, float limit, float weight)
    {
        var axis = Vector3.Cross(from, toward);
        if (!(axis.sqrMagnitude > 1e-10f)) return;
        float angle = Mathf.Min(limit, Vector3.Angle(from, toward));
        f.AddWorldRotation(bone, axis.normalized, angle * weight);
    }

    static void Relax(PoseFrame f, bool left, Vector3 outside, Vector3 front, float load)
    {
        H shoulder = left ? H.LeftShoulder : H.RightShoulder;
        H upper = left ? H.LeftUpperArm : H.RightUpperArm;
        H lower = left ? H.LeftLowerArm : H.RightLowerArm;
        H hand = left ? H.LeftHand : H.RightHand;
        H finger = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
        if (!f.HasBone(lower) || !f.HasBone(hand)) return;

        var a = At(f, upper);
        var b = At(f, lower);
        var c = At(f, hand);
        float arm = (b - a).magnitude, forearm = (c - b).magnitude;
        if (!(arm > .01f && forearm > .01f)) return;
        float length = arm + forearm;
        float low = Mathf.InverseLerp(.38f, .78f, (a.y - c.y) / length);
        float loose = Mathf.InverseLerp(.04f, .52f, (b.y - c.y) / forearm);
        float weight = f.PoiseWeight37 * Mathf.SmoothStep(0, 1, low * loose);
        if (!(weight > 0)) return;
        float bend = Mathf.Clamp(Vector3.Dot((c - b) / forearm - (b - a) / arm, front), 0, .65f);

        // Drop a raised clavicle first, then hang the elbow from its new pivot.
        if (f.HasBone(shoulder))
        {
            var clavicle = a - At(f, shoulder);
            var horizontal = Vector3.ProjectOnPlane(clavicle, Vector3.up);
            if (clavicle.y > 0 && Vector3.Dot(horizontal, outside) > .005f)
                Swing(f, shoulder, clavicle, horizontal, 5f, .7f * weight);
            a = At(f, upper);
            b = At(f, lower);
        }

        var hip = At(f, left ? H.LeftUpperLeg : H.RightUpperLeg);
        float room = Mathf.Clamp((Vector3.Dot(hip - a, outside) + .13f * length) / arm, .07f, .21f);
        var gravity = Vector3.down;
        Swing(f, upper, b - a, gravity + room * outside - front * (.04f + .025f * load),
            29f, .86f * weight);

        // Let the free arm flex a little more. Preserve part of the original
        // bend and leave final contact with the garment to the downstream layer.
        b = At(f, lower);
        c = At(f, hand);
        float clearance = Mathf.Clamp((Vector3.Dot(hip - b, outside) + .13f * length) / forearm, -.10f, .08f);
        float flex = .18f + .2f * bend - .065f * load;
        Swing(f, lower, c - b, gravity + flex * front + clearance * outside, 32f, .83f * weight);

        // A hanging hand follows the new forearm, without a second sharp bend.
        if (!f.HasBone(finger)) return;
        c = At(f, hand);
        var line = Vector3.Lerp((c - b).normalized, gravity, .26f);
        Swing(f, hand, At(f, finger) - c, line, 25f, .82f * weight);
    }
}
#endif
