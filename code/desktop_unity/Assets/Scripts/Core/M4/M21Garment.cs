#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

namespace FuXuanPet.Core.M4
{
    // Fit once in the same rest pose as the retargeter. A plane bounds the
    // local section of the outfit nearest the approaching palm. The network
    // owns the elbow bend, arm pose, and timing; only resolve penetration.
    public sealed partial class M21Garment : IPoseLayer
    {
        public enum Kind { Ignore, Body, Cloth, Trim }
        public static Kind OfficialSlot(string material)
        {
            switch(material)
            {
                case "足": return Kind.Body;
                case "下裙": case "裙下擺": return Kind.Cloth;
                case "裙飾1": case "裙飾2": case "裙飾穗": return Kind.Trim;
                default: return Kind.Ignore;
            }
        }

        public readonly struct Point
        {
            public readonly Vector3 Position;
            public readonly Kind Surface;
            public Point(Vector3 p,Kind kind) { Position=p; Surface=kind; }
        }

        // The normal belongs to the moving body frame. A soft panel can
        // give a little, but never beyond a harder surface underneath.
        public static float Support(Point[] section, Vector3 normal, float y, float scale)
        {
            float depth = 0;
            foreach (var sample in section)
                if (TryLimit(sample,normal,y,scale,out float limit))
                    depth = Mathf.Max(depth,limit);
            return depth;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        static bool TryLimit(Point sample, Vector3 normal, float y, float scale, out float limit)
        {
            limit = 0;
            Vector3 p=sample.Position;
            float dy=Mathf.Abs(p.y-y);
            float zone=(sample.Surface==Kind.Trim ? .035f : .060f)*scale;
            if (dy>zone+.09f*scale) return false;
            float d=Vector3.Dot(p,normal);
            if (d<=0) return false;
            float gap=(sample.Surface==Kind.Body ? .009f :
                sample.Surface==Kind.Trim ? .005f : -.004f)*scale;
            limit=(d+gap)*Mathf.SmoothStep(1,0,(dy-zone)/(.09f*scale));
            return true;
        }

        public static float Support(Point[] section, Vector3 normal, float y, float scale, R32Garment.Band band)
        {
            if (!band.Valid) return Support(section,normal,y,scale);
            float depth = 0;
            foreach (var sample in section)
            {
                if (!TryLimit(sample,normal,y,scale,out float limit)) continue;
                // Body is a hard bound even for a tangentially remote point.
                if (sample.Surface==Kind.Cloth || sample.Surface==Kind.Trim)
                    limit*=band.Influence(sample.Position,normal,scale);
                depth=Mathf.Max(depth,limit);
            }
            return depth;
        }

        sealed class Arm
        {
            internal readonly H Upper, Wrist;
            internal readonly Vector3[] Hull;
            internal readonly List<Vector3> Palm;
            internal readonly Vector3 Centre;
            internal ArmContact Contact;
            internal float Recovery;
            public Arm(H upper,H wrist,List<Vector3> points)
            {
                Upper=upper; Wrist=wrist; Palm=points;
                Vector3 sum=default;
                foreach(var p in points) sum+=p;
                Centre=sum/points.Count;
                var hull=new HashSet<Vector3>();
                for(int i=-1;i<=1;i++) for(int j=-1;j<=1;j++) for(int k=-1;k<=1;k++)
                {
                    if (i==0 && j==0 && k==0) continue;
                    Vector3 n=new Vector3(i,j,k), best=default;
                    float support=float.MinValue;
                    foreach(var p in points)
                        if (Vector3.Dot(p,n)>support) { best=p; support=Vector3.Dot(p,n); }
                    hull.Add(best);
                }
                Hull=new Vector3[hull.Count];
                hull.CopyTo(Hull);
            }
        }

        // Read only garment and hand vertices selected by the fit. At
        // ApplyPose, the Transform hierarchy still holds the last committed
        // pose and its solved cloth. Express that measurement around the
        // previous hips, so a turn or window translation cannot add pressure.
        sealed class DrapedSection
        {
            readonly Transform root, hips, left, right;
            readonly Transform[] bones;
            readonly Matrix4x4[] bind, skin;
            readonly int[] used;
            readonly Vector3[] vertices;
            readonly BoneWeight[] weights;
            public readonly Vector3[] Panel, Left, Right;

            public DrapedSection(Animator rig, SkinnedMeshRenderer renderer, Vector3[] fitted, List<int> ids, List<int>[] hands)
            {
                root=rig.transform;
                hips=rig.GetBoneTransform(H.Hips);
                left=rig.GetBoneTransform(H.LeftUpperLeg);
                right=rig.GetBoneTransform(H.RightUpperLeg);
                bones=renderer.bones;
                // The player deliberately has Read/Write off. Reuse the
                // calibration bake and record each bone's transform there.
                bind=new Matrix4x4[bones.Length];
                skin=new Matrix4x4[bones.Length];
                var w=renderer.sharedMesh.boneWeights;
                var active=new HashSet<int>();
                Panel=new Vector3[ids.Count];
                Left=new Vector3[hands[0].Count];
                Right=new Vector3[hands[1].Count];
                ids.AddRange(hands[0]);
                ids.AddRange(hands[1]);
                vertices=new Vector3[ids.Count];
                weights=new BoneWeight[ids.Count];
                for(int i=0;i<ids.Count;i++)
                {
                    vertices[i]=fitted[ids[i]];
                    var b=weights[i]=w[ids[i]];
                    if(b.weight0>0) active.Add(b.boneIndex0);
                    if(b.weight1>0) active.Add(b.boneIndex1);
                    if(b.weight2>0) active.Add(b.boneIndex2);
                    if(b.weight3>0) active.Add(b.boneIndex3);
                }
                used=new int[active.Count];
                active.CopyTo(used);
                foreach(int j in used)
                {
                    if(j<0 || j>=bones.Length || bones[j]==null)
                        throw new ArgumentException("Invalid garment skin binding");
                    bind[j]=bones[j].worldToLocalMatrix*renderer.transform.localToWorldMatrix;
                }
            }

            public void Read(Quaternion inverseRest)
            {
                Vector3 origin=(left.position+right.position)*.5f;
                var local=Matrix4x4.TRS(origin,hips.rotation*inverseRest,root.lossyScale).inverse;
                foreach(int j in used)
                    skin[j]=local*bones[j].localToWorldMatrix*bind[j];
                for(int i=0;i<vertices.Length;i++)
                {
                    Vector3 v=vertices[i], p=default;
                    var b=weights[i];
                    if(b.weight0>0) p+=skin[b.boneIndex0].MultiplyPoint3x4(v)*b.weight0;
                    if(b.weight1>0) p+=skin[b.boneIndex1].MultiplyPoint3x4(v)*b.weight1;
                    if(b.weight2>0) p+=skin[b.boneIndex2].MultiplyPoint3x4(v)*b.weight2;
                    if(b.weight3>0) p+=skin[b.boneIndex3].MultiplyPoint3x4(v)*b.weight3;
                    int k=i-Panel.Length;
                    if(k<0) Panel[i]=p;
                    else if(k<Left.Length) Left[k]=p;
                    else Right[k-Left.Length]=p;
                }
            }
        }

        // Local signed separation along the previous approach direction.
        // Reject cloth beside the fingers (including far-side ornaments).
        // Only pairs near the most inward hand sample can raise the result.
        public static float DrapePressure(Vector3[] panel, Vector3[] hand, Vector3 n, float scale)
        {
            float low=float.PositiveInfinity, top=float.NegativeInfinity;
            float inward=float.PositiveInfinity;
            foreach(var p in hand)
            {
                inward=Mathf.Min(inward,Vector3.Dot(p,n));
                low=Mathf.Min(low,p.y);
                top=Mathf.Max(top,p.y);
            }
            // Sparse skirt vertices can straddle a finger by 10–15 mm.
            // Test a neighbourhood, with a smooth loss at its boundary.
            float radius=.024f*scale, r2=radius*radius;
            float best=-.008f*scale;
            foreach(var h in panel)
            {
                if(h.y<low-radius || h.y>top+radius || Vector3.Dot(h,n)-inward<=best) continue;
                foreach(var p in hand)
                {
                    float y=h.y-p.y;
                    if(y>radius || y< -radius) continue;
                    Vector3 ray=h-p;
                    float gap=Vector3.Dot(ray,n);
                    if(gap<=best) continue;
                    float d2=Mathf.Max(0,ray.sqrMagnitude-gap*gap);
                    if(d2>=r2) continue;
                    // Round off the edge of a sample, rather than giving it
                    // the same authority as material directly under a finger.
                    float pressure=Mathf.Min(.014f*scale,gap)-.022f*scale*(d2/r2);
                    best=Mathf.Max(best,pressure);
                }
            }
            // Leave a 3 mm allowance for the fabric between samples.
            return best+.003f*scale;
        }

        // Integrate residual error, not the signed distance to the bind
        // pose. Limit both speed and total correction. Release as soon as
        // the hand has its own motion away from this surface.
        public static float Yield(float previous,float pressure,float dt,float scale)
        {
            // As the drape oscillates near a finger, retain the last
            // separation across small reversals rather than following it.
            float slack=.0006f*scale;
            float error=pressure-Mathf.Clamp(pressure,-slack,slack);
            float tau=error>0 ? .058f : .21f;
            float step=Mathf.Clamp(error*(1-Mathf.Exp(-dt/tau)),-.018f*dt*scale,.14f*dt*scale);
            return Mathf.Clamp(previous+step,0,.02f*scale);
        }

        // All transient arm state lives here so a handoff can forget the
        // previous surface without rebuilding the calibrated mesh hull.
        public struct ArmContact
        {
            Vector3 previous;
            bool valid;
            public float Yielded { get; private set; }
            internal Vector3 Applied => previous;
            public void Reset() => this = default;

            public Vector3 Resolve(Vector3 n,float raw,float support,Vector3[] panel,Vector3[] fingers,
                float dt,float scale,out float need)
            {
                Vector3 last=previous.normalized;
                if(raw>0 && support>0 && Vector3.Dot(last,n)>.8f)
                    Yielded=Yield(Yielded,DrapePressure(panel,fingers,last,scale),dt,scale);
                else Yielded=0;
                need=Mathf.Clamp(raw+Yielded,0,.15f*scale);
                Vector3 correction=n*Mathf.Max(0,need-.001f*scale);
                if(valid)
                {
                    // Ease release more slowly to avoid a pop on withdrawal.
                    float tau=correction.sqrMagnitude>previous.sqrMagnitude ? .019f : .046f;
                    correction=Vector3.Lerp(previous,correction,1-Mathf.Exp(-dt/tau));
                }
                valid=true;
                previous=correction;
                return correction;
            }
        }

        DrapedSection drape;
        readonly Point[] section;
        readonly Arm[] arms;
        readonly float scale;
        readonly Quaternion inverseRest;
        M21Garment(Point[] points, Arm left, Arm right, float size, Quaternion rest)
        {
            section=points; arms=new[]{left,right}; scale=size; inverseRest=Quaternion.Inverse(rest);
        }

        public static M21Garment Fit(Animator rig)
        {
            if (!rig || !rig.isHuman) return null;
            var slots = rig.GetComponentInParent<CompanionBody>()?.Assets?.Mapping;
            return Fit(rig, slots);
        }

        internal static Kind ResolveSlot(string name, CharacterBodyAssets.Slots map)
        {
            if (map == null) return OfficialSlot(name);
            if (Array.IndexOf(map.clothSlots, name) >= 0) return Kind.Cloth;
            if (Array.IndexOf(map.trimSlots, name) >= 0) return Kind.Trim;
            if (Array.IndexOf(map.bodySlots, name) >= 0) return Kind.Body;
            return Kind.Ignore;
        }

        internal static M21Garment Fit(Animator rig, CharacterBodyAssets.Slots map)
        {
            var renderer=rig.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (renderer==null) return null;
            Transform root=rig.transform;
            Vector3 Joint(H bone) => root.InverseTransformPoint(rig.GetBoneTransform(bone).position);
            Vector3 origin=(Joint(H.LeftUpperLeg)+Joint(H.RightUpperLeg))*.5f;
            var hands=new[]{rig.GetBoneTransform(H.LeftHand),rig.GetBoneTransform(H.RightHand)};
            float size=Vector3.Distance(Joint(H.LeftUpperLeg),Joint(H.LeftFoot))/.72f;
            if (size<.1f || size>5f) return null;
            var mesh=new Mesh { hideFlags=HideFlags.HideAndDontSave };
            try
            {
                renderer.BakeMesh(mesh);
                var points=mesh.vertices;
                var slots=renderer.sharedMaterials;
                var space=root.worldToLocalMatrix*renderer.localToWorldMatrix;
                var envelope=new List<Point>();
                var moving=new List<int>();
                var fingerIds=new[]{new List<int>(),new List<int>()};
                var head=rig.GetBoneTransform(H.Head);
                float height=0;
                if (head!=null)
                {
                    foreach(Vector3 vertex in points)
                    {
                        Vector3 d=renderer.transform.TransformPoint(vertex)-head.position;
                        if(d.x*d.x+d.z*d.z<.09f*size*size)
                            height=Mathf.Max(height,d.y);
                    }
                }
                var palm=new[]{new List<Vector3>(),new List<Vector3>()};
                for(int j=0;j<Math.Min(mesh.subMeshCount,slots.Length);j++)
                {
                    if(slots[j]==null) continue;
                    string slot=slots[j].name.Replace(" (Instance)","");
                    Kind kind=ResolveSlot(slot, map);
                    bool isHand = map == null ? slot == "上半身" : map.Palm(slot);
                    if(kind==Kind.Ignore && !isHand) continue;
                    foreach(int id in new HashSet<int>(mesh.GetTriangles(j)))
                    {
                        Vector3 p=space.MultiplyPoint3x4(points[id]);
                        if(isHand)
                        {
                            for(int i=0;i<2;i++)
                            {
                                Vector3 wrist=root.InverseTransformPoint(hands[i].position);
                                Vector3 delta=p-wrist;
                                if (delta.sqrMagnitude<.17f*.17f*size*size &&
                                    (p.x-wrist.x)*Mathf.Sign(wrist.x)>-.008f*size)
                                {
                                    palm[i].Add(hands[i].InverseTransformPoint(root.TransformPoint(p)));
                                    fingerIds[i].Add(id);
                                }
                            }
                        }
                        // A single skin material may cover both the fingers and the thigh.
                        if (kind == Kind.Ignore) continue;
                        p-=origin;
                        if (p.y<-.29f*size || p.y>.18f*size) continue;
                        envelope.Add(new Point(p,kind));
                        if(kind==Kind.Cloth || kind==Kind.Trim) moving.Add(id);
                    }
                }
                if (envelope.Count==0 || palm[0].Count<8 || palm[1].Count<8) return null;
                var rest=Quaternion.Inverse(root.rotation)*rig.GetBoneTransform(H.Hips).rotation;
                return new M21Garment(envelope.ToArray(),
                    new Arm(H.LeftUpperArm,H.LeftHand,palm[0]),
                    new Arm(H.RightUpperArm,H.RightHand,palm[1]),size,rest)
                    { CrownHeight=Mathf.Clamp(height,.135f,.35f*size),
                      drape=new DrapedSection(rig,renderer,points,moving,fingerIds) };
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                else UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        // Upper envelope of the head in the calibration pose, including ornaments.
        public float CrownHeight { get; private set; }
        public int Order => 11;
        public Func<bool> IsActive;
        public Action<string> Diagnostic;
        internal Action<PoseFrame, bool> ObserveProjection;
        internal Func<float> Stride;
        Point[] handBody;
        R32Garment.Corridor corridor;
        bool HandRelief => handBody != null;
        internal void ConfigureArm(bool wrist, bool outside)
        {
            handBody = wrist ? Array.FindAll(section,p => p.Surface==Kind.Body) : null;
            corridor = wrist || outside ? new R32Garment.Corridor() : null;
        }
        internal Vector3 Forward;
        internal Func<bool, R32Garment.Arm, R32Garment.Arm, bool> ClearSleeve;
        internal R32Garment.Choice LeftTrial, RightTrial;
        internal Vector2 LeftWristChange, RightWristChange;

        public void ResetContact()
        {
            foreach (Arm arm in arms) { arm.Contact.Reset(); arm.Recovery = 0; }
        }

        public void ApplyPose(PoseFrame pose)
        {
            if (IsActive==null || !IsActive()) return;
            ObserveProjection?.Invoke(pose, false);
            Project(pose,Mathf.Min(.08f,Time.deltaTime));
            ObserveProjection?.Invoke(pose, true);
        }

        static Vector3 LocalCentre(PoseFrame pose) =>
            ((Vector3)pose.WorldMatrix(H.LeftUpperLeg).GetColumn(3)+
             (Vector3)pose.WorldMatrix(H.RightUpperLeg).GetColumn(3))*.5f;

        // Preserve both segment lengths and the source elbow bend. The
        // component along the separating normal follows a circle, not a line.
        public static float Reach(Vector3 ray, Vector3 offset, out Vector3 axis)
        {
            axis=Vector3.Cross(ray,offset).normalized;
            float length=ray.magnitude;
            if(length<1e-5f || axis.sqrMagnitude<.5f) return 0;
            float x=Vector3.Dot(ray,offset.normalized);
            float from=Mathf.Acos(Mathf.Clamp(x/length,-1,1));
            float to=Mathf.Acos(Mathf.Clamp((x+offset.magnitude)/length,-1,1));
            return Mathf.Clamp((from-to)*Mathf.Rad2Deg,0,18);
        }

        public static Vector3 ClosestNormal(Vector3 radial,Vector3 tangent,float centre,float plus,float minus,float scale)
        {
            // Three samples, thirty degrees apart. Regularization keeps a flat
            // or nearly symmetric envelope from alternating between normals.
            float curvature=Mathf.Max(0,plus+minus-2*centre);
            float shift=Mathf.Clamp(.5f*(minus-plus)/(curvature+.014f*scale),-1,1);
            float phase=shift*Mathf.PI/12f;
            return Mathf.Cos(phase)*radial+Mathf.Sin(phase)*tangent;
        }

        // Keep the measured contact normal. An inward fingertip can provide
        // some of the clearance through the wrist before the entire arm needs
        // to rotate forward. All candidates start from the same source pose.
        R32Garment.Choice ShareContact(bool left, Arm arm, Matrix4x4 hand, Vector3 origin,
            Quaternion basis, Vector3 normal, Vector3 side, Vector3 forward, Vector3 shoulder,
            R32Garment.Arm source, R32Garment.Arm original, Quaternion solved, Vector3 axis,
            float previous, float travel, float dt, ref float angle, out Vector3 handAxis)
        {
            handAxis = default;
            Vector3 face = basis*normal;
            Vector3 wrist = source.Wrist;
            float nearest = float.PositiveInfinity;
            Vector3 lead = default;
            foreach (Vector3 vertex in arm.Hull)
            {
                Vector3 ray = hand.MultiplyPoint3x4(vertex)-wrist;
                float depth = Vector3.Dot(ray,face);
                if (depth < nearest) { nearest = depth; lead = ray; }
            }
            float roll = R32Garment.HandRelief(source,side,face,-nearest,travel,previous,dt,out Vector3 pivot);
            if (!(roll > .01f && arm.Contact.Yielded <= .001f*scale)) return R32Garment.Choice.Plane;
            float length = (source.Knuckle-wrist).magnitude;
            float lever = (source.Tip-shoulder).magnitude;
            if (!(length > .01f*scale && lever > .1f*scale)) return R32Garment.Choice.Plane;

            Quaternion inverse = Quaternion.Inverse(basis);
            void Measure(Quaternion upper, Quaternion bend,
                out R32Garment.Band palm, out R32Garment.Band fingers)
            {
                palm = fingers = default;
                foreach (Vector3 p in arm.Palm)
                {
                    Vector3 ray = hand.MultiplyPoint3x4(p)-wrist;
                    Vector3 sample = inverse*(shoulder-origin+upper*(wrist-shoulder+bend*ray));
                    if (ray.sqrMagnitude < length*length) palm.Include(sample,normal);
                    else fingers.Include(sample,normal);
                }
            }
            Measure(solved,Quaternion.identity,out var oldPalm,out var oldFingers);
            var reason = R32Garment.Choice.Plane;
            for (int attempt=0; attempt<2 && roll > .01f; ++attempt,roll*=.5f)
            {
                var bend = Quaternion.AngleAxis(roll,pivot);
                float gain = Vector3.Dot(solved*(bend*lead-lead),face);
                if (!(gain > .0001f*scale)) break;
                // Spend only the extra depth earned by this particular finger.
                // Reserve lateral clearance at the palm and the whole forearm.
                Vector3 joint = source.Knuckle-wrist;
                float outside = .5f*Vector3.Dot(solved*(bend*joint-joint),side);
                Vector3 mid = (original.Wrist+original.Knuckle)*.5f;
                float slope = Vector3.Dot(Vector3.Cross(axis,mid-shoulder),side);
                float radians = gain/lever;
                if (slope > 0) radians = Mathf.Min(radians,(outside+.002f*scale)/slope);
                if (!(radians > 0)) break;
                float reduced = Mathf.Max(0,angle-.90f*radians*Mathf.Rad2Deg);
                if (reduced < .005f) reduced = 0;
                var upper = Quaternion.AngleAxis(reduced,axis);
                var bent = new R32Garment.Arm(source.Elbow,wrist,wrist+bend*joint,wrist+bend*(source.Tip-wrist));
                var candidate = bent.Rotate(shoulder,upper);
                if (!(Vector3.Dot(candidate.Wrist-source.Wrist,forward) >= 0 &&
                      R32Garment.PreservesReach(shoulder,original,candidate,side,forward) &&
                      R32Garment.KeepsHand(original,candidate,side,forward,scale)))
                {
                    reason = R32Garment.Choice.Spread;
                    continue;
                }
                Measure(upper,bend,out var palm,out var fingers);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (attempt == 0) InspectHand?.Invoke(left,original,candidate,solved,upper,bend);
#endif
                if (!R32Garment.KeepsMargin(oldPalm,palm,section,handBody,drape.Panel,normal,scale) ||
                    !R32Garment.KeepsMargin(oldFingers,fingers,section,handBody,drape.Panel,normal,scale) ||
                    !ClearPath(arm,hand,origin,basis,shoulder,solved,upper,bend))
                {
                    reason = R32Garment.Choice.Hand;
                    continue;
                }
                if (!ClearSleeve(left,original,candidate))
                {
                    reason = R32Garment.Choice.Sleeve;
                    continue;
                }
                if (ObserveProjection != null)
                {
                    Vector3 delta = candidate.Wrist-original.Wrist;
                    var change = new Vector2(Vector3.Dot(delta,forward),Vector3.Dot(delta,side));
                    if (left) LeftWristChange = change;
                    else RightWristChange = change;
                }
                arm.Recovery = roll;
                angle = reduced;
                handAxis = upper*pivot;
                return R32Garment.Choice.Accepted;
            }
            return reason;
        }

        bool ClearPath(Arm arm, Matrix4x4 hand, Vector3 origin, Quaternion basis,
            Vector3 shoulder, Quaternion solved, Quaternion next, Quaternion bend)
        {
            Quaternion inverse = Quaternion.Inverse(basis);
            Vector3 wrist = hand.GetColumn(3);
            foreach (var point in arm.Palm)
            {
                Vector3 original = hand.MultiplyPoint3x4(point);
                Vector3 after = wrist-shoulder+bend*(original-wrist);
                if (!((original-shoulder).sqrMagnitude <= scale*scale)) return false;
                if (!corridor.Keeps(inverse*(shoulder-origin+solved*(original-shoulder)),
                                    inverse*(shoulder-origin+next*after))) return false;
            }
            return true;
        }

        // Move the whole already-separated arm along its outside surface.
        // This rotation preserves each point's depth on the original plane.
        R32Garment.Choice Outside(bool left, Arm arm, Matrix4x4 hand, Vector3 origin, Quaternion basis,
            Vector3 normal, Vector3 side, Vector3 forward, Vector3 shoulder, Vector3 centre,
            R32Garment.Arm source, R32Garment.Arm original, Quaternion solved, float previous,
            float travel, float dt, ref float angle, ref Vector3 axis)
        {
            float arc = R32Garment.AlongSurface(shoulder,source,original,basis*normal,
                side,forward,previous,travel,dt,out var pivot);
            if (!(arc > .0001f)) return R32Garment.Choice.Plane;
            float length = original.Length(shoulder);
            // Bound the composition, not the two rotations individually.
            float k = Vector3.Dot(new Vector3(solved.x,solved.y,solved.z),pivot);
            float full = Mathf.Sqrt(solved.w*solved.w+k*k);
            float cone = Mathf.Cos(9*Mathf.Deg2Rad);
            if (!(full >= cone)) return R32Garment.Choice.Spread;
            float remaining = 2*(Mathf.Acos(Mathf.Clamp01(cone/full))-Mathf.Atan2(k,solved.w));
            arc = Mathf.Min(arc,.999f*remaining);
            Vector3 up = basis*Vector3.up;
            float Height(Quaternion q) => Vector3.Dot(shoulder-origin+q*(centre-shoulder),up);
            float limit = Support(section,normal,Height(solved),scale);
            var reason = R32Garment.Choice.Spread;
            for (int attempt=0; attempt<3 && arc > .0001f; ++attempt, arc*=.5f)
            {
                Quaternion q = Quaternion.AngleAxis(arc*Mathf.Rad2Deg,pivot)*solved;
                Vector3 vector = new Vector3(q.x,q.y,q.z);
                float total = 2*Mathf.Atan2(vector.magnitude,q.w)*Mathf.Rad2Deg;
                var candidate = source.Rotate(shoulder,q);
                Vector3 delta = candidate.Wrist-original.Wrist;
                Vector3 elbow = candidate.Elbow-original.Elbow;
                if (!(total > 0 && total <= 18 && Vector3.Dot(delta,forward) < 0 &&
                      Vector3.Dot(candidate.Wrist-source.Wrist,forward) >= 0 &&
                      Vector3.Dot(candidate.Wrist-shoulder,side) <= .32f*length &&
                      Vector3.Dot(candidate.Elbow-shoulder,side) <= .275f*length &&
                      Vector3.Dot(delta,side) >= 0 && Vector3.Dot(elbow,side) >= 0 &&
                      delta.y <= .02f*length && elbow.y <= .012f*length))
                {
                    reason = R32Garment.Choice.Spread;
                    continue;
                }
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (attempt == 0) InspectHand?.Invoke(left,original,candidate,solved,q,Quaternion.identity);
#endif
                if (!(Support(section,normal,Height(q),scale) <= limit+.000001f) ||
                    !ClearPath(arm,hand,origin,basis,shoulder,solved,q,Quaternion.identity))
                {
                    reason = R32Garment.Choice.Hand;
                    continue;
                }
                if (!ClearSleeve(left,original,candidate))
                {
                    reason = R32Garment.Choice.Sleeve;
                    continue;
                }
                if (ObserveProjection != null)
                {
                    var change = new Vector2(Vector3.Dot(delta,forward),Vector3.Dot(delta,side));
                    if (left) LeftWristChange = change;
                    else RightWristChange = change;
                }
                arm.Recovery = arc;
                angle = total;
                axis = vector.normalized;
                return R32Garment.Choice.Accepted;
            }
            return reason;
        }

        // Keep the original contact solve and its pressure memory. Only reduce
        // its angle about the same axis if a remote panel was setting the bound.
        R32Garment.Choice Trial(PoseFrame pose, Arm arm, float previous, Matrix4x4 hand,
            Vector3 origin, Quaternion basis, Vector3 centre, Vector3 normal, float travel,
            float dt, ref float angle, ref Vector3 axis, out Vector3 handAxis)
        {
            handAxis = default;
            bool left = arm.Wrist == H.LeftHand;
            H elbow = left ? H.LeftLowerArm : H.RightLowerArm;
            H knuckle = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
            H end = left ? H.LeftMiddleDistal : H.RightMiddleDistal;
            if (!pose.HasBone(elbow) || !pose.HasBone(knuckle) || !pose.HasBone(end))
                return R32Garment.Choice.Off;
            Vector3 shoulder = pose.WorldMatrix(arm.Upper).GetColumn(3);
            Vector3 side = basis*Vector3.Cross(Vector3.up,Forward), forward = basis*Forward;
            if (Vector3.Dot(shoulder-origin,side) < 0) side = -side;
            Vector3 baseFinger = pose.WorldMatrix(knuckle).GetColumn(3);
            Vector3 tip = pose.WorldMatrix(end).GetColumn(3);
            var chain = new R32Garment.Arm(pose.WorldMatrix(elbow).GetColumn(3),
                hand.GetColumn(3), baseFinger, tip+(tip-baseFinger)*.30f);
            Quaternion solved = Quaternion.AngleAxis(angle,axis);
            var original = chain.Rotate(shoulder,solved);
            Vector3 face = basis*normal;
            if (!(Vector3.Dot(face,forward) > 0 && Vector3.Dot(face,side) > .1f))
                return R32Garment.Choice.Plane;
            if (corridor != null && !corridor.Prepare(Quaternion.Inverse(basis)*(original.Wrist-origin),
                    normal,scale,section,drape.Panel)) return R32Garment.Choice.Hand;
            if (HandRelief)
                return ShareContact(left,arm,hand,origin,basis,normal,side,forward,shoulder,
                    chain,original,solved,axis,previous,travel,dt,ref angle,out handAxis);
            if (corridor != null)
                return Outside(left,arm,hand,origin,basis,normal,side,forward,shoulder,centre,
                    chain,original,solved,previous,travel,dt,ref angle,ref axis);
            Quaternion inverse = Quaternion.Inverse(basis);
            float radius = 0;
            float Height(Quaternion q) => (inverse*(shoulder-origin+q*(centre-shoulder))).y;
            void Include(ref R32Garment.Band band, Quaternion q)
            {
                // Retain every calibrated hand vertex, including non-extreme
                // fingers that can become the nearest point after rotation.
                foreach (Vector3 p in arm.Palm)
                {
                    Vector3 ray = hand.MultiplyPoint3x4(p)-shoulder;
                    radius = Mathf.Max(radius,ray.magnitude);
                    band.Include(inverse*(shoulder-origin+q*ray),normal);
                }
            }
            var start = new R32Garment.Band();
            Include(ref start,solved);
            if (!start.Valid || !(radius > .05f*scale)) return R32Garment.Choice.Hand;

            float y = Height(solved);
            float broad = Support(section,normal,y,scale);
            float local = Support(section,normal,y,scale,start);
            if (!(broad > local)) return R32Garment.Choice.Plane;
            // Existing pressure can only narrow the available corridor.
            float floor = Mathf.Max(local+arm.Contact.Yielded,start.DrapeLimit(drape.Panel,normal,scale));
            float distance = R32Garment.Recovery(broad,local,start.Near-floor,travel,previous,scale,dt);
            distance = Mathf.Min(distance,angle*Mathf.Deg2Rad*radius);
            var reason = R32Garment.Choice.Hand;
            for (int attempt=0; attempt<2 && distance > .0001f*scale; ++attempt, distance*=.5f)
            {
                float reduced = Mathf.Max(0,angle-distance*Mathf.Rad2Deg/radius);
                if (reduced < .005f) reduced = 0;
                Quaternion q = Quaternion.AngleAxis(reduced,axis);
                var candidate = chain.Rotate(shoulder,q);
                if (!(Vector3.Dot(candidate.Wrist-chain.Wrist,forward) >= 0 &&
                      R32Garment.PreservesReach(shoulder,original,candidate,side,forward)))
                {
                    reason = R32Garment.Choice.Spread;
                    continue;
                }
                // Widen to include both endpoints. Check the hand at its new
                // height against the calibrated section and the last solved
                // cloth before the independent sleeve/forearm capsule tests.
                var sweep = start;
                Include(ref sweep,q);
                float required = Mathf.Max(Support(section,normal,Height(q),scale,sweep)+arm.Contact.Yielded,
                    sweep.DrapeLimit(drape.Panel,normal,scale));
                if (!(sweep.Valid && sweep.Near >= Mathf.Max(required,floor)))
                {
                    reason = R32Garment.Choice.Hand;
                    continue;
                }
                if (!ClearSleeve(left,original,candidate))
                {
                    reason = R32Garment.Choice.Sleeve;
                    continue;
                }
                if (ObserveProjection != null)
                {
                    Vector3 delta = candidate.Wrist-original.Wrist;
                    var change = new Vector2(Vector3.Dot(delta,forward),Vector3.Dot(delta,side));
                    if (left) LeftWristChange = change;
                    else RightWristChange = change;
                }
                arm.Recovery = distance;
                angle = reduced;
                return R32Garment.Choice.Accepted;
            }
            return reason;
        }

        public void Project(PoseFrame pose,float dt)
        {
            bool trial = Stride != null;
            float travel = 0;
            if (trial)
            {
                LeftTrial = RightTrial = R32Garment.Choice.Off;
                LeftWristChange = RightWristChange = default;
                if (ClearSleeve != null && pose.LeftHandSupport.Weight == 0 && pose.RightHandSupport.Weight == 0)
                    travel = Stride();
            }
            drape.Read(inverseRest);
            Vector3 origin=LocalCentre(pose);
            Quaternion basis=pose.WorldRotation(H.Hips)*inverseRest;
            Quaternion inv=Quaternion.Inverse(basis);
            foreach(Arm arm in arms)
            {
                Matrix4x4 hand=pose.WorldMatrix(arm.Wrist);
                Vector3 centre=hand.MultiplyPoint3x4(arm.Centre);
                Vector3 local=inv*(centre-origin);
                Vector3 radial=new Vector3(local.x,0,local.z).normalized;
                // The closest face of a broad skirt is often in front of
                // the thigh. Blindly pushing sideways traps the fingers
                // between its trim and the hanging sleeve. Find the local
                // separating plane, interpolating across changes of face.
                float Need(Vector3 dir, out float nearPlane, out float supportPlane)
                {
                    supportPlane=Support(section,dir,local.y,scale);
                    Vector3 axisWorld=basis*dir;
                    nearPlane=float.MaxValue;
                    foreach(Vector3 p in arm.Hull)
                        nearPlane=Mathf.Min(nearPlane,Vector3.Dot(hand.MultiplyPoint3x4(p)-origin,axisWorld));
                    return supportPlane-nearPlane;
                }
                float raw=Need(radial,out float near,out float support);
                Vector3 n=radial;
                if (raw>0 && support>0)
                {
                    Vector3 tangent=new Vector3(-radial.z,0,radial.x);
                    Vector3 plus=.8660254f*radial+.5f*tangent;
                    Vector3 minus=.8660254f*radial-.5f*tangent;
                    float a=Need(plus,out _,out _), b=Need(minus,out _,out _);
                    n=ClosestNormal(radial,tangent,raw,a,b,scale);
                    raw=Need(n,out near,out support);
                }
                var fingers=arm.Wrist==H.LeftHand ? drape.Left : drape.Right;
                Vector3 correction=arm.Contact.Resolve(n,raw,support,drape.Panel,fingers,dt,scale,out float need);
                float extra=arm.Contact.Yielded;
                if(correction.sqrMagnitude<1e-9f)
                {
                    if (trial) arm.Recovery = 0;
                    continue;
                }
                Vector3 ray=centre-(Vector3)pose.WorldMatrix(arm.Upper).GetColumn(3);
                float angle=Reach(ray,basis*correction,out Vector3 axis);
                if (trial)
                {
                    float previous = arm.Recovery;
                    arm.Recovery = 0;
                    Vector3 handAxis = default;
                    if ((travel > 0 || travel == R32Garment.Releasing && previous > 0) &&
                        angle >= .005f && raw > 0 && support > 0)
                    {
                        var result = Trial(pose,arm,previous,hand,origin,basis,centre,n,travel,dt,
                            ref angle,ref axis,out handAxis);
                        if (arm.Wrist == H.LeftHand) LeftTrial = result;
                        else RightTrial = result;
                    }
                    if (angle>0) pose.AddWorldRotation(arm.Upper,axis,angle);
                    if (HandRelief && arm.Recovery > 0) pose.AddWorldRotation(arm.Wrist,handAxis,arm.Recovery);
                }
                else if (angle>0) pose.AddWorldRotation(arm.Upper,axis,angle);
                if (Diagnostic!=null && Time.frameCount%4==0)
                {
                    Vector3 moved=inv*(pose.WorldMatrix(arm.Wrist).MultiplyPoint3x4(arm.Centre)-origin);
                    Diagnostic(FormattableString.Invariant($"{Time.frameCount},{arm.Wrist},{local.x:F4},{local.y:F4},{local.z:F4},{near:F4},{support:F4},{need:F4},{angle:F3},{moved.x:F4},{moved.y:F4},{moved.z:F4},{extra:F5}"));
                }
            }
        }
    }
}
#endif
