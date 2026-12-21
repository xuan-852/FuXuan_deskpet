#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

namespace FuXuanPet.Core.M4
{
    // Optional palm and three finger rays for a small moving object. All
    // landmarks are observed after pose commit, in the same space as the wrist.
    public readonly struct M21Hand
    {
        public readonly Vector3 Knuckle, Index, Middle, Little;
        public readonly float Width;
        public bool Active => Width>0;

        public M21Hand(Vector3 wrist,Vector3 knuckle,Vector3 index,Vector3 middle,Vector3 little)
        {
            Knuckle=knuckle; Index=index; Middle=middle; Little=little;
            float span=(knuckle-wrist).magnitude;
            bool valid=span>.018f && span<.15f && (index-knuckle).sqrMagnitude<.0324f &&
                (middle-knuckle).sqrMagnitude<.0324f && (little-knuckle).sqrMagnitude<.0324f;
            Width=valid ? Mathf.Clamp(.41f*span,.013f,.034f) : 0;
        }

        public Vector3 End(int i) => i==1 ? Knuckle : i==2 ? Index : i==3 ? Middle : Little;
        public float Radius(int i) => i==1 ? Width : Width*.40f;
        public float Travel(M21Hand next)
        {
            if(!Active || !next.Active) return 0;
            float path=0;
            for(int i=1;i<=4;i++) path=Mathf.Max(path,(next.End(i)-End(i)).sqrMagnitude);
            return Mathf.Sqrt(path);
        }

        public static bool Intended(M18Plan p,int side,int segment) =>
            p.Focus==M18Focus.Object && p.Reach>0 && segment>0 && side!=0 &&
            (side==p.Side || p.Pair>0);

        public static M21Hand Read(Animator rig,Vector3 origin,Vector3 wrist,bool left)
        {
            Transform k=rig.GetBoneTransform(left ? H.LeftMiddleProximal : H.RightMiddleProximal);
            Transform i=rig.GetBoneTransform(left ? H.LeftIndexDistal : H.RightIndexDistal);
            Transform m=rig.GetBoneTransform(left ? H.LeftMiddleDistal : H.RightMiddleDistal);
            Transform p=rig.GetBoneTransform(left ? H.LeftLittleDistal : H.RightLittleDistal);
            if(k==null || i==null || m==null || p==null) return default;
            Vector3 Tip(Transform joint)
            {
                Vector3 pos=joint.position;
                return pos-origin+.55f*(pos-joint.parent.position);
            }
            return new M21Hand(wrist,k.position-origin,Tip(i),Tip(m),Tip(p));
        }
    }

    // Sensor coordinates are chest relative. The last wrist direction
    // may be hanging down, so use the shoulder-to-goal ray for prediction.
    // Measure the error with the actual knuckle after the next pose commit.
    public readonly struct M21ReachOrigin
    {
        const float Patch=.72f;
        readonly Vector3 shoulder,centre;
        readonly float length;
        public M21ReachOrigin(Vector3 arm,Vector3 wrist,Vector3 knuckle)
        {
            shoulder=arm;
            centre=Vector3.Lerp(wrist,knuckle,Patch);
            float span=Vector3.Distance(knuckle,wrist);
            length=span>.018f && span<.15f && arm.sqrMagnitude<1f && knuckle.sqrMagnitude<2.25f ?
                span : 0;
        }
        public Vector3 CentreOr(Vector3 wrist) => length>0 ? centre : wrist;
        public Vector3 WristGoal(Vector3 aim)
        {
            if(length<=0) return aim;
            Vector3 ray=aim-shoulder;
            // Aim inside the palm to leave room for the approaching fingers.
            return aim-ray.normalized*Mathf.Min(Patch*length,ray.magnitude*.35f);
        }
    }

    // Give the existing synergy solver a local support plane as the fingers
    // approach the inset. This layer supplies no joint rotations or IK target.
    public sealed class M21Proximity : IPoseLayer
    {
        public int Order => 9;
        public Func<bool> CanTouch;
        public Vector3 Centre;
        public float LeftWeight { get; private set; }
        public float RightWeight { get; private set; }

        public static PoseFrame.HandSupport Surface(Vector3 wrist,Vector3 knuckle,Vector3 center)
        {
            float length=Vector3.Distance(wrist,knuckle);
            Vector3 outward=knuckle-center;
            float gap=outward.magnitude-M18Star.CoreRadius;
            if(length<.018f || length>.15f || !(gap<1.55f*length) || outward.sqrMagnitude<1e-8f)
                return default;
            Vector3 normal=outward.normalized;
            float weight=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.44f,1.55f,gap/length));
            return new PoseFrame.HandSupport(wrist,center+normal*M18Star.CoreRadius,normal,weight);
        }

        public void ApplyPose(PoseFrame frame)
        {
            LeftWeight=RightWeight=0;
            if(CanTouch==null || !CanTouch()) return;
            float Offer(bool left,H wrist,H knuckle)
            {
                if(!frame.HasBone(wrist) || !frame.HasBone(knuckle) ||
                    (left ? frame.LeftHandSupport : frame.RightHandSupport).Weight>0) return 0;
                var support=Surface(frame.WorldMatrix(wrist).GetColumn(3),frame.WorldMatrix(knuckle).GetColumn(3),Centre);
                if(support.Weight>0) frame.SetHandSupport(left,support);
                return support.Weight;
            }
            LeftWeight=Offer(true,H.LeftHand,H.LeftMiddleProximal);
            RightWeight=Offer(false,H.RightHand,H.RightMiddleProximal);
        }
    }
}
#endif
