#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// Per-character observation posture. The caller owns permission, gaze and the
// final reach. All geometry below comes from this frame's proposed skeleton.
internal sealed class R42Carriage
{
    int lastFrame = -1;
    float weight, velocity, support, lead, chosen, effort;
    Vector3 focus, ribs;

    static Vector3 At(PoseFrame f, H bone) => f.WorldMatrix(bone).GetColumn(3);
    static float Follow(float dt, float tau) => 1f - Mathf.Exp(-dt / tau);
    static float Ease(float a, float b, float x) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, x));

    void Clear()
    {
        weight = velocity = support = lead = chosen = effort = 0;
        ribs = focus = default;
    }

    // Estimate lateral loading from the admitted stance. No lower-body edits.
    static float Shift(PoseFrame f, Vector3 across, float width)
    {
        if (!f.HasBone(H.Hips) || !f.HasBone(H.LeftFoot) || !f.HasBone(H.RightFoot)) return 0;
        var l = At(f, H.LeftFoot);
        var r = At(f, H.RightFoot);
        var span = Mathf.Max(.32f * width, Mathf.Abs(Vector3.Dot(l - r, across)));
        var offset = Vector3.Dot(At(f, H.Hips) - (l + r) * .5f, across);
        return Mathf.Clamp(offset * 3.5f / span, -1, 1) * Mathf.Clamp01(f.PoiseWeight37);
    }

    // Chest-relative metres, left = +X, forward = -Z. Side is the reaching
    // hand, never a command to point the other hand towards the subject.
    public void Shape(PoseFrame f, Vector3 localAttention, float engagement, float reach, float side, float dt)
    {
        int frame = Time.frameCount;
        if (f == null || !(dt > 0 && dt <= .22f && localAttention.sqrMagnitude < float.MaxValue) ||
            !f.HasBone(H.Chest) || !f.HasBone(H.LeftUpperArm) || !f.HasBone(H.RightUpperArm) ||
            f.LeftHandSupport.Weight > 0 || f.RightHandSupport.Weight > 0)
        {
            Clear();
            return;
        }
        if (frame - lastFrame > 1) Clear();
        lastFrame = frame;
        dt = Mathf.Min(dt, .075f);
        reach = Mathf.Clamp01(reach);
        float acting = reach * Mathf.Clamp(side, -1, 1);
        // A settled, quiet inspection should still carry both sleeves. Low
        // walking engagement yields to the arm swing supplied by locomotion.
        float demand = Mathf.Max(Ease(.11f, .67f, engagement), reach);
        weight = Mathf.SmoothDamp(weight, demand, ref velocity, .22f, 4f, dt);
        if (demand <= 0 && weight < .001f) { Clear(); return; }

        var span = At(f, H.LeftUpperArm) - At(f, H.RightUpperArm);
        var across = Vector3.ProjectOnPlane(span, Vector3.up);
        float width = across.magnitude;
        if (!(width > .014f)) { Clear(); return; }
        across /= width;
        var front = Vector3.Cross(Vector3.up, across);
        float eye = f.HasBone(H.Head) ? At(f, H.Head).y - At(f, H.Chest).y + .15f * width : width;
        var sight = localAttention - Vector3.up * eye;
        float distance = sight.magnitude;
        var intent = sight / Mathf.Max(width, distance);
        intent.z = 1 - Ease(1.1f, 4f, distance / width);
        if (demand > 0) focus = Vector3.Lerp(focus, intent, Follow(dt, .14f));
        ribs = Vector3.Lerp(ribs, focus, Follow(dt, .28f));
        support = Mathf.Lerp(support, Shift(f, across, width), Follow(dt, .29f));
        // A high, extended reach needs more counterbalance. Let it unwind
        // gradually after release instead of dropping the free elbow.
        float cost = Mathf.Clamp01(.47f + .25f * localAttention.y / width +
            .18f * localAttention.magnitude / width);
        effort = Mathf.Lerp(effort, acting * cost, Follow(dt, reach > 0 ? .21f : .49f));

        // Choose the upper sleeve from the view and accepted weight shift.
        // Hysteresis keeps it on the same side through small saccades.
        float cue = .82f * ribs.x + .42f * front.x - .34f * support;
        if (chosen == 0)
            chosen = Mathf.Sign(Mathf.Abs(intent.x) > .12f ? intent.x : front.x);
        else if (reach < .05f && chosen * cue < -.49f) chosen = -chosen;
        lead = Mathf.Lerp(lead, chosen, Follow(dt, .41f));

        float profile = Mathf.Abs(front.x);
        float open = front.x * profile;
        float diagonal = lead * (1 - Ease(.04f, .40f, profile));
        float yaw = weight * (10f * open - 9f * ribs.x - 8f * diagonal + 3f * effort);
        float bow = weight * (1.8f + 4.1f * ribs.y - 4.6f * ribs.z);
        float tilt = weight * (2.9f * ribs.x - 1.6f * support + 2.1f * lead - 2.5f * effort);
        f.AddWorldRotation(H.Spine, Vector3.up, .4f * yaw);
        f.AddWorldRotation(H.Chest, Vector3.up, .6f * yaw);
        across = Quaternion.AngleAxis(yaw, Vector3.up) * across;
        front = Vector3.Cross(Vector3.up, across);
        f.AddWorldRotation(H.Spine, across, .43f * bow);
        f.AddWorldRotation(H.Chest, across, .57f * bow);
        f.AddWorldRotation(H.Chest, front, tilt);

        // Unwind most of the rib rotation at the neck so that the gaze
        // already proposed upstream keeps its direction. Leave eyes alone.
        float look = -yaw - weight * 3.3f * focus.x;
        float nod = -bow + weight * (4.5f * focus.y - 1.3f * focus.z);
        f.AddWorldRotation(H.Neck, Vector3.up, .65f * look);
        f.AddWorldRotation(H.Head, Vector3.up, .35f * look);
        f.AddWorldRotation(H.Neck, across, .6f * nod);
        f.AddWorldRotation(H.Head, across, .4f * nod);
        f.AddWorldRotation(H.Head, front, weight * (3.1f * focus.x - 2.8f * lead) - tilt);

        var centre = .5f * (At(f, H.LeftUpperArm) + At(f, H.RightUpperArm));
        Arm(f, true, centre, across, front, acting);
        Arm(f, false, centre, -across, front, -acting);
    }

    void Arm(PoseFrame f, bool left, Vector3 centre, Vector3 outside, Vector3 front, float active)
    {
        float mix = weight * (1 - Ease(.48f, .93f, active));
        if (mix < .001f) return;
        H upper = left ? H.LeftUpperArm : H.RightUpperArm;
        H lower = left ? H.LeftLowerArm : H.RightLowerArm;
        H hand = left ? H.LeftHand : H.RightHand;
        if (!f.HasBone(lower) || !f.HasBone(hand)) return;
        var a = At(f, upper);
        var b = At(f, lower);
        var c = At(f, hand);
        float u = (b - a).magnitude, v = (c - b).magnitude, length = u + v;
        if (!(length > .04f && Mathf.Min(u, v) > .31f * length)) return;

        float sign = left ? 1 : -1;
        float other = Mathf.Clamp01(-sign * effort);
        float high = sign * lead;
        float separate = 1 - high * high;
        // Two staggered planes in front of the waist, sized to this rig.
        // During a change of sides, part the wrists before exchanging height.
        // When the partner reaches, gather the sleeve below the open lane.
        float lateral = .10f - .058f * high + .17f * separate +
            sign * (.065f * ribs.x - .054f * support);
        float drop = .605f - .093f * high - .046f * ribs.y - .039f * ribs.z;
        float depth = .408f + .067f * high + .042f * Mathf.Abs(front.x);
        lateral = Mathf.Lerp(lateral, .137f, other);
        drop = Mathf.Lerp(drop, .58f - .052f * ribs.y, other);
        depth = Mathf.Lerp(depth, .36f, other);
        var goal = centre + length * (outside * lateral + Vector3.down * drop + front * depth);
        goal = a + Vector3.ClampMagnitude(goal - a, .925f * length);
        var qUpper = f.GetRotation(upper);
        var qLower = f.GetRotation(lower);
        var qHand = f.GetRotation(hand);
        var pole = outside * (1.08f + .17f * high) - front * .85f + Vector3.down * .40f;
        if (f.SolveTwoBone(upper, lower, hand, goal, pole, 1) > .001f)
        {
            f.SetRotation(upper, qUpper);
            f.SetRotation(lower, qLower);
            f.SetRotation(hand, qHand);
            return;
        }

        // Share the elbow's inward swivel with the upper arm without
        // changing the solved wrist point. The fingers retain their synergy.
        var elbow = At(f, lower);
        var axis = (elbow - a).normalized;
        float swivel = Roll(axis, front, goal - elbow);
        f.AddWorldRotation(upper, axis, swivel);
        f.AddWorldRotation(lower, axis, -swivel);
        f.SetRotation(hand, qHand);
        var middle = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
        if (f.HasBone(middle))
        {
            var palm = At(f, hand);
            var ray = (palm - elbow).normalized;
            var index = left ? H.LeftIndexProximal : H.RightIndexProximal;
            var little = left ? H.LeftLittleProximal : H.RightLittleProximal;
            if (f.HasBone(index) && f.HasBone(little))
            {
                var normal = Vector3.Cross(At(f, middle) - palm, At(f, index) - At(f, little)) * -sign;
                var facing = -front - outside * .19f - Vector3.up * (.49f * high);
                f.AddWorldRotation(lower, ray, Roll(ray, normal, facing));
            }
            var drape = -outside + Vector3.down * (.42f - .12f * high) + front * .11f;
            var target = Vector3.RotateTowards(ray, drape.normalized, 31f * Mathf.Deg2Rad, 0);
            var finger = At(f, middle) - palm;
            var bend = Vector3.Cross(finger, target);
            if (bend.sqrMagnitude > 1e-10f)
                f.AddWorldRotation(hand, bend.normalized, Mathf.Min(39f, Vector3.Angle(finger, target)));
        }
        f.SetRotation(upper, Quaternion.Slerp(qUpper, f.GetRotation(upper), mix));
        f.SetRotation(lower, Quaternion.Slerp(qLower, f.GetRotation(lower), mix));
        f.SetRotation(hand, Quaternion.Slerp(qHand, f.GetRotation(hand), mix));
    }

    static float Roll(Vector3 axis, Vector3 from, Vector3 to)
    {
        var a = Vector3.ProjectOnPlane(from, axis).normalized;
        var b = Vector3.ProjectOnPlane(to, axis).normalized;
        // Keep the correction continuous even for an inverted incoming palm.
        float turn = Mathf.Atan2(Vector3.Dot(axis, Vector3.Cross(a, b)), Mathf.Max(.38f, Vector3.Dot(a, b)));
        return Mathf.Clamp(turn * Mathf.Rad2Deg, -57f, 57f);
    }
}
#endif
