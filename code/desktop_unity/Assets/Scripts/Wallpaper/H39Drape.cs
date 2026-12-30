using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// An arm can drift through cloth even when the garment's spring solver
// correctly yields to it. Bound the side of a low, free arm before commit.
// No pose clock or stimulus identity is used by this layer.
public static class H39DrapeMath
{
    public static bool Experiment(string[] args) => args != null &&
        (Array.IndexOf(args, "-h43a") >= 0 || Array.IndexOf(args, "-h43b") >= 0 ||
         Array.IndexOf(args, "-h43c") >= 0);

    public static bool Claimed(bool left, bool active, int side, float pair) =>
        active && (pair >= .02f || (left ? side > 0 : side < 0));

    // Project along the hip's lateral axis. Point-only tests leave holes
    // halfway down longer cloth bones, particularly at the hem.
    public static float Panel(Vector3 probe, Vector3 a, Vector3 b, float radius, float side)
    {
        Vector3 rod = b - a;
        float span = rod.y * rod.y + rod.z * rod.z;
        float u = span < 1e-10f ? (rod.x * side > 0 ? 1 : 0) :
            Mathf.Clamp01(((probe.y - a.y) * rod.y + (probe.z - a.z) * rod.z) / span);
        return Clearance(probe, a + u * rod, radius, side);
    }

    // Coordinates are relative to the hips. A column centred on a skirt
    // sample provides one-sided clearance: once a wrist passes the outer
    // seam, a nearest-point repulsion alone would push it further inside.
    public static float Clearance(Vector3 probe, Vector3 panel, float radius, float side)
    {
        if (!(radius > 0 && side * panel.x > 0 && side * probe.x > 0)) return 0;
        float surface = (panel.x - probe.x) * side + radius;
        if (surface <= 0) return 0;
        float dy = probe.y - panel.y, dz = probe.z - panel.z;
        float d2 = (dy * dy + dz * dz) / (radius * radius);
        if (d2 >= 2.25f) return 0;
        float edge = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(2.25f, .7f, d2));
        // A hand deliberately crossing the centreline must not switch sides.
        return surface * edge * Mathf.SmoothStep(0, 1, side * probe.x / (2 * radius));
    }

    public static float Roll(float clearance, float drop, float length)
    {
        if (!(length > .001f && drop > .32f * length && clearance > 0)) return 0;
        float below = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.32f, .67f, drop / length));
        // Some base poses place the fingertips a third of the hanging arm
        // span inside the skirt. Use the measured side gap, not a fixed flare.
        return below * Mathf.Min(22, Mathf.Atan2(clearance, drop) * Mathf.Rad2Deg);
    }

    const float MaxCorrectionRate = 148;

    public static float Follow(float previous, float demand, bool hard, float dt, bool busy = false)
    {
        // A pending command is not a wrist position. Only a support or an
        // actual arrival takes absolute priority. Let the rest follow the
        // moving seam until the hand clears it, including on the return.
        if (hard || !(dt > 0 && dt <= .12f)) return 0;
        float rate = busy ? 48 : demand > previous ? 26 : 13;
        float gain = 1 - Mathf.Exp(-dt * rate);
        return Mathf.MoveTowards(previous, Mathf.Lerp(previous, demand, gain), (busy ? MaxCorrectionRate : 110) * dt);
    }

    // The initial roll is estimated from one tangent. On a segmented garment
    // it can clear that seam and run into the next one. Spend only the unused
    // angular budget of this frame on the measured residual, never on a
    // supported hand. No unbounded loop or extra writer on the skeleton.
    public static float Remaining(float previous, float applied, float residual, float dt, bool constrained)
    {
        if (constrained || !(dt > 0 && dt <= .12f) || residual <= .04f) return 0;
        float available = Mathf.Min(26 - applied, MaxCorrectionRate * dt - Mathf.Abs(applied - previous));
        return Mathf.Clamp(residual - .04f, 0, Mathf.Max(0, available));
    }

    public static float ClearanceWeight(float distance, float length)
    {
        if (!(length > .001f)) return 0;
        return Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.32f * length, .97f * length, distance));
    }
}

internal sealed class H39Drape : IPoseLayer, IDisposable
{
    public int Order => 219; // after H36Offer and H35Reach, before commit

    // Both poses use a hip-relative frame. The original seam remains a
    // soft bound if M19 has already bent a panel inward under a resting hand.
    internal struct Seam
    {
        internal Transform Root;
        internal Vector3 LocalRod;
        internal Vector3 A, B, RestA, RestB;
        internal void Sample(Quaternion inv, Vector3 origin)
        {
            if (!Root) { A = RestA; B = RestB; return; }
            A = inv * (Root.position - origin);
            B = A + inv * Root.TransformDirection(LocalRod);
        }
        internal float Need(Vector3 point, float pad, float side)
        {
            float gap = 1.5f * pad;
            if ((point.y > Mathf.Max(A.y, B.y) + gap || point.y < Mathf.Min(A.y, B.y) - gap) &&
                (point.y > Mathf.Max(RestA.y, RestB.y) + gap || point.y < Mathf.Min(RestA.y, RestB.y) - gap)) return 0;
            float live = H39DrapeMath.Panel(point, A, B, pad, side);
            float rest = H39DrapeMath.Panel(point, RestA, RestB, pad, side);
            return Mathf.Max(live, rest - .22f * pad);
        }
    }

    sealed class Hand
    {
        internal bool Busy, Hard;
        internal float Roll, Before;
        readonly H[] bones;
        readonly Transform[] visible;
        readonly float side;

        internal Hand(Animator rig, bool left)
        {
            side = left ? -1 : 1;
            bones = left ? new[] { H.LeftUpperArm, H.LeftLowerArm, H.LeftHand, H.LeftMiddleProximal,
                H.LeftMiddleDistal, H.LeftIndexDistal, H.LeftLittleDistal, H.LeftThumbDistal, H.LeftRingDistal } :
                new[] { H.RightUpperArm, H.RightLowerArm, H.RightHand, H.RightMiddleProximal,
                H.RightMiddleDistal, H.RightIndexDistal, H.RightLittleDistal, H.RightThumbDistal, H.RightRingDistal };
            visible = Array.ConvertAll(bones, id => rig.GetBoneTransform(id));
        }

        internal bool Valid => visible[0] && visible[1] && visible[2];

        // f == null reads the committed bones, including the post-commit
        // garment simulation. This is a seam proxy, never a mesh contact.
        internal float Measure(PoseFrame f, Quaternion inv, Vector3 origin, Seam[] seams, out float roll,
            Vector3? spatialGoal = null)
        {
            roll = 0;
            Vector3 Local(int i)
            {
                Vector3 p = f == null ? visible[i].position : (Vector3)f.WorldMatrix(bones[i]).GetColumn(3);
                return inv * (p - origin);
            }
            Vector3 shoulder = Local(0), elbow = Local(1), wrist = Local(2);
            float length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            if (!(length > .001f)) return 0;
            Vector3 palm = visible[3] ? Local(3) : wrist + .14f * (wrist - elbow).normalized * length;
            float width = Mathf.Clamp(Vector3.Distance(wrist, palm), length * .10f, length * .24f);
            float depth = 0, angle = 0;
            void Probe(Vector3 p, float radius)
            {
                if (side * p.x <= 0) return;
                float need = 0;
                for (int i = 0; i < seams.Length; ++i)
                    need = Mathf.Max(need, seams[i].Need(p, radius, side));
                depth = Mathf.Max(depth, need);
                // Reserve a small margin so a relaxed hand doesn't remain
                // exactly tangent and jitter as the silk ripples.
                if (need > 0)
                    angle = Mathf.Max(angle, H39DrapeMath.Roll(need * 1.10f, shoulder.y - p.y, length));
            }
            Probe(wrist, .53f * width);
            Probe((wrist + palm) * .5f, .55f * width);
            Probe(palm, .57f * width);
            for (int i = 4; i < bones.Length; ++i)
            {
                if (!visible[i]) continue;
                Vector3 tip = Local(i);
                Probe(tip + .21f * (tip - palm), .35f * width);
            }
            if (f != null && spatialGoal.HasValue)
            {
                Vector3 goal = inv * (spatialGoal.Value - origin);
                Vector3 patch = Vector3.Lerp(wrist, palm, .72f);
                float weight = H39DrapeMath.ClearanceWeight((patch - goal).magnitude, length);
                Hard |= weight <= 0;
                angle *= weight;
            }
            roll = angle;
            return depth;
        }

        internal void Apply(PoseFrame pose, Quaternion orientation, Vector3 origin, Seam[] seams, bool enabled,
            float dt, bool supported, Vector3? spatialGoal, bool refine)
        {
            Hard = supported;
            Busy |= supported;
            Before = Measure(pose, Quaternion.Inverse(orientation), origin, seams, out float demand, spatialGoal);
            float previous = Roll;
            Roll = H39DrapeMath.Follow(previous, demand, Hard || !enabled, dt, Busy);
            if (Roll < .005f) Roll = 0;
            Vector3 axis = orientation * Vector3.forward;
            pose.AddWorldRotation(bones[0], axis, side * Roll);
            if (!enabled || !refine || Hard || Roll <= 0 || !(demand > 0)) return;
            Measure(pose, Quaternion.Inverse(orientation), origin, seams, out float rest, spatialGoal);
            float add = H39DrapeMath.Remaining(previous, Roll, rest, dt, Hard);
            if (add < .005f) return;
            pose.AddWorldRotation(bones[0], axis, side * add);
            Roll += add;
        }
    }

    readonly BodyPoseCommit body;
    readonly Transform hip;
    readonly Seam[] seams;
    readonly Quaternion axes;
    readonly bool enabled;
    internal bool Refine { get; set; }
    readonly Hand left, right;
    Vector3? leftGoal, rightGoal;
    float dt;
    int stamp = -1, applied = -1;

    internal H39Drape(BodyPoseCommit owner, Transform hips, Seam[] panels, Quaternion basis, bool correct)
    {
        body = owner;
        hip = hips;
        seams = panels;
        enabled = correct;
        axes = Quaternion.Inverse(hip.rotation) * basis;
        left = new Hand(owner.Rig, true);
        right = new Hand(owner.Rig, false);
        SampleCloth();
        for (int i = 0; i < seams.Length; ++i)
        {
            seams[i].RestA = seams[i].A;
            seams[i].RestB = seams[i].B;
        }
        body.RegisterLayer(this);
    }

    void SampleCloth()
    {
        Quaternion inv = Quaternion.Inverse(hip.rotation * axes);
        Vector3 origin = hip.position;
        for (int i = 0; i < seams.Length; ++i) seams[i].Sample(inv, origin);
    }

    internal void Read(bool leftClaim, bool rightClaim, float seconds, Vector3? leftTarget, Vector3? rightTarget)
    {
        stamp = Time.frameCount;
        left.Busy = leftClaim;
        right.Busy = rightClaim;
        leftGoal = leftClaim ? leftTarget : null;
        rightGoal = rightClaim ? rightTarget : null;
        dt = seconds;
    }

    public void ApplyPose(PoseFrame f)
    {
        if (stamp != Time.frameCount || !(dt > 0 && dt <= .12f) || !hip || !f.HasBone(H.Hips) ||
            !left.Valid || !right.Valid) return;
        if (applied != stamp - 1) left.Roll = right.Roll = 0;
        applied = stamp;
        SampleCloth();
        Vector3 origin = f.WorldMatrix(H.Hips).GetColumn(3);
        Quaternion frame = f.WorldRotation(H.Hips) * axes;
        left.Apply(f, frame, origin, seams, enabled, dt, f.LeftHandSupport.Weight > 0, leftGoal, Refine);
        right.Apply(f, frame, origin, seams, enabled, dt, f.RightHandSupport.Weight > 0, rightGoal, Refine);
    }

    internal const string Fields = ",drape39,busyL39,busyR39,rollL39,rollR39,beforeL39,beforeR39,afterL39,afterR39" +
        ",hardL39,hardR39,blendL39,blendR39";
    internal const string Missing = ",-1,-1,-1,0,0,-1,-1,-1,-1,-1,-1,-1,-1";
    internal string Trace()
    {
        if (applied != Time.frameCount || !hip) return Missing;
        SampleCloth();
        Quaternion inv = Quaternion.Inverse(hip.rotation * axes);
        float l = left.Measure(null, inv, hip.position, seams, out _);
        float r = right.Measure(null, inv, hip.position, seams, out _);
        return FormattableString.Invariant($",{(enabled ? 1 : 0)},{(left.Busy ? 1 : 0)},{(right.Busy ? 1 : 0)},{left.Roll:F4},{right.Roll:F4},{left.Before:F6},{right.Before:F6},{l:F6},{r:F6}") +
            $",{(left.Hard ? 1 : 0)},{(right.Hard ? 1 : 0)},{(left.Busy && left.Roll > 0 ? 1 : 0)},{(right.Busy && right.Roll > 0 ? 1 : 0)}";
    }
    public void Dispose() => body.UnregisterLayer(this);
}

public partial class FuXuanSpringBone
{
    internal H39Drape FitDrapeClearance(BodyPoseCommit commit, bool enabled)
    {
        if (!HasOfficialPhysicsSpec || _skirtSegments.Count == 0 || !commit || !commit.Rig) return null;
        Transform hip = commit.Rig.GetBoneTransform(H.Hips);
        Transform chest = commit.Rig.GetBoneTransform(H.Chest) ?? commit.Rig.GetBoneTransform(H.Spine);
        Transform left = commit.Rig.GetBoneTransform(H.LeftUpperLeg);
        Transform right = commit.Rig.GetBoneTransform(H.RightUpperLeg);
        if (!hip || !chest || !left || !right) return null;
        Vector3 up = chest.position - hip.position;
        Vector3 front = Vector3.Cross(right.position - left.position, up);
        if (front.sqrMagnitude < 1e-10f) return null;
        var panels = new System.Collections.Generic.List<H39Drape.Seam>(_skirtSegments.Count);
        foreach (var n in _nodes)
        {
            if (!n.Bone || (n.Category != "skirt" && n.Category != "ornament")) continue;
            if (n.Category == "ornament" && Vector3.Dot(n.Bone.position - hip.position, up) > .5f * up.sqrMagnitude) continue;
            panels.Add(new H39Drape.Seam { Root = n.Bone, LocalRod = n.LocalAimAxis * n.SegmentLength });
        }
        if (panels.Count == 0) return null;
        return new H39Drape(commit, hip, panels.ToArray(), Quaternion.LookRotation(front, up), enabled);
    }
}
