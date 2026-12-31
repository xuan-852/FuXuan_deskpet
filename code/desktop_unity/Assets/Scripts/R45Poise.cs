#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// One writer in the poise slot. Keep the R37 weight transfer, feasibility
// checks and ankle targets. A look can borrow an established stance only.
public sealed class R45Poise : IPoseLayer
{
    [FxExport("pose.poise45")]
    static FxUnit Create() => FxPose.Extra("pose.poise45", "poise", () => new R45Poise());

    readonly R37Poise stance;
    readonly System.Action<PoseFrame> alternateArms;

    public R45Poise() : this(new R37Poise { PrecisePlant = true }, null) { }

    // A replacement can borrow the same entry, glance and handoff rules.
    // It receives the accepted lower body with neither legacy sleeve pass.
    internal R45Poise(R37Poise stance, System.Action<PoseFrame> alternateArms)
    {
        this.stance = stance;
        this.alternateArms = alternateArms;
    }
    public int Order => stance.Order;
    int lastTick = -1;
    bool resting, releasing;
    float lead;

    public void ApplyPose(PoseFrame frame) => Step(frame, Time.frameCount, Time.unscaledDeltaTime);

    void Release()
    {
        stance.Clear();
        resting = releasing = false;
        lead = 0;
    }

    internal void Step(PoseFrame f, int tick, float dt)
    {
        if (f == null) { Release(); return; }
        f.PoiseWeight37 = 0;
        if (tick != lastTick + 1) Release();
        lastTick = tick;

        // PoiseGlance45 is independently checked by the host, including both
        // hands, stable stance, control, and absence of a pending turn/walk.
        bool keep = f.PoiseGlance45 && resting;
        if (f.PoiseTick37 != tick || (!f.PoiseFree37 && !keep))
        { Release(); return; }

        // A pending interest owns no joints yet. Unwind both arm corrections
        // with the hip transfer. Never reacquire hands after a hard handoff.
        releasing = f.PoiseRelease45 && f.PoiseFree37 && (resting || releasing);
        // The current study owns both sleeves through the return, even without a reach.
        bool study = tick > 0 && f.Study41.Frame == tick;
        bool hands = !study && (f.PoiseHandsFree37 || keep || releasing);
        bool settle = f.PoiseRest37 || keep;
        stance.Shape(f, dt, settle, hands && alternateArms == null);
        if (!(f.PoiseWeight37 > 0)) { Release(); return; }
        resting = settle;
        if (!hands) { lead = 0; return; }
        if (alternateArms != null) alternateArms(f);
        else SettleArms(f, dt);
    }

    static Vector3 At(PoseFrame f, H bone) => f.WorldMatrix(bone).GetColumn(3);

    void SettleArms(PoseFrame f, float dt)
    {
        if (!f.HasBone(H.LeftLowerArm) || !f.HasBone(H.RightLowerArm) ||
            !f.HasBone(H.LeftHand) || !f.HasBone(H.RightHand)) return;

        var shoulders = At(f, H.LeftUpperArm) - At(f, H.RightUpperArm);
        var horizontal = Vector3.ProjectOnPlane(shoulders, Vector3.up);
        float width = horizontal.magnitude;
        if (!(width > .01f)) return;
        var across = horizontal / width;
        var front = Vector3.Cross(Vector3.up, across);

        // In front view let the free side soften. In profile the same bend
        // can eclipse the opposite wrist. Use the fixed camera's horizontal
        // projection to favour the arm whose forward arc opens the gap.
        var left = At(f, H.LeftFoot);
        var right = At(f, H.RightFoot);
        float span = Mathf.Max(.3f * width, Mathf.Abs(Vector3.Dot(left - right, across)));
        float offset = Vector3.Dot(At(f, H.Hips) - (left + right) * .5f, across);
        float load = Mathf.Clamp(4f * offset / span, -1f, 1f);
        var wrists = At(f, H.LeftHand) - At(f, H.RightHand);
        float crowd = 1f - Mathf.InverseLerp(.25f, 1.12f, Mathf.Abs(wrists.x) / width);
        float view = front.x * Mathf.Clamp(across.x * 5f, -1f, 1f);
        float target = Mathf.Lerp(-load, view, crowd * Mathf.Abs(view));
        lead = Mathf.Lerp(lead, target, 1f - Mathf.Exp(-dt / .24f));

        Drape(f, true, across, front, lead);
        Drape(f, false, -across, front, -lead);
    }

    static void Drape(PoseFrame f, bool left, Vector3 outside, Vector3 forward, float bend)
    {
        H arm = left ? H.LeftUpperArm : H.RightUpperArm;
        H forearm = left ? H.LeftLowerArm : H.RightLowerArm;
        H wrist = left ? H.LeftHand : H.RightHand;
        H middle = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
        var a = At(f, arm);
        var b = At(f, forearm);
        var c = At(f, wrist);
        float length = (a - b).magnitude + (b - c).magnitude;
        if (!(length > .025f)) return;

        // Refine already low sleeves, never collect the hands at the waist.
        // Only rotate towards the observed segment direction by a bounded
        // amount. The source keeps its roll, finger pose and elbow polarity.
        float hanging = Mathf.InverseLerp(.70f, .87f, (a.y - c.y) / length);
        float mix = f.PoiseWeight37 * Mathf.SmoothStep(0f, 1f, hanging);
        if (!(mix > 0)) return;
        void Ease(H joint, H tip, Vector3 toward, float limit)
        {
            var segment = At(f, tip) - At(f, joint);
            var axis = Vector3.Cross(segment, toward);
            if (axis.sqrMagnitude < 1e-10f) return;
            f.AddWorldRotation(joint, axis.normalized, mix * Mathf.Min(limit, Vector3.Angle(segment, toward)));
        }
        Ease(arm, forearm, Vector3.down + outside * (.23f - .033f * bend) +
            forward * (.035f + .055f * bend), 6f);
        Ease(forearm, wrist, Vector3.down + forward * (.49f + .36f * bend) -
            outside * (.08f + .14f * bend), 17f);
        if (f.HasBone(middle))
            Ease(wrist, middle, Vector3.down + forward * .15f - outside * .07f, 12f);
    }
}
#endif
