#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;

// The editor regression suite and the desktop use the same contact math.
public static class M19SleeveMath
{
    // Closest points of two finite rods. The proximal quarter is controlled
    // by the preceding link. Treating the fixed anchor as a free point can
    // fold an entire cuff when its attachment lies inside an arm capsule.
    public static Vector3 Separation(Vector3 root, Vector3 rod, Vector3 a, Vector3 b, out float u, float start = .25f)
    {
        Vector3 axis = b - a, r = root - a;
        float rr = rod.sqrMagnitude, aa = axis.sqrMagnitude;
        float c = Vector3.Dot(rod, r), f = Vector3.Dot(axis, r), k = Vector3.Dot(rod, axis);
        float det = rr * aa - k * k;
        u = det > 1e-6f * rr * aa ? Mathf.Clamp((k*f - c*aa) / det, start, 1) : start;
        float v = aa > 1e-10f ? (k*u + f)/aa : 0;
        if (aa <= 1e-10f || v < 0 || v > 1)
        {
            v = Mathf.Clamp01(v);
            if (rr > 1e-10f) u = Mathf.Clamp((k*v - c)/rr, start, 1);
        }
        return r + rod*u - axis*v;
    }

    // At rest and during acceleration leave the ordinary damping untouched.
    public static float Braking(Vector3 velocity, Vector3 dv, float dt)
    {
        if (velocity.sqrMagnitude < 1e-6f || dt <= 0) return 0;
        float braking = -Vector3.Dot(velocity.normalized, dv) / dt;
        return 1f - Mathf.Exp(-Mathf.Clamp(braking, 0, 12) * dt);
    }

    public static Vector3 Slide(Vector3 velocity, Vector3 normal)
        => velocity - normal * Mathf.Min(0, Vector3.Dot(velocity, normal));

    // A trim centre can cross the axis as a wrist drops. Prefer the last
    // side for the central few millimetres to avoid a discontinuous normal.
    public static Vector3 TrimPressure(Vector3 point, Vector3 a, Vector3 b,
        float radius, Vector3 previous)
    {
        Vector3 axis = b - a;
        Vector3 d = point - a;
        if (axis.sqrMagnitude > 1e-10f)
            d -= axis * Mathf.Clamp01(Vector3.Dot(d, axis) / axis.sqrMagnitude);
        float gap = d.magnitude;
        if (gap >= radius) return Vector3.zero;
        Vector3 normal = d + previous * Mathf.Max(0, .009f - gap);
        return normal.normalized * (radius - gap);
    }

    // Use the measured dressed clearance as a ceiling. The PMX radius on
    // wide fabric represents a panel width, not a solid cylinder of padding.
    public static float Clearance(float radius, float cloth, float restGap)
        => Mathf.Min(.98f * restGap, radius + Mathf.Min(.012f, cloth * .35f));

    // Isolated capture can run at 6–15 Hz. Use elapsed time, never the
    // solver's capped substep time, and discard pauses and startup stalls.
    public static bool CanSample(float dt) => dt >= .003f && dt <= .18f;

    public static float Motion(float previous, float speedSquaredSum, int samples, float dt)
    {
        if (samples == 0 || !CanSample(dt)) return 0f;
        float rms = Mathf.Sqrt(speedSquaredSum / samples);
        float target = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.085f, .68f, rms));
        // Brief release lets the eye register an actual sweep after it passes.
        float tau = target > previous ? .045f : .14f;
        return Mathf.Lerp(previous, target, 1f - Mathf.Exp(-dt / tau));
    }

    // Changes of unit-length rods. Count only a large backtrack at the same
    // joint, not successive peaks on different links of a travelling wave.
    const float Chord8Sq = .01946386f; // 2 - 2 cos(8 degrees)
    static bool Returning(Vector3 previous, Vector3 change)
    {
        float p = previous.sqrMagnitude;
        return p > Chord8Sq && Vector3.Dot(previous, change) < -.5f * Mathf.Sqrt(p * change.sqrMagnitude);
    }

    public static bool Reverses(Vector3 previous, Vector3 change)
        => change.sqrMagnitude > Chord8Sq && Returning(previous, change);

    // A positional projection can otherwise reverse a joint by 45–50°
    // twice while its parent is slowing down. Travel with the parent, and
    // bound only fast *relative* bending across all iterations of this frame.
    public readonly struct BendLimit
    {
        readonly float normal, reverse, cosNormal, cosReverse;

        public BendLimit(float dt)
        {
            float seconds = Mathf.Clamp(dt, .003f, .10f);
            normal = 218f * Mathf.Deg2Rad * seconds;
            reverse = 102f * Mathf.Deg2Rad * seconds;
            cosNormal = Mathf.Cos(normal);
            cosReverse = Mathf.Cos(reverse);
        }

        public Vector3 Project(Vector3 last, Vector3 requested, Vector3 previousSweep)
        {
            float dot = Vector3.Dot(last, requested);
            if (dot >= cosReverse) return requested;
            bool returning = Returning(previousSweep, requested - last);
            if (!returning && dot >= cosNormal) return requested;
            return Vector3.RotateTowards(last, requested, returning ? reverse : normal, 0f);
        }
    }
}

public partial class FuXuanSpringBone
{
    enum SleeveSurface { Arm, Body, Trim }

    sealed class SleeveObstacle
    {
        public ColliderNode Capsule;
        public Transform Root, End;
        public Vector3 LocalA, LocalB, WorldA, WorldB;
        public float TrimRadius;
        public SleeveSurface Kind;
        public Vector3 A => Capsule != null ? Capsule.WorldP0 : WorldA;
        public Vector3 B => Capsule != null ? Capsule.WorldP1 : WorldB;
        public float Radius => Capsule != null ? Capsule.Radius : TrimRadius;
    }

    readonly List<SleeveObstacle> _sleeveTrim = new List<SleeveObstacle>();
    ColliderNode _forearmL, _forearmR, _wristL, _wristR;
    Transform _trimChest;

    // The hanging ornament is asymmetric. Its collision centres are offset
    // from the bone pivots, so bind those centres in the original import pose.
    void BindSleeveTrim(Dictionary<string, DynamicBodySpec> specs, Dictionary<string, Transform> bones)
    {
        _sleeveTrim.Clear();
        if (Application.isEditor || !DailyMotion.Enabled) return;
        foreach (string prefix in new[] { "裙掛飾條", "裙飾穗" })
        {
            if (!specs.TryGetValue(prefix+"1", out var a) || !specs.TryGetValue(prefix+"2", out var b) ||
                a.center == null || b.center == null || !bones.TryGetValue(a.bone, out var root) ||
                !bones.TryGetValue(b.bone, out var end)) continue;
            Vector3 Centre(Transform bone, Vec3Spec v) =>
                bone.InverseTransformPoint(_modelRoot.TransformPoint(new Vector3(v.x, v.y, v.z)));
            Vector3 first = Centre(root, a.center), last = Centre(end, b.center);
            void Add(Transform from, Vector3 start, Transform to, Vector3 stop, float radius) =>
                _sleeveTrim.Add(new SleeveObstacle { Root = from, LocalA = start, End = to, LocalB = stop,
                    TrimRadius = radius, Kind = SleeveSurface.Trim });
            Add(root, Vector3.zero, root, first, a.radius);
            Add(root, first, end, last, Mathf.Min(a.radius, b.radius));
            Add(end, last, end, last, b.radius);
        }
    }

    void UpdateSleeveTrim()
    {
        foreach (var trim in _sleeveTrim)
        {
            trim.WorldA = trim.Root.TransformPoint(trim.LocalA);
            trim.WorldB = trim.End.TransformPoint(trim.LocalB);
        }
    }

    struct SleeveContact
    {
        public SleeveObstacle Surface;
        public float Radius, RangeSq;
    }

    sealed class SleevePanel
    {
        public ChainNode Node;
        public SleeveContact[] Contacts;
        public Vector3 Aim, Sweep;
    }

    readonly List<SleevePanel> _sleevePanels = new List<SleevePanel>();
    sealed class HangingTrim
    {
        public ChainNode Node;
        public SleeveObstacle Weight;
        public Vector3 Last, Swing, Normal;
    }
    readonly List<HangingTrim> _hanging = new List<HangingTrim>();
    bool _solveSleeves;
    internal bool HasLifeSleeves => _drape && _solveSleeves && _sleevePanels.Count>0 &&
        _leftPalm!=null && _rightPalm!=null;

    sealed class SleeveTip
    {
        public ChainNode Node;
        public bool Left;
        public Vector3 Previous;
    }

    readonly List<SleeveTip> _sleeveTips = new List<SleeveTip>();
    int _sleeveFrame = -2;
    Vector3 _previousChest;
    float _leftMotion, _rightMotion;
    public float LeftSleeveMotion => Time.frameCount - _sleeveFrame <= 1 ? _leftMotion : 0f;
    public float RightSleeveMotion => Time.frameCount - _sleeveFrame <= 1 ? _rightMotion : 0f;

    // Read terminal links only. Subtract rigid chest travel and turning
    // before measuring the actual sweep of the solved cuffs on each side.
    void ObserveSleeveMotion(float dt)
    {
        foreach (var trim in _hanging)
        {
            var n = trim.Node;
            Vector3 aim = n.Bone.localRotation * n.LocalAimAxis;
            trim.Swing = aim - trim.Last;
            trim.Last = aim;
        }
        foreach (var panel in _sleevePanels)
        {
            var current = panel.Node.Bone.localRotation;
            var aim = current * panel.Node.LocalAimAxis;
            var sweep = aim - panel.Aim;
            panel.Sweep = sweep;
            panel.Aim = aim;
        }
        if (_trimChest == null) return;
        var chest = _trimChest.position;
        var inv = Quaternion.Inverse(_trimChest.rotation);
        bool sample = _sleeveFrame == Time.frameCount-1 && M19SleeveMath.CanSample(dt) &&
            (chest - _previousChest).sqrMagnitude < .04f;
        _previousChest = chest;
        _sleeveFrame = Time.frameCount;
        float left = 0, right = 0;
        int l = 0, r = 0;
        foreach (var tip in _sleeveTips)
        {
            var p = inv * (tip.Node.CurTipWorld - chest);
            float d2 = (p - tip.Previous).sqrMagnitude;
            tip.Previous = p;
            if (!sample || !(d2 < .0225f)) continue;
            float v2 = Mathf.Min(1.44f, d2 / (dt * dt));
            if (tip.Left) { left += v2; l++; }
            else { right += v2; r++; }
        }
        _leftMotion = M19SleeveMath.Motion(_leftMotion, left, l, dt);
        _rightMotion = M19SleeveMath.Motion(_rightMotion, right, r, dt);
    }

    void CloseSleeves()
    {
        _leftPalm=_rightPalm=null;
        _solveSleeves = false;
        _sleeveTips.Clear();
        foreach (var trim in _hanging) trim.Node.Hanging = null;
        _hanging.Clear();
        _sleeveFrame = -2;
        _leftMotion = _rightMotion = 0f;
        foreach (var panel in _sleevePanels) panel.Node.Panel = null;
        _sleevePanels.Clear();
    }

    // The arm fit can leave a few millimetres to the flexible fabric. Use
    // committed hand landmarks only, not targets from the motion planner.
    sealed class Palm
    {
        public Transform Wrist, Knuckle, End;
        public Vector3 A,B,C;
        public float Radius;

        public static Palm Fit(Animator rig,bool left)
        {
            if(rig==null || !rig.isHuman) return null;
            var wrist=rig.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var knuckle=rig.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            var end=rig.GetBoneTransform(left ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal);
            if (wrist==null || knuckle==null || end==null) return null;
            var width=Vector3.Distance(wrist.position,knuckle.position);
            if(width<.005f) return null;
            return new Palm { Wrist=wrist, Knuckle=knuckle, End=end, Radius=width*.40f };
        }

        public void Read()
        {
            A=Wrist.position;
            B=Knuckle.position;
            C=End.position+(End.position-B)*.30f;
        }

        public Vector3 Contact(Vector3 root,Vector3 rod,float cloth)
        {
            if ((B-root).sqrMagnitude>.22f*.22f) return Vector3.zero;
            Vector3 p=M19SleeveMath.Separation(root,rod,A,B,out float palm);
            Vector3 q=M19SleeveMath.Separation(root,rod,B,C,out float fingers);
            float gap=Mathf.Min(cloth,Radius*.45f);
            float d=gap+Radius-p.magnitude;
            float e=gap+Radius*.68f-q.magnitude;
            if(Mathf.Max(d,e)<=0) return Vector3.zero;
            return d>=e ? p.normalized*(d/palm) : q.normalized*(e/fingers);
        }
    }

    Palm _leftPalm, _rightPalm;
    Vector3 PressSkirt(ChainNode n, Vector3 anchor, Vector3 direction, Vector3 cone, float angle)
    {
        var rod=direction*n.SegmentLength;
        Vector3 a=_leftPalm?.Contact(anchor,rod,n.Radius) ?? Vector3.zero;
        Vector3 b=_rightPalm?.Contact(anchor,rod,n.Radius) ?? Vector3.zero;
        var pressure=Vector3.ProjectOnPlane(a+b,direction);
        if (pressure.sqrMagnitude<1e-10f) return direction;
        // Limit the local bend and leave the leg and pelvis constraints
        // the final say. Dissipate the inward speed instead of injecting it.
        var desired=Vector3.RotateTowards(direction,(rod+pressure*.45f).normalized,angle*.32f,0);
        var next=Vector3.RotateTowards(cone,desired,angle,0);
        if((next-direction).sqrMagnitude<1e-9f) return direction;
        n.VelocityWorld=M19SleeveMath.Slide(n.VelocityWorld,pressure.normalized);
        return next;
    }

    void FitSleeves()
    {
        var animator = _modelRoot.GetComponentInChildren<Animator>(true);
        _leftPalm = Palm.Fit(animator, true);
        _rightPalm = Palm.Fit(animator, false);
        _trimChest = animator != null && animator.isHuman ?
            animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine) : null;
        _forearmL = _forearmR = _wristL = _wristR = null;
        var obstacles = new List<SleeveObstacle>();
        foreach (var col in _colliders)
        {
            // Group 1 duplicates the thinner inner arm. Use group 0 for the
            // external envelope, including the actual wrist and forearm.
            if (col.GroupBit != 1 || !(col.IsLowerArm || col.IsUpperArm || col.IsBody)) continue;
            if (col.IsLowerArm)
            {
                switch (col.Bone.name)
                {
                    case "ひじ.L": _forearmL = col; break;
                    case "ひじ.R": _forearmR = col; break;
                    case "手首.L": _wristL = col; break;
                    case "手首.R": _wristR = col; break;
                }
            }
            obstacles.Add(new SleeveObstacle { Capsule = col,
                Kind = col.IsBody ? SleeveSurface.Body : SleeveSurface.Arm });
        }
        UpdateSleeveTrim();
        obstacles.AddRange(_sleeveTrim);
        int insertAt = _skirtSegments.Count;
        foreach (var trim in _nodes)
        {
            if (trim.Category != "ornament" ||
                !(trim.Bone.name.StartsWith("裙掛飾條", StringComparison.Ordinal) ||
                  trim.Bone.name.StartsWith("裙飾穗", StringComparison.Ordinal))) continue;
            // The ornament is an independent branch. Solve its parent and tip
            // before consulting them, without changing the cross-link indices.
            if (_solveSleeves)
            {
                _projectionOrder.Remove(trim);
                _projectionOrder.Insert(insertAt++, trim);
                for (int i = 2; i < _sleeveTrim.Count; i += 3)
                {
                    var tip = _sleeveTrim[i];
                    if (trim.Bone != tip.End && trim.Bone != _sleeveTrim[i-2].Root) continue;
                    trim.Hanging = new HangingTrim { Node = trim, Weight = tip,
                        Last = trim.Bone.localRotation * trim.LocalAimAxis };
                    _hanging.Add(trim.Hanging);
                }
            }
        }
        foreach (var n in _nodes)
        {
            if (n.FollowsAnimatedPose || (n.Category != "sleeve" && n.Category != "outer_sleeve")) continue;
            var panel = n.Panel = new SleevePanel { Node = n,
                Contacts = new SleeveContact[obstacles.Count] };
            panel.Aim = n.Bone.localRotation * n.LocalAimAxis;
            Vector3 rod = n.Bone.TransformDirection(n.LocalAimAxis) * n.SegmentLength;
            for (int i = 0; i < obstacles.Count; i++)
            {
                var ob = obstacles[i];
                float distance = M19SleeveMath.Separation(n.Bone.position, rod, ob.A, ob.B, out _).magnitude;
                float radius = M19SleeveMath.Clearance(ob.Radius, n.Radius, distance);
                float range = radius + n.SegmentLength + Vector3.Distance(ob.A, ob.B);
                if (ob.Kind == SleeveSurface.Trim) range += .08f;
                panel.Contacts[i] = new SleeveContact { Surface = ob, Radius = radius, RangeSq = range*range };
            }
            _sleevePanels.Add(panel);
        }
        var parents = new HashSet<Transform>();
        foreach (var panel in _sleevePanels) parents.Add(panel.Node.Bone.parent);
        foreach (var panel in _sleevePanels)
        {
            var n = panel.Node;
            if (n.ChainDepth < 2 || parents.Contains(n.Bone)) continue;
            bool left = n.Bone.name.EndsWith(".L", StringComparison.Ordinal);
            if (left || n.Bone.name.EndsWith(".R", StringComparison.Ordinal))
                _sleeveTips.Add(new SleeveTip { Node = n, Left = left });
        }
    }

    // The contact envelope uses finite capsules around each cloth strand.
    static float Overlap(SleeveContact entry, Vector3 anchor, Vector3 rod, out Vector3 normal, out float u)
    {
        var ob = entry.Surface;
        normal = default;
        u = 1;
        Vector3 a = ob.A;
        if ((anchor-a).sqrMagnitude > entry.RangeSq) return 0;
        Vector3 b = ob.B;
        Vector3 d = M19SleeveMath.Separation(anchor, rod, a, b, out u);
        float sq = d.sqrMagnitude;
        if (sq >= entry.Radius * entry.Radius) return 0;
        float dist = Mathf.Sqrt(sq);
        normal = dist > 1e-6f ? d / dist : Vector3.Cross(b-a, rod).normalized;
        return entry.Radius - dist;
    }

    // Solve the displaced end mass of the waist chain before the sleeves.
    // The imported PMX arm is wider than the skin near the wrist. Use a
    // smaller envelope here so resting trim is not permanently forced out.
    Vector3 ClearHangingTrim(HangingTrim h, Vector3 anchor, Quaternion rotation,
        Vector3 direction, Vector3 cone, float angle)
    {
        var n = h.Node;
        Vector3 current = h.Weight.End.TransformPoint(h.Weight.LocalB) - anchor;
        Vector3 lever = rotation * (Quaternion.Inverse(n.Bone.rotation) * current);
        if (lever.sqrMagnitude < 1e-6f) return direction;
        Vector3 centre = anchor + lever;
        Vector3 pressure = default;
        void Accumulate(ColliderNode arm)
        {
            if (arm == null) return;
            float r = Mathf.Min(.016f, arm.Radius) + h.Weight.TrimRadius;
            var p = M19SleeveMath.TrimPressure(centre, arm.WorldP0, arm.WorldP1, r, h.Normal);
            if (p.sqrMagnitude > pressure.sqrMagnitude) pressure = p;
        }
        Accumulate(_forearmL); Accumulate(_forearmR); Accumulate(_wristL); Accumulate(_wristR);
        void Fingers(Palm hand)
        {
            if (hand==null) return;
            float r = hand.Radius+h.Weight.TrimRadius;
            var p=M19SleeveMath.TrimPressure(centre,hand.A,hand.B,r,h.Normal);
            var q=M19SleeveMath.TrimPressure(centre,hand.B,hand.C,r-hand.Radius*.32f,h.Normal);
            if(p.sqrMagnitude>pressure.sqrMagnitude) pressure=p;
            if(q.sqrMagnitude>pressure.sqrMagnitude) pressure=q;
        }
        Fingers(_leftPalm); Fingers(_rightPalm);
        if (pressure.sqrMagnitude < 1e-10f) return direction;
        h.Normal = pressure.normalized;
        Vector3 tangent = Vector3.ProjectOnPlane(pressure, lever);
        var correction = AimRotation(lever.normalized, (lever + .84f * tangent).normalized);
        n.VelocityWorld = M19SleeveMath.Slide(n.VelocityWorld, h.Normal);
        return Vector3.RotateTowards(cone, correction * direction, Mathf.Min(.52f, angle * 1.65f), 0f);
    }

    Vector3 SeparateSleeve(ChainNode n, Vector3 anchor, Vector3 direction, Vector3 cone, float angle)
    {
        Vector3 push = default;
        float weight = 0;
        Vector3 rod = direction * n.SegmentLength;
        foreach (var contact in n.Panel.Contacts)
        {
            float depth = Overlap(contact, anchor, rod, out Vector3 normal, out float u);
            if (depth <= .0001f) continue;
            // Blending simultaneous normals keeps nearby overlapping capsules
            // from adding up to an arbitrary kick when a hand is withdrawn.
            float w = depth * depth;
            push += normal * (depth * w / u);
            weight += w;
        }
        // Resolve committed palms against a free panel, including the
        // part of each hand beyond the authored wrist capsule.
        if(_leftPalm!=null || _rightPalm!=null)
        {
            Vector3 a=_leftPalm?.Contact(anchor,rod,n.Radius) ?? Vector3.zero;
            Vector3 b=_rightPalm?.Contact(anchor,rod,n.Radius) ?? Vector3.zero;
            Vector3 pressure=a+b;
            float w=pressure.sqrMagnitude;
            push+=pressure*w;
            weight+=w;
        }
        if (weight == 0) return direction;
        Vector3 tangent = Vector3.ProjectOnPlane(push / weight, direction);
        if (tangent.sqrMagnitude < 1e-12f) return direction;
        Vector3 desired = (rod + tangent * .72f).normalized;
        Vector3 step = Vector3.RotateTowards(direction, desired, .45f * angle, 0f);
        // Never tighten a previous solver's contact cone or turn a collision
        // correction into outward kinetic energy.
        float limit = Mathf.Max(angle * 1.45f, Vector3.Angle(cone, direction) * Mathf.Deg2Rad);
        Vector3 next = Vector3.RotateTowards(cone, step, limit, 0f);
        n.VelocityWorld = M19SleeveMath.Slide(n.VelocityWorld, tangent.normalized);
        return next;
    }
}
#endif
