using UnityEngine;

/// <summary>
/// Optional coordination of movement already visible in the committed body.
/// The gains describe local angular speed, not bend signs or a motion to replay.
/// The input directions and usable range come from the current body.
/// </summary>
public struct H45ActingPhase
{
    // cov(x,y)/var(x) in p90-normalised angular speed. Four consecutive
    // partitions agree in sign. scripts/test/mmd_acting_phase.py reproduces
    // these envelope gains. Direct spine -> arm failed that check: derive
    // arm travel from actual shoulder rotation and deceleration instead.
    const float HeadSpine = .64260f, BaseSpine = .76019f, SpineChest = .49573f;
    const float ArmCollar = .64159f, ArmElbow = .58044f, ElbowWrist = .35816f, WristDigits = .44946f;

    public float Waist { get; private set; }
    public float Chest { get; private set; }
    public float Lean { get; private set; }
    public float Roll { get; private set; }
    public float Swing { get; private set; }
    public float Through { get; private set; }
    public bool Geometric { get; private set; }
    public float Approach { get; private set; }
    public float Brake { get; private set; }
    public float BackOpen => back * room;
    public float ArmOpen => forearm * room;
    public bool DrivingOpening { get; private set; }
    float back, forearm, room;

    public static bool ExpressionEnabled(string[] args) => args != null &&
        System.Array.IndexOf(args, "-h45acting") >= 0 &&
        System.Array.IndexOf(args, "-h45phase") >= 0 &&
        System.Array.IndexOf(args, "-h45expression") >= 0;

    Vector2 previousHead, headRate;
    float previousChest, chestRate, lastTurn;
    float fast, slow, effort, previousRange, availability, retained;
    bool sampled, ready, ranged;

    static float Track(float value, float target, float tau, float dt) =>
        Mathf.Lerp(value, target, 1 - Mathf.Exp(-dt / tau));

    static float Ramp(float a, float b, float x) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));

    static float Drive(float rate) =>
        Mathf.Clamp(rate / 120f, -1, 1) * Ramp(8, 35, Mathf.Abs(rate));

    // One observation per completed pose, including the yaw of the actual
    // shoulder line, in the same body frame as the final head measurement.
    public void Observe(Vector2 head, float chestYaw, float dt)
    {
        if (!(dt > 0 && dt <= .12f && head.sqrMagnitude < 1e5f && Mathf.Abs(chestYaw) <= 180))
        {
            this = default;
            return;
        }
        if (sampled)
        {
            headRate = new Vector2(Mathf.DeltaAngle(previousHead.x, head.x), head.y - previousHead.y) / dt;
            chestRate = (Mathf.DeltaAngle(previousChest, chestYaw) + lastTurn) / dt;
        }
        previousHead = head;
        previousChest = chestYaw;
        sampled = ready = true;
    }

    // Positive x is the body's right. With both feet down, unload the
    // side already near its edge. Without contact, never imply support.
    public static float Transfer(float demand, float left, float right, float offset, bool stableGeometry = false)
    {
        if (!(left >= 0 && left <= 1 && right >= 0 && right <= 1 &&
            Mathf.Abs(offset) < 100 && Mathf.Abs(demand) <= 1)) return 0;
        // A stream with unknown contacts can independently supply the
        // stable double-stance geometry used by the existing balance layer.
        // Use less of the free torso arc. Never write a contact or a foot.
        if (left < .5f && right < .5f)
            return stableGeometry && left == 0 && right == 0
                ? .7f * demand * (1 - Ramp(.25f, .95f, Mathf.Sign(demand) * offset)) : 0;
        if (left < .5f || right < .5f)
            return Mathf.Sign(right - left) * Mathf.Abs(demand);
        return demand * (1 - Ramp(.25f, .95f, Mathf.Sign(demand) * offset));
    }

    public void Advance(float dt, float turn, float speed, float distance,
        bool free, bool looking, float leftSupport, float rightSupport, float offset, bool stableGeometry = false)
    {
        if (!(ready && free && dt > 0 && dt <= .12f && speed >= 0 && speed < 10 && Mathf.Abs(turn) < 50))
        {
            this = default;
            return;
        }
        ready = false;
        lastTurn = turn;
        // A brief gap between two arm owners is not a new full-strength
        // gesture. Give up control immediately, build it back gradually.
        availability = Track(availability, 1, .32f, dt);
        // No point, lost visibility, and bearing-only input carry no depth
        // evidence. Do not differentiate either endpoint across such a gap.
        bool depth = looking && distance > .08f && distance < 1e4f;
        float closing = depth && ranged ? Mathf.Clamp(Mathf.Log(previousRange / distance) / dt, -1, 1) : 0;
        if (depth) previousRange = distance;
        ranged = depth;
        Approach = Track(Approach, closing, .15f, dt);

        float pivot = Drive(turn / dt);
        float gaze = Drive(headRate.x);
        float pitch = Drive(headRate.y);
        float slowGait = (1 - Ramp(.17f, .42f, speed)) * Ramp(.26f, .88f, availability);
        // A2 already supplies the naked pivot without a gaze owner.
        float travel = HeadSpine * gaze + (looking ? BaseSpine * pivot : 0);
        travel = Mathf.Clamp(travel, -1, 1) * slowGait;
        Waist = Track(Waist, 4.6f * travel, .095f, dt);
        Chest = Track(Chest, Waist * SpineChest, .055f, dt);
        fast = Track(fast, speed, .04f, dt);
        slow = Track(slow, speed, .21f, dt);
        Brake = Track(Brake, Ramp(.013f, .09f, slow - fast), .075f, dt);
        Lean = Track(Lean, 2.4f * (HeadSpine * pitch + Approach) * slowGait +
            (looking ? 2.5f * Brake : 0), .09f, dt);
        Geometric = stableGeometry && leftSupport == 0 && rightSupport == 0 && Mathf.Abs(offset) < 100;
        float side = Transfer(travel, leftSupport, rightSupport, offset, Geometric);
        Roll = Track(Roll, -3.2f * side, .115f, dt);

        // Coasting stops when the outside drive stops, even if the last
        // shoulder correction is still visible. Never sustain our own loop.
        float drive = Mathf.Max(Mathf.Abs(gaze), Mathf.Abs(pivot));
        effort = Track(effort, Mathf.Clamp01(2.4f * drive), .07f, dt);
        Swing = Track(Swing, 10f * Drive(chestRate) * effort * slowGait, .085f, dt);
        // The outside hand initially trails the shoulder. On braking,
        // return only the part of that same motion no longer being driven.
        // The two filters have no oscillating mode or pose target. The
        // release span is half the observed elbow activity width (7.5/30s).
        retained = Track(retained, Swing, .125f, dt);
        float remaining = Mathf.Clamp(Swing, Mathf.Min(0, retained), Mathf.Max(0, retained));
        // A noisy shoulder sample during a pivot is not a real stop.
        Through = Track(Through, (remaining - retained) * 1.25f, .085f, dt);
    }

    // Use the signed posture already carried by the current affect. Keep
    // the upper back and the relaxed forearms on different time scales.
    // No activity clock: a sustained input settles to one posture.
    public void Express(float dt, float opening, bool travelling, float speed, float passive)
    {
        DrivingOpening = false;
        if (!(availability > 0 && dt > 0 && dt <= .12f &&
            speed >= 0 && speed < .085f && Mathf.Abs(opening) <= 1 && passive > 0 && passive <= 1))
        {
            back = forearm = room = 0;
            return;
        }
        // A step request can precede any foot motion by many frames.
        // Stop recruiting the pose, release it in order, and use the
        // measured travel speed to yield the remaining range to gait.
        // Actual claims still cancel the whole chain in Advance.
        // The locomotion source sometimes settles its root over a few
        // frames without a step. A transient correction must not drop and
        // immediately restore the arms. Use the existing slow travel speed
        // for this blend only. Keep the hard gait and receipt gates live.
        room = 1 - Ramp(.025f, .085f, slow);
        float target = travelling ? 0 : opening * Ramp(.1f, .6f, passive) * Ramp(.26f, .88f, availability);
        back = Track(back, target, travelling ? .075f : .14f, dt);
        forearm = Track(forearm, back, travelling ? .085f : .125f, dt);
        // A fading posture, reversal or step preparation is not evidence
        // of satisfying a new request, even if the shoulders are moving.
        DrivingOpening = speed <= .025f && room == 1 && Mathf.Abs(BackOpen) > .001f &&
            Mathf.Abs(target) >= Mathf.Abs(back) - .0001f && target * back > 0;
    }

    // A hand-off passes only an existing offset to a new pose. An
    // interrupted claim cannot revive its donor when its weight falls.
    public struct Release
    {
        float elapsed, retained;
        public void Begin() { elapsed = 0; retained = 1; }
        public float Step(float dt, float weight)
        {
            if (!(retained > 0 && dt > 0 && dt <= .12f && weight >= 0 && weight < .31f))
            {
                this = default;
                return 0;
            }
            elapsed += dt;
            float remaining = (1 - Ramp(0, .18f, elapsed)) * (1 - Ramp(.02f, .31f, weight));
            retained = Mathf.Min(retained, remaining);
            return retained;
        }
    }

    // Share only unused motion range. Do not displace the neck when
    // looking near a limit or exceed the existing H23 torso envelope.
    public void Reserve(Vector2 trunk, Vector2 head)
    {
        float combined = Waist + Chest;
        if (Mathf.Abs(combined) > .001f)
        {
            float delta = Mathf.Clamp(trunk.x + combined, -30, 30) - trunk.x;
            float neck = head.x - trunk.x;
            delta = Mathf.Clamp(delta, Mathf.Min(0, neck - 34), Mathf.Max(0, neck + 34));
            float scale = Mathf.Clamp01(delta / combined);
            Waist *= scale;
            Chest *= scale;
        }
        float pitch = head.y - trunk.y;
        Lean = Mathf.Clamp(Mathf.Clamp(trunk.y + Lean, -7, 12) - trunk.y,
            Mathf.Min(0, pitch - 24), Mathf.Max(0, pitch + 24));
    }

    public struct Arm
    {
        public float Trail, Collar, Elbow, Wrist, Open, Extend;
    }

    // Use the bend BEFORE this layer on this frame. Applying a steep
    // gate to the previous frame's solved angle creates a two-cycle.
    public static float LimitExtension(float demand, float bend)
    {
        if (!(Mathf.Abs(demand) <= 7 && bend >= 0 && bend <= 180)) return 0;
        return demand > 0 ? Mathf.Min(demand * Ramp(16, 26, bend), Mathf.Max(0, bend - 16)) :
            Mathf.Max(demand * (1 - Ramp(55, 70, bend)), Mathf.Min(0, bend - 70));
    }

    // Coordinates are relative to the shoulder and scaled by arm length.
    // Give the back of a garment more room than the open space in front.
    // Free fingers can yield some existing curl, never bend beyond it.
    public Arm Response(bool left, float hanging, float lift, float forward, float bend,
        float wristSpeed, float existingTrail)
    {
        if (!(hanging > 0 && hanging <= 1 && lift >= 0 && lift <= 1 &&
            Mathf.Abs(forward) <= 1.1f && bend >= 0 && bend <= 180 &&
            wristSpeed >= 0 && wristSpeed < 1e6f && Mathf.Abs(existingTrail) < 20)) return default;
        float available = hanging * (1 - lift) * Ramp(.26f, .88f, availability);
        float coast = Swing + Through + existingTrail * (1 - Ramp(0, 8, Mathf.Abs(Swing) + Mathf.Abs(Through)));
        float angle = (left ? coast : -coast) - 4.5f * Brake - 2.5f * Approach;
        float reach = Mathf.Clamp(angle, -10, 3);
        reach *= reach > 0 ? Ramp(-.2f, -.015f, forward) : 1 - Ramp(.16f, .38f, forward);
        float amplitude = available * Mathf.Clamp01(.1f * Mathf.Abs(reach));
        float curl = amplitude * ArmElbow * (1 - Ramp(50, 80, bend));
        float wrist = ElbowWrist * curl;
        float posture = ArmOpen * available;
        float space = posture > 0 ? Ramp(-.2f, -.01f, forward) : 1 - Ramp(.16f, .38f, forward);
        return new Arm
        {
            Trail = reach * available,
            Collar = ArmCollar * amplitude * 5,
            Elbow = curl * 12,
            Wrist = wrist * 7,
            Extend = Mathf.Clamp(14 * posture, -7, 7) * space,
            Open = Mathf.Clamp01(WristDigits * Mathf.Max(wrist, amplitude * Ramp(4, 48, wristSpeed)) +
                .6f * Mathf.Max(0, posture))
        };
    }
}
