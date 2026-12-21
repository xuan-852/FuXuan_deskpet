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
    public sealed class M21Garment : IPoseLayer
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
            float depth=0;
            foreach(var sample in section)
            {
                Vector3 p=sample.Position;
                float dy=Mathf.Abs(p.y-y);
                float zone=(sample.Surface==Kind.Trim ? .035f : .060f)*scale;
                if (dy>zone+.09f*scale) continue;
                float d=Vector3.Dot(p,normal);
                if (d<=0) continue;
                float gap=(sample.Surface==Kind.Body ? .009f :
                    sample.Surface==Kind.Trim ? .005f : -.004f)*scale;
                float limit=(d+gap)*Mathf.SmoothStep(1,0,(dy-zone)/(.09f*scale));
                depth=Mathf.Max(depth,limit);
            }
            return depth;
        }

        sealed class Arm
        {
            internal readonly H Upper, Wrist;
            internal readonly Vector3[] Hull;
            internal readonly Vector3 Centre;
            internal ArmContact Contact;
            public Arm(H upper,H wrist,List<Vector3> points)
            {
                Upper=upper; Wrist=wrist;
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
                    Kind kind=OfficialSlot(slot);
                    if(kind==Kind.Ignore && slot!="上半身") continue;
                    foreach(int id in new HashSet<int>(mesh.GetTriangles(j)))
                    {
                        Vector3 p=space.MultiplyPoint3x4(points[id]);
                        if(kind==Kind.Ignore)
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
                            continue;
                        }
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
            finally { UnityEngine.Object.Destroy(mesh); }
        }

        // Upper envelope of the head in the calibration pose, including ornaments.
        public float CrownHeight { get; private set; }
        public int Order => 11;
        public Func<bool> IsActive;
        public Action<string> Diagnostic;

        public void ResetContact()
        {
            foreach (Arm arm in arms) arm.Contact.Reset();
        }

        public void ApplyPose(PoseFrame pose)
        {
            if (IsActive==null || !IsActive()) return;
            Project(pose,Mathf.Min(.08f,Time.deltaTime));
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

        public void Project(PoseFrame pose,float dt)
        {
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
                if(correction.sqrMagnitude<1e-9f) continue;
                Vector3 ray=centre-(Vector3)pose.WorldMatrix(arm.Upper).GetColumn(3);
                float angle=Reach(ray,basis*correction,out Vector3 axis);
                if(angle>0) pose.AddWorldRotation(arm.Upper,axis,angle);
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
