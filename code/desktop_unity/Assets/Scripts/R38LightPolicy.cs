#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using UnityEngine;

// One call per M18 observation. All sensed positions share the fixed scene
// anchor, including the wrists. Only motor goals use the moving chest frame.
internal sealed class R38LightPolicy
{
    const float Dt = .25f;

    struct Track
    {
        public int Id;
        public bool Seen, Tried;
        public Vector3 Position, Velocity, TriedAt;
        public Vector2 Screen;
        public float Score;
    }

    Track first, second;
    M18Plan arm;
    Vector3 waypoint;
    float interest, effort, bestGap, stalled;
    public int TargetId { get; private set; } = -1;

    public void Reset()
    {
        first = second = default;
        TargetId = -1;
        Release();
    }

    void Release()
    {
        arm = default;
        interest = effort = stalled = 0;
    }

    Track Observe(Flight38.Light light, Vector2 screen, Vector3 chest)
    {
        var p = light.Position;
        Vector3 delta = p - chest;
        if (light.Id < 0 || !(screen.x >= 0 && screen.x <= 1 && screen.y >= 0 && screen.y <= 1 &&
            delta.sqrMagnitude < 9 && delta.z > 0)) return default;

        // Differentiate in the scene, before compensating for the actor's
        // motion. Slot order conveys neither identity nor priority.
        Track t = first.Seen && first.Id == light.Id ? first :
            second.Seen && second.Id == light.Id ? second : default;
        t.Velocity = t.Seen ? (p - t.Position) / Dt : Vector3.zero;
        t.Seen = true;
        t.Id = light.Id;
        t.Screen = screen;
        t.Position = p;
        if ((p - t.TriedAt).sqrMagnitude > .28f * .28f) t.Tried = false;
        t.Score = -delta.magnitude + .13f * Mathf.Clamp01(t.Velocity.magnitude / .36f);
        if (t.Id == TargetId) t.Score += arm.Side == 0 ? .14f : .25f;
        return t;
    }

    public FxRuntime.PlanDraft Decide(FxRuntime.PlanFrame f, FxRuntime.PlanDraft draft, int count,
        Flight38.Light a, Flight38.Light b, Vector2 screenA, Vector2 screenB,
        Vector3 chest, Vector3 left, Vector3 right)
    {
        var s = f.Observation;
        if (count < 1 || count > 2 || !f.Available || !s.Free || s.Revoked || s.Cancel ||
            s.Away || s.Sense.Flow || s.Sense.Call || s.Activity == CompanionActivity.EngageUser ||
            draft.Plan.Carrying || draft.Plan.Brace > 0 || !(Mathf.Abs(f.Yaw) <= 180))
        {
            Reset();
            return draft;
        }

        Track t = Observe(a, screenA, chest);
        Track other = count == 2 ? Observe(b, screenB, chest) : default;
        if (!t.Seen && !other.Seen || t.Seen && other.Seen && t.Id == other.Id)
        {
            Reset();
            return draft;
        }
        if (!t.Seen || other.Seen && (other.Score > t.Score || other.Score == t.Score && other.Id < t.Id))
            (t, other) = (other, t);

        bool following = TargetId == t.Id;
        if (!following) Release();
        TargetId = t.Id;
        var d = new FxRuntime.PlanDraft();
        if (following && s.Stable && f.Stable && !s.Walking && s.Speed < .14f)
            ConsiderBody(f, ref t, chest, left, right, ref d);
        else Release();
        first = t;
        second = other;

        // Horizon avoids attributing a gaze receipt to the cursor or a prop.
        // M18Goal only admits Cue, Hand or Object as a wrist destination.
        d.Plan = arm;
        d.Plan.Look = M18Focus.Horizon;
        d.Plan.Focus = arm.Side == 0 ? M18Focus.Horizon : M18Focus.Cue;
        d.Plan.X = t.Screen.x;
        d.Plan.Y = t.Screen.y;
        d.Plan.FollowWithHead = following;
        d.Plan.HoldTravel = true;
        d.Plan.Motive = "light38";
        d.Plan.Result = "none";
        return d;
    }

    void ConsiderBody(FxRuntime.PlanFrame f, ref Track t, Vector3 chest, Vector3 left, Vector3 right,
        ref FxRuntime.PlanDraft d)
    {
        var s = f.Observation;
        Vector3 delta = t.Position - chest;
        float speed = t.Velocity.magnitude;
        float bearing = Mathf.Atan2(-delta.x, delta.z) * Mathf.Rad2Deg;
        float heading = Mathf.Clamp(.68f * bearing, -62, 62);
        // Leave a residual for the head. A passing flash can earn a look
        // without repeatedly changing the stance or launching a wrist goal.
        if (arm.Side == 0 && Mathf.Abs(Mathf.DeltaAngle(f.Yaw, heading)) > 26)
        {
            if (speed < .52f) d.RoomFacing = heading;
            interest = 0;
            return;
        }

        float lead = Mathf.Clamp(s.GoalLeadSeconds + (arm.Side == 0 ? .38f : .13f), .32f, .83f);
        var toBody = Quaternion.Euler(0, f.Yaw, 0);
        Vector3 local = toBody * delta;
        Vector3 aim = local + toBody * Vector3.ClampMagnitude(t.Velocity * lead, .16f);
        if (speed > (arm.Side == 0 ? .40f : .55f) || !InReach(local) || !InReach(aim))
        {
            Release();
            return;
        }

        int side = arm.Side;
        if (side == 0)
        {
            if (t.Tried || s.GoalPending) { interest = 0; return; }
            // Select once per attempt. A crossing must end the old effort
            // before the opposite arm can be considered.
            float l = Cost(left, chest, t.Position, aim.x, s.LeftProgress, f.Input.SupportSide == 1);
            float r = Cost(right, chest, t.Position, -aim.x, s.RightProgress, f.Input.SupportSide == -1);
            if (Mathf.Min(l, r) >= 1) { interest = 0; return; }
            float value = .83f + .41f * s.Drives.Curiosity - .42f * s.Drives.RestDrive - .78f * speed;
            interest += Dt * Mathf.Clamp01(value);
            if (interest < .43f) return;
            side = l <= r ? 1 : -1;
            bestGap = float.PositiveInfinity;
            t.Tried = true;
            t.TriedAt = t.Position;
        }

        Vector3 hand = side > 0 ? left : right;
        float gap = Vector3.Distance(t.Position, hand);
        // A near wrist is a reason to stop spending effort. It cannot
        // establish a touch. Neither a stalled worker nor a stationary
        // light can indefinitely renew the attempt.
        stalled = gap < bestGap - .014f ? 0 : stalled + Dt;
        if (stalled == 0) bestGap = gap;
        effort += Dt * (1 + .48f * Mathf.Clamp01(s.Drives.RestDrive) + speed);
        if (!(gap > .095f && gap < 1.25f) || aim.x * side < -.065f || f.Input.SupportSide == side ||
            stalled >= 1.5f || effort >= 3.5f || gap > bestGap + .14f)
        {
            t.TriedAt = t.Position;
            Release();
            return;
        }

        // Don't discard an unpublished M17 continuation to chase small drift.
        if (arm.Side != 0 && (s.GoalPending || (aim - waypoint).sqrMagnitude < .065f * .065f)) return;
        waypoint = aim;
        float low = Mathf.Clamp01(-aim.y / .18f);
        float far = Mathf.Clamp01((aim.z - .13f + .22f * Mathf.Abs(aim.x)) / .27f);
        arm = new M18Plan {
            Side = side, Reach = Mathf.Clamp(.73f + .20f * far + .31f * aim.y, .6f, .96f),
            Lift = Mathf.Clamp(.23f + 3.1f * aim.y, -.49f, .74f),
            Spread = Mathf.Clamp((side * aim.x - .15f) * 5.5f, -.72f, .90f),
            Depth = Mathf.Clamp((aim.z - .18f) * 5.5f, -.68f, .94f),
            Bend = low * (.51f + .27f * far), Incline = .12f + .42f * low + .34f * far
        };
    }

    static bool InReach(Vector3 p) => p.z > .07f && p.z < .47f && Mathf.Abs(p.x) < .43f &&
        p.y > -.28f && p.y < .21f && p.sqrMagnitude < .56f * .56f;

    static float Cost(Vector3 wrist, Vector3 chest, Vector3 point, float lateral, float raised, bool occupied)
    {
        float span = (wrist - chest).sqrMagnitude;
        if (occupied || !(span > .005f && span < 1 && raised >= 0 && raised < .45f && lateral >= -.05f))
            return float.PositiveInfinity;
        return Vector3.Distance(wrist, point) + Mathf.Max(0, -lateral);
    }
}
#endif
