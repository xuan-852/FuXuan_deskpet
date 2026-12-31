#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;
using H=UnityEngine.HumanBodyBones;

// Alternate arm writer for the same gaze, body and contact objectives.
// The arm that is not working stays in the carriage layer.
internal sealed class R44Gather : IPoseLayer
{
    [FxExport("pose.gather44")]
    static FxUnit Create()=>FxPose.Extra("pose.gather44","brush39",()=>new R44Gather());
    public int Order=>20;

    readonly R42Carriage carriage=new R42Carriage();
    readonly R40Gesture pen=new R40Gesture();
    readonly R44Arc arc=new R44Arc();
    readonly Quaternion[] last=new Quaternion[15];
    readonly Quaternion[] starting=new Quaternion[15];
    bool carried;
    int tick=-1;
    float poise, effort;
    Vector3 pad;
    Quaternion handWorld;
    static Vector3 P(PoseFrame f,H h)=>f.WorldMatrix(h).GetColumn(3);

    readonly struct Arm
    {
        internal readonly int Side;
        internal readonly H A,B,W,I,M,K;
        internal Arm(int side)
        {
            Side=side;
            A=side>0?H.LeftUpperArm:H.RightUpperArm;
            B=side>0?H.LeftLowerArm:H.RightLowerArm;
            W=side>0?H.LeftHand:H.RightHand;
            I=side>0?H.LeftIndexProximal:H.RightIndexProximal;
            M=side>0?H.LeftMiddleProximal:H.RightMiddleProximal;
            K=side>0?H.LeftLittleProximal:H.RightLittleProximal;
        }
        internal H Bone(int n)=>n==0?A:n==1?B:n==2?W:I+n-3;
        internal bool Complete(PoseFrame f)
        {
            for(int i=0;i<15;i++) if(!f.HasBone(Bone(i))) return false;
            return true;
        }
        internal Vector3 Digit(PoseFrame f)=>(P(f,M)-P(f,W)).normalized;
        internal Vector3 Normal(PoseFrame f)=>Vector3.Cross(Digit(f),P(f,I)-P(f,K)).normalized*(-Side);
        internal Vector3 Pad(PoseFrame f)
        {
            var end=P(f,I+2);
            return end+(end-P(f,I+1)).normalized*.013f;
        }
    }

    void Clear()
    {
        arc.Clear(); poise=effort=0; carried=false;
    }

    public void ApplyPose(PoseFrame f)
    {
        int now=Time.frameCount;
        var v=f.Study41;
        float dt=Time.unscaledDeltaTime;
        if(tick+1!=now) Clear();
        tick=now;
        if(v.Frame!=now || f.PoiseTick37!=now || !f.PoiseFree37 ||
            f.LeftHandSupport.Weight>0 || f.RightHandSupport.Weight>0 || !(dt>0))
        { Clear(); return; }
        if(v.Cast) { Clear(); pen.ApplyPose(f); return; }
        float step=Min(.06f,dt);
        poise=MoveTowards(poise,v.Ready?v.Engagement:0,step*1.55f);
        int requested=v.Free && v.Ready?v.Side:0;
        int side=arc.Side!=0?arc.Side:requested;
        // Keep a continuous folded-arm reference during the whole reach.
        // The shoulder and the supporting sleeve can continue responding.
        effort=Lerp(effort,requested!=0?1:0,1-Exp(-step/.23f));
        carriage.Shape(f,v.Local,poise,effort*.46f,side,step);
        if(side==0) return;
        var arm=new Arm(side);
        if(!arm.Complete(f)) { Clear(); return; }
        var shoulder=P(f,arm.A);
        float length=Vector3.Distance(shoulder,P(f,arm.B))+Vector3.Distance(P(f,arm.B),P(f,arm.W));
        var home=arm.Pad(f);
        var start=arc.Side!=0?pad:v.Moving.Live?v.Moving.Last:home;
        bool available=v.Ready && v.Free;
        if(arc.Returning && requested==arc.Side && available)
        {
            Return(f,arm);
            start=arm.Pad(f);
            for(int n=0;n<starting.Length;n++) starting[n]=f.GetRotation(arm.Bone(n));
        }
        arc.Step(requested,v.Goal,start,home,length,v.Moving.Live,v.Contact,step,
            v.Observing,available);
        f.Study41.Rejoined=arc.Rejoined;
        f.Study41.Returning=arc.Returning;
        f.Study41.Progress44=arc.Progress;
        if(arc.Side==0) { carried=false; return; }
        if(arc.Returning) { Return(f,arm);return; }
        if(arc.Start) carried=arc.Rejoined;
        if(carried)
        {
            // Blend out the residual curl while retaining the current
            // wrist and elbow as the new solve's starting geometry.
            for(int n=0;n<starting.Length;n++)
            {
                var joint=arm.Bone(n);
                var q=starting[n];
                if(n>=3) q=Quaternion.Slerp(q,f.GetRotation(joint),arc.Arrival);
                f.SetRotation(joint,q);
            }
        }
        var facing=Quaternion.Euler(0,v.Yaw,0);
        var forward=facing*Vector3.back;
        var outside=facing*Vector3.right*side;
        float ready=arc.Arrival;
        var baseHand=f.WorldMatrix(arm.W).rotation;
        var upper=f.GetRotation(arm.A);
        var lower=f.GetRotation(arm.B);
        var wrist=f.GetRotation(arm.W);
        var folded=P(f,arm.W);
        // Estimate a comfortable intermediate reach plane from the current
        // elbow. The wrist travels outside the other sleeve, below its goal.
        var from=P(f,arm.B)-shoulder;
        var pole0=Vector3.ProjectOnPlane(from,folded-shoulder).normalized;
        var pole1=(outside*.59f-Vector3.up*.93f-forward*.28f).normalized;
        var pole=Vector3.Slerp(pole0,pole1,R44Arc.Ease(arc.Progress*1.19f));
        float hold=arc.Gather;
        Fingers(f,arm);
        var direction=arm.Digit(f);
        var norm=arm.Normal(f);
        var offset=arm.Pad(f)-folded;
        var restFrame=Quaternion.LookRotation(direction,norm);
        var delta=arc.Point-shoulder;
        var open=Vector3.ProjectOnPlane(delta,Vector3.up).normalized;
        if(open.sqrMagnitude<.01f) open=forward;
        float rise=Clamp(delta.y/length,-.9f,.9f);
        // Shift load into the pad as the point yields, with the last two
        // fingers still following through when the elbow starts to lower.
        var line=(open+Vector3.up*(.045f+.47f*rise+.13f*hold*arc.Cup-.081f*hold*(1-arc.Cup))).normalized;
        var wish=Vector3.Lerp(-outside*.54f-forward*.24f+Vector3.up*(.48f-.17f*hold),
            Vector3.up-forward*.23f-outside*(.26f+.38f*hold),arc.Cup);
        var palm=Vector3.ProjectOnPlane(wish,line);
        if(palm.sqrMagnitude<.018f) palm=Vector3.up;
        var turn=Quaternion.LookRotation(line,palm)*Quaternion.Inverse(restFrame);
        var wristEnd=arc.Point-turn*offset;
        float size=Vector3.Distance(folded,wristEnd);
        float bow=4*ready*(1-ready)*Min(.064f,.19f*size);
        var wristTarget=Vector3.Lerp(folded,wristEnd,ready)+
            bow*(outside*.33f+forward*.83f-Vector3.up*.43f);
        var roll=R44Arc.Ease((arc.Progress-.065f)/.935f);
        var next=Quaternion.Slerp(Quaternion.identity,turn,roll);
        var target=next*baseHand;
        // Re-estimate the last centimetres using the real pad and available
        // flexion. No movement of the light is permitted by the pose layer.
        for(int pass=0;pass<3;pass++)
        {
            f.SetRotation(arm.A,upper);
            f.SetRotation(arm.B,lower);
            f.SetRotation(arm.W,wrist);
            var p=shoulder+Vector3.ClampMagnitude(wristTarget-shoulder,.973f*length);
            f.SolveTwoBone(arm.A,arm.B,arm.W,p,pole,1);
            var axis=(P(f,arm.W)-P(f,arm.B)).normalized;
            var d=next*direction;
            var bounded=Vector3.RotateTowards(axis,d,Deg2Rad*Lerp(34,30,roll),0);
            target=Quaternion.FromToRotation(d,bounded)*next*baseHand;
            // Transfer pronation to the forearm, preserving the elbow point.
            f.SetRotation(arm.W,wrist);
            var normal=Vector3.ProjectOnPlane(arm.Normal(f),axis);
            var aim=Vector3.ProjectOnPlane(target*Quaternion.Inverse(baseHand)*norm,axis);
            float twist=Vector3.SignedAngle(normal,aim,axis);
            f.AddWorldRotation(arm.B,axis,Clamp(twist,-105,105));
            RotateHand(f,arm,target);
            if(ready<.78f) break;
            wristTarget+=SmoothStep(0,1,InverseLerp(.78f,1,ready))*(arc.Point-arm.Pad(f));
        }
        // The world cursor can change direction abruptly near the shoulder.
        // Keep local rotations on the previous continuous branch of the solve.
        if(!arc.Start)
        {
            for(int n=0;n<3;n++)
            {
                H bone=arm.Bone(n);
                var q=Quaternion.RotateTowards(last[n],f.GetRotation(bone),(n==0?232:n==1?310:288)*step);
                f.SetRotation(bone,q);
            }
        }
        for(int n=0;n<last.Length;n++) last[n]=f.GetRotation(arm.Bone(n));
        pad=arm.Pad(f);
        handWorld=f.WorldMatrix(arm.W).rotation;
        if(arc.Progress>=.958f && dt<=.06001f) f.Touched41=now;
    }

    static void RotateHand(PoseFrame f,Arm arm,Quaternion q)
    {
        var change=q*Quaternion.Inverse(f.WorldMatrix(arm.W).rotation);
        change.ToAngleAxis(out float degrees,out var axis);
        if(degrees>180) degrees-=360;
        if(Abs(degrees)>.001f && axis.sqrMagnitude>.25f) f.AddWorldRotation(arm.W,axis.normalized,degrees);
    }

    void Fingers(PoseFrame f,Arm arm)
    {
        var normal=arm.Normal(f);
        var along=arm.Digit(f);
        float cup=arc.Cup;
        float light=arc.Gather*cup;
        float stroke=arc.Gather*(1-cup);
        float elevation=Clamp((arc.Point.y-P(f,arm.A).y)/.32f,-1,1);
        var axis=Vector3.Cross(along,normal);
        for(int k=0;k<4;k++)
        {
            H first=arm.I+k*3;
            var bone=(P(f,first+1)-P(f,first)).normalized;
            // Soften the last two fingers earlier. Leave the index mobile.
            float w=R44Arc.Ease((arc.Progress-.17f+.043f*k)/.67f);
            float flex=Vector3.SignedAngle(along,Vector3.ProjectOnPlane(bone,axis),axis);
            float ask=k==0?3+4*cup+5*light-2*stroke:
                (8+5*k)+(1-cup)*(2*k)+light*(8+k)+stroke*(3+k)+2*elevation;
            float proximal=Clamp(ask-flex,-12,29);
            var hinge=Vector3.Cross(bone,normal).normalized;
            float bent=Vector3.SignedAngle(bone,P(f,first+2)-P(f,first+1),hinge);
            float curl=Clamp(k==0?5+6*light-bent:10+7*k+9*light+5*stroke-bent,-12,32);
            f.AddWorldRotation(first+2,hinge,.31f*curl*w);
            f.AddWorldRotation(first+1,hinge,curl*w);
            f.AddWorldRotation(first,hinge,proximal*w);
        }
    }

    void Return(PoseFrame f,Arm arm)
    {
        // Preserve the actual last shape, not the last goal. Release the
        // elbow first and let the palm and fingertips finish separately.
        float s=arc.Progress;
        float amount=R44Arc.Ease(s);
        var hand=f.WorldMatrix(arm.W).rotation;
        var upper=f.GetRotation(arm.A);
        var fore=f.GetRotation(arm.B);
        var wrist=f.GetRotation(arm.W);
        f.SetRotation(arm.A,Quaternion.Slerp(last[0],upper,amount));
        f.SetRotation(arm.B,Quaternion.Slerp(last[1],fore,R44Arc.Ease((s-.04f)/.96f)));
        f.SetRotation(arm.W,Quaternion.Slerp(last[2],wrist,amount));
        var target=Quaternion.Slerp(handWorld,hand,R44Arc.Ease((s-.085f)/.915f));
        var current=f.WorldMatrix(arm.W).rotation;
        RotateHand(f,arm,Quaternion.RotateTowards(current,target,18f));
        for(int i=3;i<last.Length;i++)
        {
            var j=arm.Bone(i);
            float lag=.12f+.037f*((i-3)/3);
            f.SetRotation(j,Quaternion.Slerp(last[i],f.GetRotation(j),R44Arc.Ease((s-lag)/(1-lag))));
        }
    }
}
#endif
