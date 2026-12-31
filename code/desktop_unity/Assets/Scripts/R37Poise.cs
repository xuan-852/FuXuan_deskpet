#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// One instance per avatar. Read only the current body frame and the host's
// same-frame permission. Keep the motor's two ankle poses, including yaw.
// Gaze, hands, sleeve clearance, R32 landing and foot support still run later.
public sealed class R37Poise : IPoseLayer
{
    [FxExport("pose.poise37")]
    static FxUnit Create() => FxPose.Extra("pose.poise37", "poise", () => new R37Poise());
    public int Order => 4;

    float phase, support, twist;
    int previous;
    bool admitted;

    static Vector3 P(PoseFrame f, H bone) => f.WorldMatrix(bone).GetColumn(3);
    static readonly H[] Required = {
        H.Hips, H.LeftUpperLeg, H.RightUpperLeg, H.LeftLowerLeg, H.RightLowerLeg,
        H.LeftFoot, H.RightFoot, H.Spine, H.Chest, H.LeftUpperArm, H.RightUpperArm
    };

    public void ApplyPose(PoseFrame frame)
    {
        if (frame == null) return;
        frame.PoiseWeight37 = 0;
        int now = Time.frameCount;
        bool current = frame.PoiseTick37 == now && frame.PoiseFree37;
        if (!current || now - previous > 1) Clear();
        previous = now;
        if (current) Shape(frame,Time.unscaledDeltaTime,frame.PoiseRest37,frame.PoiseHandsFree37);
    }

    internal void Clear()
    {
        admitted = false;
        phase = support = twist = 0;
    }

    // Positive rotation about the pelvis' posterior axis raises the left
    // hip. Support is selected at entry and does not alternate on a timer.
    static float Support(Vector3 baseLine, Vector3 back, float leg, float bias)
    {
        float depth = Vector3.Dot(baseLine,back) / leg;
        if (Mathf.Abs(depth) > .035f) return Mathf.Sign(depth);
        if (Mathf.Abs(bias) > .014f*leg) return Mathf.Sign(bias);
        return back.x > 0 ? -1f : 1f;
    }

    static float Opening(Vector3 back, float side)
    {
        // Near a profile, turn the chest towards the viewer independently
        // of the planted feet. A frontal stance gets a gentler asymmetry.
        float yaw = Mathf.Atan2(back.x,back.z)*Mathf.Rad2Deg;
        float profile = Mathf.InverseLerp(16,78,Mathf.Abs(yaw));
        float open = Mathf.Lerp(13f*side,-Mathf.Sign(yaw)*23f,profile);
        return open * (1-Mathf.InverseLerp(105f,146f,Mathf.Abs(yaw)));
    }

    readonly struct Leg
    {
        readonly H thigh, shin, foot;
        readonly Quaternion upper, lower, ankle, planted;
        readonly Vector3 bend;
        internal readonly Vector3 Hip, Target;
        internal readonly float Length;

        internal Leg(PoseFrame f, bool left)
        {
            thigh = left ? H.LeftUpperLeg : H.RightUpperLeg;
            shin = left ? H.LeftLowerLeg : H.RightLowerLeg;
            foot = left ? H.LeftFoot : H.RightFoot;
            upper = f.GetRotation(thigh);
            lower = f.GetRotation(shin);
            ankle = f.GetRotation(foot);
            var m = f.WorldMatrix(foot);
            planted = m.rotation;
            Target = m.GetColumn(3);
            Hip = P(f,thigh);
            var knee = P(f,shin);
            Length = (knee-Hip).magnitude+(Target-knee).magnitude;
            bend = Vector3.ProjectOnPlane(knee-Hip,Target-Hip);
        }

        internal void Restore(PoseFrame f)
        {
            f.SetRotation(thigh,upper);
            f.SetRotation(shin,lower);
            f.SetRotation(foot,ankle);
        }

        internal float Clearance(PoseFrame f, Vector3 shift, float w)
        {
            // Keep each leg a little short of its straight-line limit.
            Vector3 span = P(f,thigh)+shift-Target;
            float reach = Length * (1f-.0019f*w);
            return Mathf.Sqrt(Mathf.Max(0,reach*reach-span.x*span.x-span.z*span.z))-span.y;
        }

        internal bool Pin(PoseFrame f, Vector3 forward, float w, bool precise)
        {
            var pole = bend.sqrMagnitude > .000001f ? bend.normalized : forward;
            pole = Vector3.Lerp(pole,forward,.63f*w);
            return f.SolveTwoBoneCore(thigh,shin,foot,Target,pole,1f,planted,precise) < .00045f &&
                (P(f,foot)-Target).sqrMagnitude < .00055f*.00055f &&
                Mathf.Abs(Quaternion.Dot(planted,f.WorldRotation(foot))) > .999998f;
        }
    }

    internal bool PrecisePlant { get; set; }
    internal bool FollowStance { get; set; }

    bool Plant(PoseFrame f, Leg l, Leg r, Vector3 right, Vector3 back, float amount)
    {
        float length = Mathf.Min(l.Length,r.Length);
        float w = Mathf.Abs(amount);
        Vector3 pos = f.HipsLocalPosition;
        Quaternion q = f.GetRotation(H.Hips);
        var shift = (right*.051f + back*.018f) * (length*amount);
        f.AddWorldRotation(H.Hips,back,2.25f*amount);
        float lower = Mathf.Min(l.Clearance(f,shift,w),r.Clearance(f,shift,w));
        shift.y = Mathf.Min(0,lower)-.0017f*w*length;

        // HipsLocalPosition is relative to the actual parent, whose scale
        // and orientation need not match the world or the Unity root.
        var origin = P(f,H.Hips);
        Vector3 Axis(Vector3 d)
        {
            f.HipsLocalPosition = pos+d;
            return P(f,H.Hips)-origin;
        }
        var basis = Matrix4x4.identity;
        basis.SetColumn(0,Axis(Vector3.right));
        basis.SetColumn(1,Axis(Vector3.up));
        basis.SetColumn(2,Axis(Vector3.forward));
        f.HipsLocalPosition = pos+basis.inverse.MultiplyVector(shift);
        if (shift.y >= -.042f*length &&
            l.Pin(f,-back+right*.13f,w,PrecisePlant) && r.Pin(f,-back-right*.13f,w,PrecisePlant)) return true;
        f.HipsLocalPosition = pos;
        f.SetRotation(H.Hips,q);
        l.Restore(f);
        r.Restore(f);
        return false;
    }

    static void RestArm(PoseFrame f, bool left, Vector3 side, Vector3 back, float bias, float w)
    {
        var arm = left ? H.LeftUpperArm : H.RightUpperArm;
        var fore = left ? H.LeftLowerArm : H.RightLowerArm;
        var hand = left ? H.LeftHand : H.RightHand;
        if (!f.HasBone(fore) || !f.HasBone(hand)) return;
        Vector3 upper = P(f,arm), elbow = P(f,fore), palm = P(f,hand);
        float len = (elbow-upper).magnitude+(palm-elbow).magnitude;
        if (len < .01f) return;
        float hanging = Mathf.InverseLerp(.60f,.84f,(upper.y-palm.y)/len);
        if (hanging<=0) return;
        void Ease(H bone,H tip,Vector3 direction,float max)
        {
            Vector3 v = P(f,tip)-P(f,bone);
            Vector3 axis = Vector3.Cross(v,direction);
            if (axis.sqrMagnitude<1e-10f) return;
            float degrees = Mathf.Min(max,Vector3.Angle(v,direction));
            f.AddWorldRotation(bone,axis.normalized,degrees*hanging*w);
        }
        // Preserve a gap under each sleeve. The free side stays slightly
        // forward, with a softer elbow. Do not replace the hand pose.
        Ease(arm,fore,Vector3.down + side*(.25f+.04f*bias) - back*.045f,15f);
        Ease(fore,hand,Vector3.down + side*(.043f-.07f*bias) - back*(.29f-.13f*bias),24f);
    }

    internal void Shape(PoseFrame f, float dt, bool rest, bool hands)
    {
        if (!(dt>0 && dt<=.22f) || f.LeftHandSupport.Weight>0 || f.RightHandSupport.Weight>0)
        { Clear(); return; }
        if (!rest && !admitted) return;
        foreach (var bone in Required)
            if (!f.HasBone(bone)) { Clear(); return; }

        var l = new Leg(f,true);
        var r = new Leg(f,false);
        float leg = Mathf.Min(l.Length,r.Length);
        Vector3 right = Vector3.ProjectOnPlane(l.Hip-r.Hip,Vector3.up).normalized;
        Vector3 back = Vector3.Cross(right,Vector3.up);
        var span = l.Target-r.Target;
        float width = Vector3.Dot(span,right);
        // A stale standing command cannot authorize shaping a seated, bowed,
        // crossing or single-support pose. M17 can leave both contact flags unset.
        if (!(leg>.02f && right.sqrMagnitude>.99f &&
            Mathf.Abs(span.y)<leg*.046f && width>leg*.09f && width<leg*.49f &&
            l.Hip.y-l.Target.y>l.Length*.91f && r.Hip.y-r.Target.y>r.Length*.91f &&
            Mathf.Abs(f.LeftFootContact-f.RightFootContact)<.48f))
        { Clear(); return; }

        if (!admitted)
        {
            float bias = Vector3.Dot(l.Hip+r.Hip-l.Target-r.Target,right)*.5f;
            if (FollowStance)
            {
                // Take up only the load that is missing on this side of the
                // footprint. A planted step can already supply the asymmetry.
                float depth = Vector3.Dot(span, back);
                float force = f.LeftFootContact - f.RightFootContact;
                float side = Mathf.Abs(bias) > .014f * leg ? Mathf.Sign(bias) :
                    Mathf.Abs(force) > .06f ? Mathf.Sign(force) :
                    Mathf.Abs(depth) > .025f * leg ? Mathf.Sign(depth) : 1f;
                support = side * Mathf.Clamp01((.24f * width - side * bias) / (.051f * leg));
                var shoulders = Vector3.ProjectOnPlane(P(f,H.LeftUpperArm)-P(f,H.RightUpperArm),Vector3.up);
                float turn = Vector3.SignedAngle(right, shoulders, Vector3.up);
                float stagger = Mathf.Atan2(depth, width) * Mathf.Rad2Deg;
                twist = Mathf.Clamp(.32f * stagger + 4f * support - .45f * turn, -8f, 8f);
            }
            else
            {
                support = Support(span,back,leg,bias);
                twist = Opening(back,support);
            }
            admitted = true;
        }
        // A rapid hip return used to exceed M14Feedback's quiet-speed bound
        // and cancel the very first reach. Transfer weight through preparation.
        // Revocation, missing contact and an unsupported stance still clear above.
        phase = Mathf.MoveTowards(phase,rest?1:0,Mathf.Min(dt,.065f)*(rest ? .84f : 1.12f));
        if (phase==0) { Clear(); return; }
        float w = Mathf.SmoothStep(0,1,phase);
        float weight = support*w;
        if (!Plant(f,l,r,right,back,weight)) { Clear(); return; }

        var yaw = Quaternion.AngleAxis(twist*w,Vector3.up);
        var axis = yaw*back;
        f.AddWorldRotation(H.Spine,Vector3.up,twist*w*.45f);
        f.AddWorldRotation(H.Chest,Vector3.up,twist*w*.55f);
        f.AddWorldRotation(H.Spine,axis,-3.3f*weight);
        f.AddWorldRotation(H.Chest,axis,-2.4f*weight);
        float pitch = 2.9f;
        if (FollowStance)
        {
            // Avoid adding a backward arch to a chest already behind its base.
            float reach = Vector3.Dot(P(f,H.Chest)-(l.Target+r.Target)*.5f,-back) / leg;
            pitch = Mathf.Clamp((reach-.05f)*45f,-3.5f,2f);
        }
        f.AddWorldRotation(H.Chest,yaw*right,pitch*w);
        // Preserve the direction of attention. Gaze has final authority.
        f.AddWorldRotation(H.Neck,Vector3.up,-twist*w*.57f);
        f.AddWorldRotation(H.Head,Vector3.up,-twist*w*.43f);
        f.AddWorldRotation(H.Neck,axis,1.45f*weight);
        f.PoiseWeight37 = w;
        if (!hands) return;
        RestArm(f,true,yaw*right,axis,support,w);
        RestArm(f,false,-(yaw*right),axis,-support,w);
    }
}
#endif