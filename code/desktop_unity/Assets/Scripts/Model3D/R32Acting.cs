#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using UnityEngine;

// A one-frame readback of the existing daily gaze. This layer has no say in
// what to look at, when to turn, or whether a target has been recognised.
public struct R32Acting
{
    int frame;
    long epoch;
    M18Focus focus;
    bool desktop;
    Vector2 anchor;
    float interest, familiar;
    H45Expression expression;

    public Vector2 Eye { get; private set; }
    public Vector2 Head { get; private set; }
    public float Lift { get; private set; }
    public float UpperEase { get; private set; }
    public float MouthEase { get; private set; }

    public static bool Accepts(M18Plan plan) =>
        (plan.Look == M18Focus.Cue || plan.Look == M18Focus.Horizon || plan.Look == M18Focus.Viewer) &&
        plan.X >= 0 && plan.X <= 1 && plan.Y >= 0 && plan.Y <= 1;

    // Keep the same cue radius as M22. Compare against the original point so
    // many small moves cannot carry an old expression across the whole screen.
    public bool Fresh(int nextFrame, long control, M18Plan plan, float dt) =>
        focus != M18Focus.None && Accepts(plan) && nextFrame == frame + 1 && control == epoch &&
        dt > 0 && dt <= .12f && focus == plan.Look && desktop == plan.Desktop &&
        (new Vector2(plan.X, plan.Y) - anchor).sqrMagnitude <= .0025f;

    static Vector2 Bearing(Vector3 ray) => new Vector2(Mathf.Atan2(-ray.x, -ray.z),
        Mathf.Atan2(-ray.y, Mathf.Sqrt(ray.x * ray.x + ray.z * ray.z))) * Mathf.Rad2Deg;

    static float Follow(float dt, float tau) => 1 - Mathf.Exp(-dt / tau);

    // ray and direction are unit vectors in world space. A saturated command
    // during a large turn cannot stand in for the actual optical alignment.
    public void Observe(int sample, long control, M18Plan plan, Vector3 ray, Vector3 direction,
        float closure, float smile, float response, float corner, float dt)
    {
        if (!Accepts(plan) || !(dt > 0 && dt <= .12f && closure >= 0 && closure <= 100 &&
            smile >= 0 && smile <= 1 && response >= 0 && response <= 1 && corner >= 0 && corner <= 100) ||
            !H45Acuity.Valid(ray) || !H45Acuity.Valid(direction))
        {
            this = default;
            return;
        }
        if (focus != M18Focus.None && frame == sample && epoch == control) return;
        if (!Fresh(sample, control, plan, dt))
        {
            this = default;
            anchor = new Vector2(plan.X, plan.Y);
        }
        focus = plan.Look;
        desktop = plan.Desktop;
        frame = sample;
        epoch = control;

        float angle = Vector3.Angle(ray, direction);
        float quality = H37Gaze.Quality(angle);
        bool open = closure < 35;
        Vector2 error = H37Gaze.Difference(Bearing(ray), Bearing(direction));
        // Leave gross orientation to the travel owner. A quick glance only
        // recruits the eyes. A low target never pulls the chin further down.
        float gain = open ? Mathf.InverseLerp(38, 16, angle) : 0;
        Vector2 ocular = H37Gaze.Eyes(Vector2.zero, error * (.55f * gain), dt);
        ocular = Vector2.ClampMagnitude(new Vector2(ocular.x / 11, ocular.y / 7.5f), .17f);
        Eye = Vector2.Lerp(Eye, new Vector2(11 * ocular.x, 7.5f * ocular.y), Follow(dt, .068f));
        Head = plan.FollowWithHead ? Vector2.Lerp(Head, new Vector2(
            Mathf.Clamp(.82f * error.x * gain, -3.5f, 3.5f),
            Mathf.Clamp(.82f * error.y * gain, -4, 0)), Follow(dt, .14f)) : Vector2.zero;

        // The visible brow lift has a fast and a habituating component.
        // A blink interrupts alignment without inventing another encounter.
        if (open)
        {
            interest = Mathf.Lerp(interest, quality, Follow(dt, .08f));
            familiar = Mathf.Lerp(familiar, quality, Follow(dt, .47f));
        }
        Lift = Mathf.Clamp01(.36f * interest + 1.18f * (interest - familiar));
        // Ease only warmth already earned by LifeExpression and actually
        // rendered at the mouth. A live reaction keeps its full amplitude.
        expression.Advance(dt, smile, 1, response, corner, open && angle <= 5);
        UpperEase = Mathf.Max(0, smile - expression.Upper);
        MouthEase = Mathf.Max(0, smile - expression.Mouth);
    }
}
#endif
