using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// Per attachment, never per gesture. Track the swing correction relative to
// the fresh animated root so releasing the arm returns its original drape.
public struct H35Drape
{
    Quaternion swing;
    bool ready;

    public static float Lift(Vector3 shoulder, Vector3 elbow, Vector3 wrist)
    {
        float span = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        if (!(span > 1e-5f && span < float.PositiveInfinity)) return 0;
        float elevation = (wrist.y - shoulder.y) / span;
        return Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.34f, .27f, elevation));
    }

    public Quaternion Step(Vector3 authored, Vector3 outside, float lift, float dt)
    {
        outside = Vector3.ProjectOnPlane(outside, Vector3.up);
        if (!(dt > 0 && dt <= .12f && lift >= 0 && lift <= 1 &&
              authored.sqrMagnitude > 1e-8f && outside.sqrMagnitude > 1e-8f))
        {
            this = default;
            return Quaternion.identity;
        }
        if (!ready) { swing = Quaternion.identity; ready = true; }
        Vector3 aim = authored.normalized;
        Vector3 fall = (Vector3.down + .32f * outside.normalized).normalized;
        // Leave an outward flare at the seam. Only remove the upward or
        // horizontal bend; a root already hanging freely needs no correction.
        float raised = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.85f, -.05f, aim.y));
        float arc = Mathf.Min(84f, .71f * Vector3.Angle(aim, fall)) * raised * lift;
        var target = Quaternion.identity;
        if (arc > .001f)
        {
            var corrected = Vector3.RotateTowards(aim, fall, arc * Mathf.Deg2Rad, 0f);
            target = Quaternion.FromToRotation(aim, corrected);
        }
        float follow = 1f - Mathf.Exp(-dt * 21f);
        swing = Quaternion.RotateTowards(swing, Quaternion.Slerp(swing, target, follow), 365f * dt);
        if (Quaternion.Angle(swing, target) < .05f) swing = target;
        return swing;
    }
}

public partial class FuXuanSpringBone
{
    sealed class H35Attachment
    {
        public ChainNode Node;
        public bool Left;
        public H35Drape Motion;
    }

    H35Attachment[] raisedCloth;
    Animator raisedRig;

    // Called after ApplyCommittedSleeves, before the regular M19 cloth step.
    // Only the long-chain anchors that the spring integrator explicitly
    // leaves to animation may be corrected. Their descendants remain live.
    internal void DrapeRaisedArms(Animator rig, float dt)
    {
        if (!HasOfficialPhysicsSpec || !rig || !rig.isHuman) return;
        if (raisedCloth == null || raisedRig != rig)
        {
            raisedRig = rig;
            var roots = new System.Collections.Generic.List<H35Attachment>(4);
            foreach (var n in _nodes)
            {
                if (!n.FollowsAnimatedPose || !n.Bone) continue;
                roots.Add(new H35Attachment
                {
                    Node = n, Left = n.Bone.name.EndsWith(".L", StringComparison.Ordinal)
                });
            }
            raisedCloth = roots.ToArray();
        }
        Transform l = rig.GetBoneTransform(H.LeftUpperArm), r = rig.GetBoneTransform(H.RightUpperArm);
        if (!l || !r) return;
        float Elevation(Transform shoulder, H lower, H hand)
        {
            Transform joint = rig.GetBoneTransform(lower), wrist = rig.GetBoneTransform(hand);
            return joint && wrist ? H35Drape.Lift(shoulder.position, joint.position, wrist.position) : 0;
        }
        float left = Elevation(l, H.LeftLowerArm, H.LeftHand);
        float right = Elevation(r, H.RightLowerArm, H.RightHand);
        Vector3 across = l.position - r.position;
        foreach (var root in raisedCloth)
        {
            Transform bone = root.Node.Bone;
            if (!bone) continue;
            Vector3 authored = bone.TransformDirection(root.Node.LocalAimAxis);
            Quaternion swing = root.Motion.Step(authored, root.Left ? across : -across,
                root.Left ? left : right, dt);
            if (swing != Quaternion.identity) bone.rotation = swing * bone.rotation;
        }
    }
}
