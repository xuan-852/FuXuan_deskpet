using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Presentation pass after retargeting, submitted atomically by BodyPoseCommit.</summary>
internal sealed class RelaxedHandLayer : IPoseLayer
{
    private readonly Side[] _sides;
    public int Order => 90;
    public bool Active { get; set; }
    public float Weight { get; set; } = 1f;
    public int FingerBones { get; }
    public int AppliedFrames { get; private set; }
    public float MaxRawSwing { get; private set; }
    public float MaxFinalSwing { get; private set; }
    public float MaxSharedTwist { get; private set; }

    private struct Finger
    {
        public HumanBodyBones bone;
        public Quaternion curl;
    }

    private sealed class Side
    {
        public HumanBodyBones forearm,wrist;
        public Quaternion authored,neutral;
        public Vector3 aimInWrist,aimInForearm;
        public Finger[] fingers;
    }

    public RelaxedHandLayer(Animator avatar)
    {
        _sides=new[]{Bind(avatar,true),Bind(avatar,false)};
        foreach(var side in _sides) if(side!=null) FingerBones+=side.fingers.Length;
    }

    private static Side Bind(Animator rig,bool left)
    {
        string prefix=left ? "Left" : "Right";
        HumanBodyBones Id(string name)=>(HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),prefix+name);
        Transform Bone(string name)=>rig.GetBoneTransform(Id(name));
        var wrist=Bone("Hand");
        var lower=Bone("LowerArm");
        var middle=Bone("MiddleProximal");
        var index=Bone("IndexProximal");
        var little=Bone("LittleProximal");
        if(wrist==null || lower==null || middle==null || index==null || little==null) return null;
        var palm=(middle.position-wrist.position).normalized;
        var fore=(wrist.position-lower.position).normalized;
        var inward=Vector3.Cross(palm,index.position-little.position).normalized*(left ? -1f : 1f);
        var worldZero=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(palm,fore),8f);
        var invLower=Quaternion.Inverse(lower.rotation);
        var fingers=new List<Finger>(15);
        string[] names={"Thumb","Index","Middle","Ring","Little"};
        string[] parts={"Proximal","Intermediate","Distal"};
        for(int i=0;i<names.Length;i++)
        {
            var a=Bone(names[i]+parts[0]);
            var b=Bone(names[i]+parts[1]);
            if(a==null || b==null) continue;
            var hinge=Vector3.Cross(b.position-a.position,inward).normalized;
            // Subtle MCP/PIP flexion, with less at the fingertip and thumb.
            for(int j=0;j<parts.Length;j++)
            {
                var id=Id(names[i]+parts[j]);
                var joint=rig.GetBoneTransform(id);
                if(joint==null) continue;
                float amount=i==0 ? (j==0 ? 3f : 1.5f) :
                    (4.5f+.85f*i)*(j==0 ? .75f : j==1 ? 1f : .35f);
                fingers.Add(new Finger{bone=id,curl=Quaternion.AngleAxis(amount,
                    Quaternion.Inverse(joint.rotation)*hinge)});
            }
        }
        return new Side { forearm=Id("LowerArm"),wrist=Id("Hand"),
            authored=invLower*wrist.rotation,neutral=invLower*worldZero*wrist.rotation,
            aimInWrist=Quaternion.Inverse(wrist.rotation)*palm,aimInForearm=invLower*fore,
            fingers=fingers.ToArray() };
    }

    public void ApplyPose(PoseFrame frame)
    {
        // Only apply when L2 realtime retargeting owns the pose; grasp/support layers keep ownership of loaded hands.
        float weight = Mathf.Clamp01(Weight);
        if(!Active || weight <= 0.001f || !frame.HasRootPose) return;
        bool appliedAny = false;
        for(int i=0;i<_sides.Length;i++)
        {
            var side=_sides[i];
            if(side==null || (i==0 ? frame.LeftHandSupport.Weight : frame.RightHandSupport.Weight)>.05f) continue;
            var fore=frame.WorldRotation(side.forearm);
            var wrist=frame.WorldRotation(side.wrist);
            var delta=Quaternion.Inverse(side.authored)*Quaternion.Inverse(fore)*wrist;
            Vector3 axis=side.aimInWrist;
            float projected=Vector3.Dot(new Vector3(delta.x,delta.y,delta.z),axis);
            float roll=Mathf.DeltaAngle(0f,2f*Mathf.Atan2(projected,delta.w)*Mathf.Rad2Deg);
            var swing=delta*Quaternion.Inverse(Quaternion.AngleAxis(roll,axis));
            float angle=Quaternion.Angle(Quaternion.identity,swing);
            float limited=SoftLimit(angle,24f,42f);
            float share=SoftLimit(Mathf.Abs(roll)*.32f,12f,22f)*Mathf.Sign(roll);
            float kept=SoftLimit(Mathf.Abs(roll-share),28f,48f)*Mathf.Sign(roll);
            var foreRoll=Quaternion.AngleAxis(share * weight,side.aimInForearm);
            frame.SetRotation(side.forearm,frame.GetRotation(side.forearm)*foreRoll);
            var desired=fore*foreRoll*side.neutral*Quaternion.Slerp(Quaternion.identity,swing,
                angle > .001f ? limited/angle : 1f)*Quaternion.AngleAxis(kept,axis);
            var targetWristLocal = frame.GetRotation(side.wrist)*
                Quaternion.Inverse(frame.WorldRotation(side.wrist))*desired;
            frame.SetRotation(side.wrist, Quaternion.Slerp(frame.GetRotation(side.wrist), targetWristLocal, weight));
            foreach(var finger in side.fingers)
            {
                var cur = frame.GetRotation(finger.bone);
                frame.SetRotation(finger.bone, cur * Quaternion.Slerp(Quaternion.identity, finger.curl, weight));
            }
            MaxRawSwing=Mathf.Max(MaxRawSwing,angle);
            MaxFinalSwing=Mathf.Max(MaxFinalSwing,limited);
            MaxSharedTwist=Mathf.Max(MaxSharedTwist,Mathf.Abs(share));
            appliedAny = true;
        }
        if (appliedAny) AppliedFrames++;
    }

    private static float SoftLimit(float angle,float knee,float ceiling) =>
        angle<=knee ? angle : ceiling-(ceiling-knee)*Mathf.Exp(-(angle-knee)/(ceiling-knee));
}
