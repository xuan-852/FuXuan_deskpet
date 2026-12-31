#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// The quiet standing experiment owns exactly the same slot as R37. The
// locomotor still chooses the feet. Micro-life, gaze, fingers, clearance
// and final support all remain downstream in BodyPoseCommit.
public sealed class R38QuietPoise : IPoseLayer
{
    [FxExport("pose.poise38")]
    static FxUnit Create() => FxPose.Extra("pose.poise38", "poise", () => new R38QuietPoise());

    readonly R37Poise stance = new R37Poise();
    public int Order => stance.Order;
    float support, lean;

    static Vector3 At(PoseFrame frame, H joint) => frame.WorldMatrix(joint).GetColumn(3);

    public void ApplyPose(PoseFrame frame)
    {
        if (frame == null) return;
        var before = At(frame, H.Hips);
        stance.ApplyPose(frame);
        Compose(frame, before, Time.unscaledDeltaTime);
    }

    // Read the accepted transfer, not the proposed one. Rejected plants,
    // missing permissions and occupied hands cannot start the refinement.
    void Compose(PoseFrame f, Vector3 before, float dt)
    {
        float w = f.PoiseWeight37;
        if (!(w > 0 && dt > 0 && dt <= .22f) || !f.PoiseHandsFree37 ||
            f.LeftHandSupport.Weight > 0 || f.RightHandSupport.Weight > 0)
        { support = lean = 0; return; }

        var hips = At(f,H.Hips);
        var across = Vector3.ProjectOnPlane(At(f,H.LeftUpperLeg)-At(f,H.RightUpperLeg),Vector3.up).normalized;
        var planted = At(f,H.LeftFoot)-At(f,H.RightFoot);
        float span = Vector3.Dot(planted,across);
        if (!(span > .001f)) return;
        // R37 latches a side for the entire transfer. A little dead space
        // at entry avoids reading rounding error as a change of support.
        float shift = Vector3.Dot(hips-before,across)/span;
        if (Mathf.Abs(shift) > .001f) support = Mathf.Sign(shift);
        else if (w < .01f) support = lean = 0;
        if (support == 0) return;
        var centre = At(f,H.RightFoot)+planted*.5f;
        float bias = Mathf.Clamp(2*Vector3.Dot(hips-centre,across)/span,-1,1);
        lean = Mathf.Lerp(lean,bias,1-Mathf.Exp(-dt/.33f));

        var l = new Arm(f,true);
        var r = new Arm(f,false);
        if (!l.Valid || !r.Valid) return;
        var side = Vector3.ProjectOnPlane(l.Shoulder-r.Shoulder,Vector3.up).normalized;
        if (Vector3.Dot(side,across) < .5f) return;
        var front = Vector3.Cross(Vector3.up,side);
        // Keep the chin just below the line of the raised chest. The head
        // follows part of the shoulder turn. Eye targeting remains free.
        f.AddWorldRotation(H.Neck,side,-3.7f*w);
        f.AddWorldRotation(H.Head,front,(1.1f*support+1.9f*lean)*w);
        f.AddWorldRotation(H.Neck,Vector3.up,4.6f*support*w);

        float length = Mathf.Min(l.Length,r.Length);
        var shoulders = (l.Shoulder+r.Shoulder)*.5f;
        var waist = Vector3.Lerp(hips,shoulders,.34f);
        waist.y = shoulders.y - Mathf.Clamp((shoulders.y-hips.y)/length-.02f,.55f,.655f)*length;
        waist += side*(.06f*lean*length);
        // The near sleeve settles first. A second depth plane lets the
        // other hand drape across it without interlacing the fingers.
        if (!l.Fold(f,waist,side,front,length,support>0,w) ||
            !r.Fold(f,waist,-side,front,length,support<0,w))
        {
            l.Restore(f,0);
            r.Restore(f,0);
        }
    }

    readonly struct Arm
    {
        readonly H upper, lower, hand, middle, index, little;
        readonly Quaternion shoulder, elbow, wrist;
        internal readonly Vector3 Shoulder;
        internal readonly float Length;
        internal readonly bool Valid;

        internal Arm(PoseFrame f, bool left)
        {
            upper = left ? H.LeftUpperArm : H.RightUpperArm;
            lower = left ? H.LeftLowerArm : H.RightLowerArm;
            hand = left ? H.LeftHand : H.RightHand;
            middle = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
            index = left ? H.LeftIndexProximal : H.RightIndexProximal;
            little = left ? H.LeftLittleProximal : H.RightLittleProximal;
            shoulder = f.GetRotation(upper);
            elbow = f.GetRotation(lower);
            wrist = f.GetRotation(hand);
            Shoulder = At(f,upper);
            var b = At(f,lower);
            var c = At(f,hand);
            float a = (b-Shoulder).magnitude, d = (c-b).magnitude;
            Length = a+d;
            Valid = f.HasBone(lower) && f.HasBone(hand) && Length > .02f &&
                Mathf.Min(a,d) > .32f*Length;
        }

        internal void Restore(PoseFrame f, float keep)
        {
            f.SetRotation(upper,Quaternion.Slerp(shoulder,f.GetRotation(upper),keep));
            f.SetRotation(lower,Quaternion.Slerp(elbow,f.GetRotation(lower),keep));
            f.SetRotation(hand,Quaternion.Slerp(wrist,f.GetRotation(hand),keep));
        }

        internal bool Fold(PoseFrame f, Vector3 centre, Vector3 outside, Vector3 front,
            float size, bool under, float weight)
        {
            var offset = under ? outside*.135f+front*.36f-Vector3.up*.036f
                               : outside*.070f+front*.46f+Vector3.up*.049f;
            var target = centre+offset*size;
            var pole = outside*1.23f-front*.94f+Vector3.down*.25f;
            if ((target-Shoulder).magnitude > Length*.96f ||
                f.SolveTwoBone(upper,lower,hand,target,pole,1) > .001f) return false;

            // Share the inward turn with the upper arm so that the elbow
            // bends in its new plane instead of kinking sideways. The two
            // rotations share an axis through the elbow and preserve the IK.
            var joint = At(f,lower);
            var axisArm = (joint-Shoulder).normalized;
            var bend = Vector3.ProjectOnPlane(target-joint,axisArm);
            float turn = Vector3.SignedAngle(Vector3.ProjectOnPlane(front,axisArm),bend,axisArm);
            float swivel = Mathf.Clamp(turn,-52f,52f);
            f.AddWorldRotation(upper,axisArm,swivel);
            f.AddWorldRotation(lower,axisArm,-swivel);

            // SolveTwoBone preserves a planted end rotation. A free wrist
            // travels with the forearm instead. Use the actual knuckles
            // to pronate the forearm, reserving only a soft bend for the hand.
            f.SetRotation(hand,wrist);
            if (f.HasBone(middle))
            {
                var ray = (At(f,hand)-At(f,lower)).normalized;
                Vector3 palm = At(f,middle)-At(f,hand);
                if (f.HasBone(index) && f.HasBone(little))
                {
                    var normal = Vector3.Cross(palm,At(f,index)-At(f,little)) *
                        (hand == H.LeftHand ? -1f : 1f);
                    var desired = -front+Vector3.up*(under ? .52f : -.47f);
                    float twist = Vector3.SignedAngle(Vector3.ProjectOnPlane(normal,ray),
                        Vector3.ProjectOnPlane(desired,ray),ray);
                    f.AddWorldRotation(lower,ray,Mathf.Clamp(twist,-72f,72f));
                    palm = At(f,middle)-At(f,hand);
                }
                var drape = -outside+Vector3.down*(under ? .49f : .30f)+front*.11f;
                var direction = Vector3.RotateTowards(ray,drape.normalized,32f*Mathf.Deg2Rad,0);
                var axis = Vector3.Cross(palm,direction);
                if (axis.sqrMagnitude > 1e-10f)
                    f.AddWorldRotation(hand,axis.normalized,Vector3.Angle(palm,direction));
            }
            Restore(f,Mathf.SmoothStep(0,1,under ? weight : Mathf.InverseLerp(.13f,1,weight)));
            return true;
        }
    }
}
#endif
