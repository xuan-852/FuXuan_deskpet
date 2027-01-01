#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// One poise slot per avatar. Let the planted stance choose which arm can
// soften across the front of its own thigh. No camera-facing preference.
public sealed class R48Contemplate : IPoseLayer
{
    [FxExport("pose.contemplate48")]
    static FxUnit Create() => FxPose.Extra("pose.contemplate48", "poise", () => new R48Contemplate());

    readonly R46Poise stance = new R46Poise();
    public int Order => stance.Order;
    int previous = -1;
    float load, attention, ease, chin, pensive;
    int chinSide;

    public void ApplyPose(PoseFrame f) => Step(f, Time.frameCount, Time.unscaledDeltaTime);

    static Vector3 At(PoseFrame f, H bone) => f.WorldMatrix(bone).GetColumn(3);

    internal void Step(PoseFrame f, int tick, float dt)
    {
        stance.Step(f, tick, dt);
        if (previous + 1 != tick) ease = chin = pensive = 0;
        previous = tick;
        bool free=f!=null && f.PoiseTick37==tick && f.PoiseFree37 &&
            (tick==0 || f.Study41.Frame!=tick);
        int side=free ? f.ChinSide48 : 0;
        if (side!=chinSide || side==0) chin=0;
        chinSide=side;
        if (side!=0 && f.LeftHandSupport.Weight<=0 && f.RightHandSupport.Weight<=0)
            MeetCheek(f,side>0,dt);
        pensive=free ? Mathf.Lerp(pensive,f.Pensive48 ? 1 : 0,1-Mathf.Exp(-dt/(f.Pensive48?1.3f:.18f))) : 0;

        // A glance or a soft release may only carry an existing posture.
        // An active study owns the arms even between two strokes.
        if (f == null || !(f.PoiseWeight37 > 0) || (tick > 0 && f.Study41.Frame == tick) ||
            (!(f.PoiseRest37 && f.PoiseHandsFree37) &&
             !(ease > 0 && (f.PoiseGlance45 || f.PoiseRelease45))))
        {
            ease = 0;
            return;
        }

        var shoulders = At(f, H.LeftUpperArm) - At(f, H.RightUpperArm);
        var across = Vector3.ProjectOnPlane(shoulders, Vector3.up);
        float width = across.magnitude;
        if (!(width > .01f)) { ease = 0; return; }
        across /= width;
        var front = Vector3.Cross(Vector3.up, across);
        var left = At(f, H.LeftFoot);
        var right = At(f, H.RightFoot);
        float span = Mathf.Max(width * .35f, Mathf.Abs(Vector3.Dot(left - right, across)));
        float bias = Vector3.Dot(At(f, H.Hips) - (left + right) * .5f, across);
        float support = Mathf.Clamp(4f * bias / span, -1f, 1f);

        // Damping handles small stance corrections and the first free frame
        // after a study, when the lower body may still be fully settled.
        if (ease == 0) { load = support; attention = 0; }
        float follow = 1 - Mathf.Exp(-dt / .24f);
        load = Mathf.Lerp(load, support, follow);
        attention = Mathf.Lerp(attention, f.PoiseGlance45 ? 1f : 0f, follow);
        if (!f.PoiseRelease45) ease = Mathf.Lerp(ease, 1f, follow);
        float weight = ease * f.PoiseWeight37;

        // Incline slightly while listening. Counter the pitch at the neck
        // so the existing head direction and later fixation layer stay free.
        if (f.HasBone(H.Neck))
        {
            float bow = weight * attention * 3.4f;
            f.AddWorldRotation(H.Chest, across, -bow);
            f.AddWorldRotation(H.Neck, across, bow);
            // When her attention is free, settle over the weighted foot.
            // A borrowed look is never steered back toward the resting angle.
            if (f.Pensive48 && !f.PoiseGlance45)
            {
                float settle=weight*pensive;
                f.AddWorldRotation(H.Neck,across,-7f*settle);
                f.AddWorldRotation(H.Neck,front,5f*settle*load);
                f.AddWorldRotation(H.Chest,Vector3.up,4f*settle*load);
            }
        }

        Drape(f, true, across, front, (1f - load) * .5f, weight);
        Drape(f, false, -across, front, (1f + load) * .5f, weight);
        if (pensive>.01f && f.PoiseHandsFree37 && f.LeftHandSupport.Weight<=0 && f.RightHandSupport.Weight<=0)
        {
            // A low resting place in front of the costume. Each wrist keeps
            // its own lane and the fingers are free. No fictitious hand contact.
            Vector3 centre=.5f*(At(f,H.LeftUpperArm)+At(f,H.RightUpperArm));
            float mix=weight*Mathf.SmoothStep(0,1,pensive);
            Fold(f,true,centre,across,front,load,mix);
            Fold(f,false,centre,-across,front,-load,mix);
        }
    }

    static void Fold(PoseFrame f,bool left,Vector3 centre,Vector3 outside,Vector3 front,float support,float mix)
    {
        var upper=left?H.LeftUpperArm:H.RightUpperArm;
        var fore=left?H.LeftLowerArm:H.RightLowerArm;
        var hand=left?H.LeftHand:H.RightHand;
        var digit=left?H.LeftMiddleProximal:H.RightMiddleProximal;
        if (!f.HasBone(fore) || !f.HasBone(hand) || !f.HasBone(digit)) return;
        var a=At(f,upper);
        var b=At(f,fore);
        var c=At(f,hand);
        float length=(a-b).magnitude+(b-c).magnitude;
        if (!(length>.03f) || a.y-c.y<.48f*length) return;
        // Asymmetry follows support. A small offset at equal loading avoids
        // tangency between the two wrists even in a side view.
        float bias=.65f*support+(left?.35f:-.35f);
        // Use each shoulder's own height. The real arm progress signal
        // measures elevation from that joint, including on a tilted torso.
        centre.y=a.y;
        var target=centre+length*(Vector3.down*(.823f+.032f*bias)+
            outside*(.125f+.030f*bias)+front*(.316f-.045f*bias));
        var pole=outside*.81f-front*.68f+Vector3.down*.32f;
        var u=f.GetRotation(upper);
        var v=f.GetRotation(fore);
        var h=f.GetRotation(hand);
        if (f.SolveTwoBone(upper,fore,hand,target,pole,1)>.005f*length)
        {
            f.SetRotation(upper,u);
            f.SetRotation(fore,v);
            f.SetRotation(hand,h);
            return;
        }
        f.SetRotation(hand,h);
        var line=Vector3.down*(.88f+.08f*bias)-outside*(.52f-.13f*bias)+front*.08f;
        Swing(f,hand,At(f,digit)-At(f,hand),line,42,1);
        f.SetRotation(upper,Quaternion.Slerp(u,f.GetRotation(upper),mix));
        f.SetRotation(fore,Quaternion.Slerp(v,f.GetRotation(fore),mix));
        f.SetRotation(hand,Quaternion.Slerp(h,f.GetRotation(hand),mix));
        R41Carriage.Fingers(f,left,.85f,mix);
    }

    // Small residual solve on a hand already raised by the motor. All
    // distances follow the rig. Never move the root or invent contact credit.
    void MeetCheek(PoseFrame f,bool left,float dt)
    {
        H upper=left?H.LeftUpperArm:H.RightUpperArm;
        H elbow=left?H.LeftLowerArm:H.RightLowerArm;
        H hand=left?H.LeftHand:H.RightHand;
        H eye=left?H.LeftEye:H.RightEye;
        H tip=left?H.LeftIndexDistal:H.RightIndexDistal;
        if (!f.HasBone(eye) || !f.HasBone(tip) || !f.HasBone(hand) || !f.HasBone(elbow) ||
            !f.HasBone(H.LeftUpperArm) || !f.HasBone(H.RightUpperArm)) return;
        Vector3 a=At(f,upper), b=At(f,elbow), c=At(f,hand);
        float arm=(b-a).magnitude+(c-b).magnitude;
        if (!(arm>.025f)) return;
        var lateral=Vector3.ProjectOnPlane(At(f,H.LeftUpperArm)-At(f,H.RightUpperArm),Vector3.up).normalized;
        var front=Vector3.Cross(Vector3.up,lateral);
        if (front.sqrMagnitude<.5f) return;
        Vector3 outside=left?lateral:-lateral;
        Vector3 cheek=At(f,eye)+arm*(.047f*outside+.068f*front-.118f*Vector3.up);
        float raised=Mathf.InverseLerp(-.52f,-.16f,(c.y-a.y)/arm);
        float close=1-Mathf.InverseLerp(.35f,.77f,(cheek-At(f,tip)).magnitude/arm);
        chin=Mathf.Lerp(chin,raised*close,1-Mathf.Exp(-dt/.20f));
        if (chin<=.01f) return;
        R41Carriage.Fingers(f,left,1,chin);
        for(int k=0;k<3;k++)
        {
            var pivot=At(f,elbow);
            Swing(f,elbow,At(f,tip)-pivot,cheek-pivot,8,chin);
            Swing(f,upper,At(f,tip)-a,cheek-a,5,chin);
            pivot=At(f,hand);
            Swing(f,hand,At(f,tip)-pivot,cheek-pivot,6,chin);
        }
    }

    void Drape(PoseFrame f, bool left, Vector3 outside, Vector3 front, float free, float weight)
    {
        H upper = left ? H.LeftUpperArm : H.RightUpperArm;
        H lower = left ? H.LeftLowerArm : H.RightLowerArm;
        H wrist = left ? H.LeftHand : H.RightHand;
        H finger = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
        if (!f.HasBone(lower) || !f.HasBone(wrist)) return;
        var a = At(f, upper);
        var b = At(f, lower);
        var c = At(f, wrist);
        float forearm = (c - b).magnitude;
        float length = (b - a).magnitude + forearm;
        if (!(length > .025f && forearm > .3f * length && forearm < .7f * length)) return;
        // Never take over a lifted wrist, an inward gesture or a bent elbow.
        float low = Mathf.InverseLerp(.66f, .87f, (a.y - c.y) / length);
        float loose = Mathf.InverseLerp(.18f, .62f, (b.y - c.y) / forearm);
        var hip = At(f, H.Hips);
        float gap = Mathf.InverseLerp(.07f, .21f, Vector3.Dot(c - hip, outside) / length);
        float mix = weight * Mathf.SmoothStep(0, 1, low * loose * gap);
        if (!(mix > 0)) return;

        var thigh = At(f, left ? H.LeftUpperLeg : H.RightUpperLeg);
        float seam = Vector3.Dot(thigh - hip, outside) + (.12f - .11f * free) * length;
        float lane = Mathf.Max(.16f * length, seam);
        float inward = Mathf.Clamp((Vector3.Dot(b - hip, outside) - lane) / forearm, 0, .45f);
        float bend = (16f + free * (35f + attention * 6f)) * Mathf.Deg2Rad;
        var target = Vector3.down * Mathf.Cos(bend) + front * Mathf.Sin(bend) - outside * inward;
        Swing(f, lower, c - b, target, 39f, mix);

        // Follow the forearm with a soft wrist. Keep the authored finger curl.
        if (!f.HasBone(finger)) return;
        c = At(f, wrist);
        var line = Vector3.Lerp((c - b).normalized, Vector3.down, .30f);
        Swing(f, wrist, At(f, finger) - c, line, 23f, mix);
    }

    static void Swing(PoseFrame f, H bone, Vector3 from, Vector3 to, float limit, float mix)
    {
        var axis = Vector3.Cross(from, to);
        if (axis.sqrMagnitude > 1e-10f)
            f.AddWorldRotation(bone, axis.normalized, mix * Mathf.Min(limit, Vector3.Angle(from, to)));
    }
}
#endif
