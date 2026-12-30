using System;
using System.Collections.Generic;
using UnityEngine;

// Signed clearance in the clavicle frame. Only front locks should ever be
// registered: a long tail is free to remain behind the shoulder.
public static class H38Collar
{
    public static float Depth(float side, float height)
    {
        // The neck ring is narrower than the shoulder. Below it the collar
        // flares over the chest. Inputs are in shoulder half-spans.
        float centre = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.15f, 1.14f, Mathf.Abs(side)));
        float below = Mathf.Clamp(.54f - height, 0, 1.5f);
        return .50f + .62f * below + centre * (.23f + .36f * below);
    }

    public static Vector3 Project(Vector3 anchor, Vector3 direction, float span, Vector3 rest, float shoulder = 0)
    {
        Vector3 p = anchor + span * direction;
        if (span < .001f || p.y > 1.23f) return direction;
        float blend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1.23f, .55f, p.y));
        // On contact with a projecting shoulder, let the loose lock slide
        // forward over it, without driving it farther outward into the trim.
        float error = Depth(p.x, p.y) - p.z + .28f * shoulder;
        if (error <= 0 || blend <= 0) return direction;
        // Slide along the rising surface, without feeding projection back
        // into velocity. Limit local curvature when a moving base catches up.
        Vector3 n = new Vector3(.48f * (1 - shoulder) * Mathf.Clamp(p.x, -1, 1), .38f, 1);
        Vector3 goal = (direction + n * Mathf.Min(.82f, blend * error / span)).normalized;
        return Vector3.RotateTowards(rest, goal, .325f, 0);
    }
}

public partial class FuXuanSpringBone
{
    // Legacy observation uses v1. Only v2 introduces shoulder-load correction.
    Clavicles collar;
    internal string CollarVersion => collar == null ? "off" : !collar.Active ? "observe" : collar.V2 ? "v2" : "v1";
    internal int CollarCount => collar?.Strands.Count ?? 0;
    sealed class Clavicles
    {
        public readonly List<ChainNode> Strands = new List<ChainNode>();
        public readonly bool Active, V2;
        readonly bool refine, limit;
        readonly Dictionary<ChainNode,Link> history = new Dictionary<ChainNode,Link>();
        float dt;
        int hits, limited, measured, shifted;
        float changed, restrained, displacement, overlap;

        sealed class Link
        {
            internal float Child;
            internal Vector3 PreviousTip, PreviousDirection;
            internal bool Valid;
        }

        public void Register()
        {
            foreach (var node in Strands)
            {
                var link = new Link();
                foreach (var child in Strands)
                    if (child.Bone.parent == node.Bone)
                        link.Child = Mathf.Max(link.Child, child.SegmentLength);
                history.Add(node,link);
            }
        }

        public string Detail() => width > 0f
            ? FormattableString.Invariant($",{(refine?1:0)},{(limit?1:0)},{hits},{changed:F5},{limited},{restrained:F5},{measured},{displacement:F6},{shifted},{(measured>0 ? overlap : 0):F6}")
            : EmptyLock;

        readonly ColliderNode left, right, neck;
        readonly Transform chest;
        readonly Vector3 localFront;
        Vector3 root;
        Quaternion basis, inv;
        float width;
        public Clavicles(ColliderNode l, ColliderNode r, ColliderNode n, Transform torso, Vector3 front, bool active, bool useV2)
        {
            left = l; right = r; neck = n; chest = torso; Active = active; V2 = useV2;
            var args = Environment.GetCommandLineArgs();
            bool comparison = V2 && Active && Array.IndexOf(args,"-h45") >= 0;
            refine = comparison && H45LockClearance.Enabled(args);
            limit = comparison && H45Strand.Enabled(args);
            localFront = chest.InverseTransformDirection(front).normalized;
        }

        public void Read(float deltaTime)
        {
            hits = limited = measured = 0;
            changed = restrained = displacement = 0f;
            shifted = -1;
            dt = deltaTime;
            // Retain the previous solved rods, using the frame they were solved
            // in. Live transforms may already have the new pose at this point.
            foreach (var node in Strands)
            {
                var link = history[node];
                Vector3 rod = node.CurTipWorld - node.AnchorWorld;
                link.Valid = width > 1e-5f && rod.sqrMagnitude > 1e-10f &&
                    (node.Bone.position-node.AnchorWorld).sqrMagnitude <= .04f;
                if (!link.Valid) continue;
                link.PreviousTip = Local(node.CurTipWorld);
                link.PreviousDirection = inv * rod.normalized;
            }
            width = 0f;
            if (!chest || !right.Bone || !left.Bone || !neck.Bone) return;
            Vector3 delta = right.WorldP0 - left.WorldP0;
            root = .5f * (right.WorldP0 + left.WorldP0);
            width = .5f * delta.magnitude;
            Vector3 outward = Vector3.ProjectOnPlane(chest.TransformDirection(localFront), delta);
            if (width < 1e-5f || Vector3.Cross(outward, neck.WorldP1 - root).sqrMagnitude < 1e-10f)
            {
                width = 0f;
                return;
            }
            basis = Quaternion.LookRotation(outward, neck.WorldP1 - root);
            inv = Quaternion.Inverse(basis);
        }
        Vector3 Local(Vector3 point) => inv * (point - root) / width;

        public Vector3 Project(ChainNode node, Vector3 p, Vector3 dir, Vector3 cone)
        {
            if (width <= 0f) return dir;
            Vector3 d = inv * dir;
            float contact = 0f;
            ColliderNode shoulder = null;
            if (V2 && node.Radius > 1e-6f)
            {
                shoulder = Vector3.SqrMagnitude(p - right.WorldP0) < Vector3.SqrMagnitude(p - left.WorldP0) ? right : left;
                float GapAt(float fraction) => DistancePointToSegment(p + dir * (node.SegmentLength * fraction),
                    shoulder.WorldP0, shoulder.WorldP1) - shoulder.Radius - node.Radius;
                float gap = Mathf.Min(GapAt(.5f), GapAt(1));
                contact = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.55f, -.55f, gap / node.Radius));
            }
            Vector3 target = H38Collar.Project(Local(p), d, node.SegmentLength / width, inv * cone, contact);
            if (refine && shoulder != null)
            {
                Vector3 adjusted = H45LockClearance.Project(Local(p),target,node.SegmentLength/width,
                    inv*cone,Local(shoulder.WorldP0),Local(shoulder.WorldP1),
                    (shoulder.Radius + node.Radius)/width,history[node].Child/width);
                if (!adjusted.Equals(target))
                {
                    ++hits;
                    changed = Mathf.Max(changed,Vector3.Angle(target,adjusted));
                    target = adjusted;
                }
            }
            if (limit && history[node].Valid && node.SegmentLength > 1e-5f)
            {
                Vector3 adjusted = H45Strand.Resolve(history[node].PreviousDirection,target,
                    inv*cone,node.FrameSpeed/node.SegmentLength,dt);
                if (!adjusted.Equals(target))
                {
                    ++limited;
                    restrained = Mathf.Max(restrained,Vector3.Angle(target,adjusted));
                    target = adjusted;
                }
            }
            return target.Equals(d) ? dir : basis * target;
        }

        public string Trace()
        {
            if (width <= 0f) return EmptyCollar;
            float shoulder = float.PositiveInfinity, gap = float.PositiveInfinity;
            int direct = 0, index = -1;
            overlap = float.PositiveInfinity;
            measured = 0;
            displacement = 0;
            shifted = -1;
            Vector3 tip = Vector3.zero;
            foreach (var node in Strands)
            {
                ++index;
                var link = history[node];
                if (link.Valid)
                {
                    float shift = Vector3.Distance(link.PreviousTip,Local(node.CurTipWorld));
                    if (shift > displacement)
                    {
                        displacement = shift;
                        shifted = index;
                    }
                }
                foreach (var c in node.Contacts)
                    if (c.Collider == left || c.Collider == right) direct++;
                for (int i = 1; i <= 2; ++i)
                {
                    Vector3 p = Vector3.Lerp(node.Bone.position, node.CurTipWorld, .5f*i);
                    Vector3 v = Local(p);
                    float Clearance(ColliderNode c) => DistancePointToSegment(p,c.WorldP0,c.WorldP1) - c.Radius - node.Radius;
                    float clearance = Mathf.Min(Clearance(left), Clearance(right));
                    shoulder = Mathf.Min(shoulder,clearance);
                    if (v.y < .55f)
                    {
                        float front = v.z - H38Collar.Depth(v.x,v.y);
                        gap = Mathf.Min(gap,front);
                        overlap = Mathf.Min(overlap,Mathf.Max(clearance/width,front));
                        ++measured;
                    }
                }
                if (node.ChainDepth >= 10) tip = Local(node.CurTipWorld);
            }
            return FormattableString.Invariant($",{(Active?1:0)},{Strands.Count},{direct},{width:F6},{shoulder:F6},{gap:F6},{tip.x:F6},{tip.y:F6},{tip.z:F6}");
        }
    }

    internal void ObserveCollar(bool active) => TryBindCollar(active, false);

    internal bool TryBindCollar(bool active, bool useV2)
    {
        if (collar != null && collar.Active == active && collar.V2 == useV2) return true;
        if (!HasOfficialPhysicsSpec || !_chestGuardBone || !_modelRoot) return false;
        var left = _colliders.Find(c => c.Bone && c.Bone.name == "肩.L");
        var right = _colliders.Find(c => c.Bone && c.Bone.name == "肩.R");
        var neck = _colliders.Find(c => c.Bone && c.Bone.name == "首");
        var motion = _modelRoot.GetComponent<FuXuanProceduralMotion>();
        if (left == null || right == null || neck == null || !motion) return false;
        var next = new Clavicles(left, right, neck, _chestGuardBone,
            _modelRoot.TransformDirection(motion.LocalCharacterForward), active, useV2);
        foreach (var node in _nodes)
            if (node.Category == "hair" && node.Bone && (sourceAssets?.Mapping != null
                    ? sourceAssets.Mapping.FrontLock(node.Bone.name)
                    : node.Bone.name.StartsWith("側長髮",StringComparison.Ordinal)))
                next.Strands.Add(node);
        if (next.Strands.Count == 0) return false;
        next.Register();
        if (collar != null)
            foreach (var node in collar.Strands) node.AtCollar = false;
        foreach (var node in next.Strands) node.AtCollar = active;
        collar = next;
        return true;
    }

    const string EmptyCollar = ",0,0,0,0,0,0,0,0,0";
    internal const string CollarFields = ",hair38,locks38,shoulderPairs38,span38,shoulderGap38,frontGap38,tipX38,tipY38,tipZ38";
    internal string CollarTrace() => collar?.Trace() ?? EmptyCollar;
    // Append only to isolated H45 takes. CollarTrace samples the same final pose first.
    const string EmptyLock = ",0,0,0,0,0,0,0,0,-1,0";
    internal const string LockFields = ",lockClear45,strand45,clearHits45,clearAngle45,strandHits45,strandAngle45,frontSamples45,maxLinkShift45,jumpNode45,jointGap45";
    internal string LockTrace() => collar?.Detail() ?? EmptyLock;
}
