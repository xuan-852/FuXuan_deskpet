#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// One instance per avatar. Work in joint-local space so a turn or a change
// in desktop placement carries both arms without leaving a hand in world space.
public sealed class R51ArmSolver : FxBody51.IArmContinuity
{
    readonly Arm left = new Arm(true);
    readonly Arm right = new Arm(false);
    float pendingDt;
    bool awaitingCommit;

    public bool Following { get; private set; }

    public void Reset()
    {
        left.Clear();
        right.Clear();
        Following = awaitingCommit = false;
        pendingDt = 0;
    }

    public void Apply(PoseFrame frame, float dt)
        => ApplyBounded(frame, dt, dt);

    internal void ApplyBounded(PoseFrame frame, float elapsed, float dt)
    {
        // Never continue from an unacknowledged proposal or a stale velocity.
        if (frame == null || awaitingCommit || !(dt > 0 && dt <= .1f))
        {
            Reset();
            return;
        }
        pendingDt = elapsed;
        awaitingCommit = true;
        bool a = left.Apply(frame, dt, frame.LeftHandSupport.Weight);
        bool b = right.Apply(frame, dt, frame.RightHandSupport.Weight);
        Following = a || b;
    }

    // The host may also supply a single initial committed pose without Apply.
    public void Observe(PoseFrame frame)
    {
        if (frame == null) { Reset(); return; }
        if (!awaitingCommit) Reset();
        left.Observe(frame, pendingDt);
        right.Observe(frame, pendingDt);
        awaitingCommit = false;
    }

    struct Joint
    {
        Quaternion previous;
        Vector3 velocity, requested;
        bool valid;

        // Shortest rotation vector, degrees about parent-local axes. Unlike
        // acos(dot), this retains small increments at high render rates.
        Vector3 Delta(Quaternion target)
        {
            Quaternion q = target * Quaternion.Inverse(previous);
            var v = new Vector3(q.x, q.y, q.z);
            float s = v.magnitude;
            if (s < 1e-7f) return Vector3.zero;
            float angle = 2f * Mathf.Rad2Deg * Mathf.Atan2(s, Mathf.Abs(q.w));
            return v * (q.w < 0 ? -angle / s : angle / s);
        }

        public bool Observe(PoseFrame f, H bone, float dt)
        {
            Quaternion q = f.GetRotation(bone);
            float norm = Quaternion.Dot(q, q);
            if (!f.HasBone(bone) || !(norm > .99f && norm < 1.01f))
            {
                this = default;
                return false;
            }
            velocity = valid && dt > 0 ? Delta(q) / dt : Vector3.zero;
            previous = q;
            valid = true;
            return true;
        }

        public float Measure(PoseFrame f, H bone, ref Motion motion)
        {
            if (!valid || !f.HasBone(bone)) return 0;
            Quaternion q = f.GetRotation(bone);
            float norm = Quaternion.Dot(q, q);
            if (!(norm > .99f && norm < 1.01f)) { this = default; return 0; }
            requested = Delta(q);
            motion.along += Vector3.Dot(velocity, requested);
            motion.square += requested.sqrMagnitude;
            return requested.magnitude;
        }

        public void Blend(PoseFrame f, H bone, float t)
        {
            if (!valid || !f.HasBone(bone)) return;
            // Unity's near-angle Slerp can fall back to normalized lerp,
            // which overshoots the angular budget for t > .5.
            float angle = requested.magnitude;
            if (angle > 0)
                f.SetRotation(bone, (Quaternion.AngleAxis(angle * t, requested / angle) * previous).normalized);
        }
    }

    struct Motion
    {
        public float along, square;

        // distance is time at cruising speed. Use only the component of
        // observed angular velocity aligned with this frame's new request.
        // A withdrawn goal leaves no queued poses and no residual destination.
        public float Fraction(float distance, float dt, float priorDt, bool following, float rate)
        {
            // Fixed-step samples can arrive in bursts at high display rates.
            if (!following && distance <= Mathf.Max(dt, .020f) * rate) return 1;
            if (distance <= .3f * dt * rate || !(square > 0)) return 1;
            float speed = Mathf.Clamp(along * distance / square, 0, rate);
            float accel = 13f * rate * rate;
            float next = Mathf.Min(rate, speed + accel * .5f * (priorDt + dt));
            float braking = Mathf.Sqrt(2f * accel * distance);
            return Mathf.Min(1, Mathf.Min(next, braking) * dt / distance);
        }
    }

    sealed class Arm
    {
        readonly H upper, fore, hand, first;
        Joint shoulder, elbow, wrist;
        readonly Joint[] digits = new Joint[15];
        bool ready, moving, curling;
        float foreShare, priorDt;

        public Arm(bool left)
        {
            upper = left ? H.LeftUpperArm : H.RightUpperArm;
            fore = left ? H.LeftLowerArm : H.RightLowerArm;
            hand = left ? H.LeftHand : H.RightHand;
            first = left ? H.LeftThumbProximal : H.RightThumbProximal;
        }

        public void Clear()
        {
            if (ready)
            {
                shoulder = elbow = wrist = default;
                System.Array.Clear(digits, 0, digits.Length);
            }
            ready = moving = curling = false;
            priorDt = 0;
        }

        public void Observe(PoseFrame f, float dt)
        {
            if (!ready)
            {
                if (!f.HasBone(upper) || !f.HasBone(fore) || !f.HasBone(hand)) return;
                Vector3 a = f.WorldMatrix(upper).GetColumn(3);
                Vector3 b = f.WorldMatrix(fore).GetColumn(3);
                Vector3 c = f.WorldMatrix(hand).GetColumn(3);
                float u = Vector3.Distance(a, b), l = Vector3.Distance(b, c);
                if (!(u > 1e-5f && l > 1e-5f && u + l < float.PositiveInfinity)) return;
                foreShare = l / (u + l);
                ready = true;
            }
            if (!shoulder.Observe(f, upper, dt) || !elbow.Observe(f, fore, dt) ||
                !wrist.Observe(f, hand, dt)) { Clear(); return; }
            for (int i = 0; i < digits.Length; ++i) digits[i].Observe(f, first + i, dt);
            priorDt = dt;
        }

        public bool Apply(PoseFrame f, float dt, float support)
        {
            if (!ready) return false;
            if (!f.HasBone(upper) || !f.HasBone(fore) || !f.HasBone(hand)) { Clear(); return false; }
            float rate = support > 0 ? 1f + .55f * Mathf.Clamp01(support) : 1f;
            Motion chain = default;
            float a = shoulder.Measure(f, upper, ref chain);
            float b = elbow.Measure(f, fore, ref chain);
            float c = wrist.Measure(f, hand, ref chain);
            // Arc-length bound at the wrist, divided by actual reach. The
            // elbow rotates only the forearm. Use one fraction for the whole
            // chain so the hand does not arrive before its supporting elbow.
            float travel = (a + foreShare * b) / 400f;
            float duration = Mathf.Max(Mathf.Max(a / 350f, b / 460f), Mathf.Max(c / 540f, travel));
            float t = chain.Fraction(duration, dt, priorDt, moving, rate);
            moving = t < 1;
            if (moving)
            {
                shoulder.Blend(f, upper, t);
                elbow.Blend(f, fore, t);
                wrist.Blend(f, hand, t);
            }

            // A change of grip cannot stall the reach. Absent finger bones
            // are valid on a partial rig and acquire history independently.
            Motion grip = default;
            float angle = 0;
            for (int i = 0; i < digits.Length; ++i)
                angle = Mathf.Max(angle, digits[i].Measure(f, first + i, ref grip));
            float curl = grip.Fraction(angle / 680f, dt, priorDt, curling, rate);
            curling = curl < 1;
            if (curling)
                for (int i = 0; i < digits.Length; ++i) digits[i].Blend(f, first + i, curl);
            return moving || curling;
        }
    }
}
#endif
