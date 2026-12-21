#if UNITY_EDITOR || FX_DAILY
using System.Collections.Generic;
using UnityEngine;

// Measure the motion of the attachment once per strand.
// Propagating the entire anchor displacement as inertia on every descendant
// turns a small movement of the head into a large impulse at the last link.
public partial class FuXuanSpringBone
{
    sealed class DrapeFrame
    {
        public Transform Root;
        public Vector3 Position, Velocity, Impulse;
        public bool Sleeve;
        public Quaternion ParentRotation, Carry;
        public float Brake;
    }
    readonly List<DrapeFrame> _attachments = new List<DrapeFrame>();
    bool _drape;
    Quaternion _transport;

    void InitializeDrape()
    {
        _drape = false;
        _attachments.Clear();
        if (Application.isEditor || !DailyMotion.Enabled || !HasOfficialPhysicsSpec) return;
        _drape = true;
        _solveSleeves = true;
        _previousTurnYaw = _modelRoot.eulerAngles.y;
        var materials = new Dictionary<Transform,DrapeFrame>();
        foreach (var node in _nodes)
        {
            node.Material = null;
            bool panel = node.Category=="skirt";
            bool outer = _solveSleeves && node.Category=="outer_sleeve";
            if (node.FollowsAnimatedPose || (!panel && !outer && node.Category!="twintail" && node.Category!="ribbon" &&
                node.Category!="sleeve")) continue;
            var bone = node.Bone;
            if (!materials.TryGetValue(bone.parent,out var frame))
            {
                frame = new DrapeFrame { Root=bone, Position=bone.position };
                frame.Sleeve = _solveSleeves && (outer || node.Category=="sleeve");
                _attachments.Add(frame);
            }
            node.Material = frame;
            materials[bone] = frame;
            // The fitted skirt starts at its own rest pose. Keep the side links
            // and leg projections, only transport its inertia during movement.
            if (panel || outer) continue;
            // Start with the loaded pose and its actual contact surfaces.
            // No time passes, including the breeze and external motion clocks.
            Quaternion rest = bone.parent.rotation * node.RestLocalRot;
            Vector3 aim = rest * node.LocalAimAxis;
            Vector3 dir = DrapeAxis(node,aim);
            if (node.Category=="ribbon" || node.Category=="twintail")
                dir = Vector3.Slerp(dir,Vector3.down, Mathf.SmoothStep(.04f,.29f,node.ChainDepth/6f));
            var anchor = bone.position;
            foreach(var contact in node.Contacts)
                dir = ProjectChainContact(anchor,dir,node.SegmentLength,contact,contact.Radius);
            bone.rotation = AimRotation(aim,dir) * rest;
            node.AnchorWorld = anchor;
            node.CurTipWorld = anchor + dir * node.SegmentLength;
        }
        foreach (var root in _attachments)
        {
            root.Position=root.Root.position;
            if (root.Sleeve) root.ParentRotation = root.Root.parent.rotation;
        }
        FitSleeves();
    }

    static Vector3 DrapeAxis(ChainNode node, Vector3 axis)
    {
        // Preserve the authored volume at the collar, shoulder and crown.
        if (node.Category=="skirt") return axis;
        float fall = node.Category=="ribbon" ? .13f : node.Category=="twintail" ? .08f : .025f;
        return Vector3.Slerp(axis,Vector3.down,fall*Mathf.SmoothStep(0,1,node.ChainDepth/6f));
    }

    void PrepareDrape(float dt, float yaw)
    {
        _transport = Quaternion.AngleAxis(Mathf.DeltaAngle(_previousTurnYaw,yaw), Vector3.up);
        foreach (var root in _attachments)
        {
            Vector3 delta = root.Root.position-root.Position;
            root.Position = root.Root.position;
            if (root.Sleeve)
            {
                // Transport part of the arm rotation once per strand. The rest
                // remains free to swing relative to the moving attachment.
                Quaternion parent = root.Root.parent.rotation;
                root.Carry = Quaternion.Slerp(_transport, parent * Quaternion.Inverse(root.ParentRotation), .72f);
                root.ParentRotation = parent;
                root.Brake = 0f;
            }
            if (delta.sqrMagnitude>.04f) { root.Impulse=root.Velocity=Vector3.zero; continue; }
            Vector3 dv = (delta/dt-root.Velocity) * (1-Mathf.Exp(-dt/.09f));
            if (root.Sleeve) root.Brake = M19SleeveMath.Braking(root.Velocity, dv, dt);
            root.Velocity += dv;
            root.Impulse = -dv;
        }
    }

    Vector3 RelativeLag(ChainNode node, Vector3 previousRod, Vector3 inherited, int step)
    {
        // Carry the rigid component of yaw, retaining lag and tangential
        // velocity in the moving frame. Apply acceleration once per body tick.
        // The sleeves have cross-panel contacts. The two free tails can lag
        // a bit further on a turn without pulling the panels through the legs.
        float lag =
            node.Category=="twintail" ? .225f : node.Category=="ribbon" ? .17f :
            node.Category=="skirt" ? .20f : .135f;
        if (step!=0) return inherited * lag;
        float share = Mathf.Lerp(.25f,.65f,Mathf.Clamp01(node.ChainDepth/10f));
        float segmentShare = Mathf.Clamp01(node.SegmentLength / 1f);
        if (node.Material.Sleeve)
        {
            var frame = node.Material;
            float retain = 1f - frame.Brake;
            Vector3 impulse = Vector3.ClampMagnitude(frame.Impulse, .65f);
            node.VelocityWorld = (frame.Carry * node.VelocityWorld + impulse * share * segmentShare) * retain;
            return inherited * (lag * retain) - (frame.Carry * previousRod - previousRod) * (1f - lag);
        }
        node.VelocityWorld = _transport*node.VelocityWorld + node.Material.Impulse*share*segmentShare;
        return inherited * lag - (_transport*previousRod-previousRod)*(1-lag);
    }
}
#endif
