#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// Per-rig observation posture, evaluated after gaze and finger synergy. This
// adapter only edits the proposed upper body. Contact IK owns the final reach.
internal sealed class R41Carriage
{
    float weight, weightSpeed, balance;
    Vector3 attention, shoulders;
    Vector2 hands;
    int last = -1;
    bool triedPrior;
    HandReachPrior prior;

    static Vector3 At(PoseFrame frame, H joint) => frame.WorldMatrix(joint).GetColumn(3);
    static float Follow(float dt, float response) => 1 - Mathf.Exp(-dt / response);
    static float Ease(float value) => Mathf.SmoothStep(0, 1, value);

    void Reset()
    {
        weight = weightSpeed = balance = 0;
        attention = shoulders = default;
        hands = default;
    }

    // localAttention is in metres from the chest, +X left and -Z forward.
    // The frame counter rejects stale history on a handoff. There is no
    // animation clock: stable input converges to a stable correction.
    public void Shape(PoseFrame f, Vector3 localAttention, float engagement, float reach, float side, float dt)
    {
        int tick = Time.frameCount;
        if (f == null || f.LeftHandSupport.Weight > 0 || f.RightHandSupport.Weight > 0 ||
            !f.HasBone(H.Chest) || !f.HasBone(H.LeftUpperArm) || !f.HasBone(H.RightUpperArm) ||
            !(dt >= 0 && localAttention.sqrMagnitude < float.MaxValue))
        {
            Reset();
            return;
        }
        if (last >= 0 && tick - last > 1) Reset();
        last = tick;
        dt = Mathf.Min(dt, .08f);
        side = Mathf.Clamp(side, -1, 1);
        reach = Mathf.Clamp01(reach);
        engagement = Mathf.Max(Mathf.Clamp01(engagement), reach);
        if (dt > 0)
            weight = Mathf.SmoothDamp(weight, engagement, ref weightSpeed,
                engagement > weight ? .27f : .36f, 3.5f, dt);
        if (weight < .001f && engagement <= 0)
        {
            Reset();
            return;
        }

        var span = At(f, H.LeftUpperArm) - At(f, H.RightUpperArm);
        var across = Vector3.ProjectOnPlane(span, Vector3.up);
        if (across.sqrMagnitude < .0001f) return;
        float width = across.magnitude;
        across /= width;
        var front = Vector3.Cross(Vector3.up, across);
        float eyeHeight = f.HasBone(H.Head)
            ? At(f, H.Head).y - At(f, H.Chest).y + .14f * width : .8f * width;
        var line = localAttention - Vector3.up * eyeHeight;
        float distance = line.magnitude;
        // No angle wrap when a target passes behind the shoulder. A close
        // target softens the turn as the horizontal bearing becomes ambiguous.
        var interest = line / Mathf.Max(.85f * width, distance);
        interest.z = 1 - Mathf.InverseLerp(1.1f, 3.4f, distance / width);
        if (engagement > 0) attention = Vector3.Lerp(attention, interest, Follow(dt, .13f));
        shoulders = Vector3.Lerp(shoulders, attention, Follow(dt, .24f));
        var demand = new Vector2(Mathf.Max(0, side), Mathf.Max(0, -side)) * reach;
        hands = Vector2.Lerp(hands, demand, Follow(dt, .15f));
        if (weight < .001f) return;

        // Near profile, leave a little more of the far shoulder visible.
        // Preserve the committed gaze layer's main aim by counter-rotating
        // the neck, while the small head response leads the rib cage.
        float open = front.x * Mathf.Abs(front.x);
        float lift = hands.x - hands.y;
        float yaw = weight * (-6.5f * shoulders.x + 5.5f * open) + 2.8f * lift;
        float pitch = weight * (1.1f + 2.7f * shoulders.y - 2.4f * shoulders.z);
        float tilt = 2.4f * weight * shoulders.x + 1.5f * lift;
        f.AddWorldRotation(H.Spine, Vector3.up, yaw * .39f);
        f.AddWorldRotation(H.Chest, Vector3.up, yaw * .61f);
        var rotation = Quaternion.AngleAxis(yaw, Vector3.up);
        across = rotation * across;
        front = rotation * front;
        f.AddWorldRotation(H.Spine, across, pitch * .4f);
        f.AddWorldRotation(H.Chest, across, pitch * .6f);
        f.AddWorldRotation(H.Chest, front, tilt);
        float glance = -4.6f * weight * attention.x - yaw;
        float nod = weight * (4.8f * attention.y - 1.4f * attention.z) - pitch;
        f.AddWorldRotation(H.Neck, Vector3.up, glance * .56f);
        f.AddWorldRotation(H.Head, Vector3.up, glance * .44f);
        f.AddWorldRotation(H.Neck, across, nod * .62f);
        f.AddWorldRotation(H.Head, across, nod * .38f);
        f.AddWorldRotation(H.Head, front, weight * 3.8f * attention.x - tilt);

        if (!triedPrior)
        {
            triedPrior = true;
            prior = HandReachPrior.LoadDefault();
        }
        balance = Mathf.Lerp(balance, Mathf.Clamp(-span.y / (.14f * width), -1, 1), Follow(dt, .25f));
        float bias = Mathf.Clamp(.76f * shoulders.x + .3f * balance + .4f * open, -1, 1);
        Arm(f, true, across, front, bias, hands.x, hands.y);
        Arm(f, false, -across, front, -bias, hands.y, hands.x);
    }

    void Arm(PoseFrame f, bool left, Vector3 outside, Vector3 front, float bias, float active, float other)
    {
        H clavicle = left ? H.LeftShoulder : H.RightShoulder;
        H upper = left ? H.LeftUpperArm : H.RightUpperArm;
        H fore = left ? H.LeftLowerArm : H.RightLowerArm;
        H wrist = left ? H.LeftHand : H.RightHand;
        if (!f.HasBone(fore) || !f.HasBone(wrist)) return;
        float sign = left ? 1 : -1;
        float rise = active * (5.2f + 3.4f * shoulders.y) - 1.9f * other;
        f.AddWorldRotation(clavicle, -front, sign * (rise + 1.6f * weight * bias));
        f.AddWorldRotation(clavicle, Vector3.up, sign * (5.4f * active + weight * shoulders.z * 2.1f));

        // The held-out hand yields before the contact solve. Never steer the
        // other hand to the attention point just because its partner lifts.
        float mix = weight * (1 - Ease(active / .74f));
        if (mix < .001f) return;
        var a = At(f, upper);
        var b = At(f, fore);
        var c = At(f, wrist);
        float upperLength = (b - a).magnitude, lowerLength = (c - b).magnitude;
        float length = upperLength + lowerLength;
        if (length < .04f || Mathf.Min(upperLength, lowerLength) < length * .31f) return;

        // Curvature comes from arm span and actual shoulder asymmetry. Tuck
        // the far wrist closer to the waist, leaving room for the elbow and
        // hanging sleeve. More depth separates the hands in a profile view.
        float fold = Mathf.Clamp01(.38f - .39f * bias + .17f * shoulders.z +
            .13f * shoulders.y + .28f * other);
        float profile = Mathf.Abs(outside.z);
        Vector3 target = a + length * (outside * (.17f - .32f * fold)
            + Vector3.down * (.90f - .35f * fold)
            + front * (.23f + .18f * fold + .075f * profile));

        // Use only the bounded variation of the existing StayStill wrist
        // fit. Its selected mean gain is zero. The live blend supplies the
        // progress, with no recorded trajectory or arbitrary style sampling.
        float travel = Mathf.InverseLerp(.085f, .14f, (target - c).magnitude);
        if (prior != null && mix < .999f && travel > 0)
        {
            var style = new Vector2(.46f * bias, .38f * shoulders.y);
            var curve = prior.Evaluate(c, target, outside, front, mix, style);
            target += travel * Vector3.ClampMagnitude(curve - Vector3.Lerp(c, target, mix), .032f * length);
        }

        var originalUpper = f.GetRotation(upper);
        var originalFore = f.GetRotation(fore);
        var originalWrist = f.GetRotation(wrist);
        var pole = outside * (.54f + .34f * fold) - front * .82f + Vector3.down * .25f;
        if (f.SolveTwoBone(upper, fore, wrist, target, pole, 1) > .001f)
        {
            f.SetRotation(upper, originalUpper);
            f.SetRotation(fore, originalFore);
            f.SetRotation(wrist, originalWrist);
            return;
        }
        // Share the change in elbow plane with the upper arm. Equal and
        // opposite twists about the upper-arm axis leave the wrist in place.
        // Fade out the estimate as the incoming elbow approaches straight.
        var elbow = At(f, fore);
        var axis = (elbow - a).normalized;
        var previous = Vector3.ProjectOnPlane(c - b, (b - a).normalized) / lowerLength;
        var carried = Quaternion.FromToRotation(b - a, axis) * previous;
        var bend = Vector3.ProjectOnPlane(target - elbow, axis).normalized;
        float turn = Roll(carried.normalized, bend, axis) * Ease((previous.magnitude - .12f) / .47f);
        f.AddWorldRotation(upper, axis, turn);
        f.AddWorldRotation(fore, axis, -turn);

        // Transport the current wrist articulation with its forearm.
        f.SetRotation(wrist, originalWrist);
        Orient(f, left, fore, wrist, outside, front, fold);
        f.SetRotation(upper, Quaternion.Slerp(originalUpper, f.GetRotation(upper), mix));
        f.SetRotation(fore, Quaternion.Slerp(originalFore, f.GetRotation(fore), mix));
        f.SetRotation(wrist, Quaternion.Slerp(originalWrist, f.GetRotation(wrist), mix));
        Fingers(f, left, fold, mix);
    }

    // A bounded swivel avoids the +/-180 degree discontinuity when inverted.
    static float Roll(Vector3 current, Vector3 target, Vector3 axis)
    {
        float sine = Vector3.Dot(axis, Vector3.Cross(current, target));
        float cosine = Vector3.Dot(current, target);
        return Mathf.Clamp(Mathf.Atan2(sine, Mathf.Max(.45f, cosine)) * Mathf.Rad2Deg, -44, 44);
    }

    static void Orient(PoseFrame f, bool left, H fore, H wrist, Vector3 outside, Vector3 front, float fold)
    {
        var middle = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
        var index = left ? H.LeftIndexProximal : H.RightIndexProximal;
        var little = left ? H.LeftLittleProximal : H.RightLittleProximal;
        if (!f.HasBone(middle) || !f.HasBone(index) || !f.HasBone(little)) return;
        var palm = At(f, wrist);
        var axis = (palm - At(f, fore)).normalized;
        var normal = Vector3.Cross(At(f, middle) - palm, At(f, index) - At(f, little)) * (left ? -1 : 1);
        var inward = -outside * (.83f - .42f * fold) - front * .68f + Vector3.up * .24f;
        var n = Vector3.ProjectOnPlane(normal, axis).normalized;
        var desired = Vector3.ProjectOnPlane(inward, axis).normalized;
        f.AddWorldRotation(fore, axis, Roll(n, desired, axis));

        var drape = Vector3.down * (.90f - .56f * fold) - outside * (.18f + .47f * fold) + front * .17f;
        var goal = Vector3.RotateTowards(axis, drape.normalized, 24f * Mathf.Deg2Rad, 0);
        var current = At(f, middle) - palm;
        var bend = Vector3.Cross(current, goal);
        if (bend.sqrMagnitude > 1e-10f)
            f.AddWorldRotation(wrist, bend.normalized, Mathf.Min(34, Vector3.Angle(current, goal)));
    }

    internal static void Fingers(PoseFrame f, bool left, float fold, float mix)
    {
        H wrist = left ? H.LeftHand : H.RightHand;
        H index = left ? H.LeftIndexProximal : H.RightIndexProximal;
        H middle = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
        H little = left ? H.LeftLittleProximal : H.RightLittleProximal;
        if (!f.HasBone(middle) || !f.HasBone(index) || !f.HasBone(little)) return;
        var palm = (At(f, middle) - At(f, wrist)).normalized;
        var normal = Vector3.Cross(palm, At(f, index) - At(f, little)).normalized * (left ? -1 : 1);
        if (normal.sqrMagnitude < .5f) return;

        // Measure the curl already supplied by synergy. Correct a bounded
        // residual, with the index looser than the two trailing fingers.
        void Curl(H first, H second, H last, float amount)
        {
            if (!f.HasBone(first) || !f.HasBone(second) || !f.HasBone(last)) return;
            var p = At(f, second);
            var a = (p - At(f, first)).normalized;
            var b = (At(f, last) - p).normalized;
            var hinge = Vector3.Cross(a, normal).normalized;
            if (hinge.sqrMagnitude < .5f) return;
            float baseAngle = Mathf.Asin(Mathf.Clamp(Vector3.Dot(a, normal), -1, 1)) * Mathf.Rad2Deg;
            float bend = Mathf.Atan2(Vector3.Dot(Vector3.Cross(a, b), hinge), Vector3.Dot(a, b)) * Mathf.Rad2Deg;
            float firstDelta = Mathf.Clamp(amount * .72f - baseAngle, -8, 9);
            float secondDelta = Mathf.Clamp(amount - bend, -9, 13);
            f.AddWorldRotation(first, hinge, firstDelta * mix);
            f.AddWorldRotation(second, hinge, secondDelta * mix);
            f.AddWorldRotation(last, hinge, secondDelta * mix * .24f);
        }

        Curl(index, left ? H.LeftIndexIntermediate : H.RightIndexIntermediate,
            left ? H.LeftIndexDistal : H.RightIndexDistal, 9 + 3 * fold);
        Curl(middle, left ? H.LeftMiddleIntermediate : H.RightMiddleIntermediate,
            left ? H.LeftMiddleDistal : H.RightMiddleDistal, 14 + 5 * fold);
        Curl(left ? H.LeftRingProximal : H.RightRingProximal,
            left ? H.LeftRingIntermediate : H.RightRingIntermediate,
            left ? H.LeftRingDistal : H.RightRingDistal, 19 + 7 * fold);
        Curl(little, left ? H.LeftLittleIntermediate : H.RightLittleIntermediate,
            left ? H.LeftLittleDistal : H.RightLittleDistal, 24 + 7 * fold);
    }
}
#endif
