#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H=UnityEngine.HumanBodyBones;
using static UnityEngine.Mathf;

// Bounded angular motion. Gravity-like righting keeps a floating object
// readable. Only a real sweep near a feature can add angular velocity.
public sealed class R41Swivel
{
    public Vector3 Angles {get;private set;}
    public Vector3 Spin {get;private set;}
    public Quaternion Rotation=>Quaternion.Euler(Angles*Rad2Deg);
    public Vector3 Push {get;private set;}
    public float Sweep {get;private set;}
    public bool Contact {get;private set;}
    public int Handle {get;private set;}=-1;
    public Vector3 Tangent {get;private set;}
    public float Gap {get;private set;}=9;
    Vector3 last;
    bool continuous;
    int side;
    public R41Swivel(Vector3 launch)
    {
        Spin=Vector3.ClampMagnitude(new Vector3(.24f*launch.x,launch.y-.54f*launch.z,.61f*launch.z),.96f);
    }
    public void ResetContact()
    {
        Sweep=0;Contact=continuous=false;Handle=-1;Gap=9;Push=Vector3.zero;
    }
    public void Advance(float dt,int id,int arm,Vector3 tip,Vector3 point,Vector3 centre,
        Vector3 desired,bool fresh)
    {
        Push=Vector3.zero;
        if(!(dt>0 && dt<=.06f)) { ResetContact();return; }
        if(!fresh || id<0 || arm==0 || !(tip.sqrMagnitude<1e8f && point.sqrMagnitude<1e8f))
            ResetContact();
        else
        {
            if(id!=Handle || side!=arm)
            {
                ResetContact(); Handle=id;side=arm;
            }
            var radial=point-centre;
            var n=radial.normalized;
            Gap=(tip-point).magnitude;
            if(Contact && Gap>=.092f)
            {
                Contact=continuous=false;
                Sweep=0;
            }
            if(!Contact && Gap<.046f && radial.magnitude>.09f)
            {
                // Choose a direction that would reveal the hidden side.
                // Retain it for this one touch. Never drag a missed tip.
                var t=Vector3.ProjectOnPlane(desired,n);
                if(t.sqrMagnitude<.01f) t=Vector3.Cross(n,Vector3.up);
                Tangent=t.normalized;
                Contact=true;
            }
            Vector3 step=tip-last;
            if(Contact && continuous && Gap<.092f && step.magnitude<1.38f*dt+.004f)
            {
                var part=Vector3.ProjectOnPlane(step,n);
                Push=Vector3.Cross(n,part)*(.99f/Max(.14f,radial.magnitude));
                Spin=Vector3.ClampMagnitude(Spin+Push,1.18f);
                Sweep=Max(0,Sweep+Vector3.Dot(part,Tangent));
            }
            last=tip;
            continuous=Contact && Gap<.092f;
        }
        var a=Angles;
        var w=Spin;
        w.x-=dt*(.92f*a.x+.63f*w.x);
        w.z-=dt*(.78f*a.z+.58f*w.z);
        w.y*=Exp(-dt*.088f);
        Spin=w;
        Angles=a+w*dt;
    }
}

internal struct R41Intent
{
    public int Frame,Side;
    public bool Ready, Cast, Free, Contact;
    public Vector3 Local,Goal;
    public R42Look Look;
    public R44Pad Moving;
    public bool Observing,Rejoined,Returning;
    public float Progress44;
    public float Before,After;
    public bool Applied;
    public float Engagement,Yaw;
}

internal sealed class R41Pose : IPoseLayer
{
    [FxExport("pose.study41")]
    static FxUnit Create()=>FxPose.Extra("pose.study41","brush39",()=>new R41Pose());
    public int Order=>20;
    readonly R40Gesture cast=new R40Gesture();
    readonly System.Action<PoseFrame,Vector3,float,float,float,float> shape;
    internal R41Pose() : this(new R41Carriage().Shape) { }
    internal R41Pose(System.Action<PoseFrame,Vector3,float,float,float,float> shape)
        => this.shape=shape;
    float mix, hand;
    int side;
    Vector3 cursor;
    static Vector3 P(PoseFrame f,H h)=>f.WorldMatrix(h).GetColumn(3);
    static Vector3 Pad(PoseFrame f,bool left)
    {
        var end=left?H.LeftIndexDistal:H.RightIndexDistal;
        var mid=left?H.LeftIndexIntermediate:H.RightIndexIntermediate;
        return P(f,end)+(P(f,end)-P(f,mid)).normalized*.013f;
    }
    public void ApplyPose(PoseFrame f)
    {
        var v=f.Study41;
        if(v.Frame!=Time.frameCount || f.PoiseTick37!=Time.frameCount || !f.PoiseFree37 ||
            f.LeftHandSupport.Weight>0 || f.RightHandSupport.Weight>0)
        { mix=hand=0;side=0;return; }
        if(v.Cast) {mix=hand=0;side=0;cast.ApplyPose(f);return;}
        float dt=Min(.06f,Time.unscaledDeltaTime);
        mix=MoveTowards(mix,v.Ready?v.Engagement:0,dt*1.55f);
        int want=v.Free?v.Side:0;
        if(side==0 && want!=0)
        {
            side=want;
            cursor=v.Moving.Live?v.Moving.Last:Pad(f,side>0);
        }
        bool live=side!=0 && want==side;
        hand=MoveTowards(hand,live?1:0,dt*(live?1.5f:1.85f));
        shape(f,v.Local,mix,hand,side,dt);
        if(hand<=0) {side=0;return;}
        bool l=side>0;
        H a=l?H.LeftUpperArm:H.RightUpperArm, b=l?H.LeftLowerArm:H.RightLowerArm;
        H h=l?H.LeftHand:H.RightHand, index=l?H.LeftIndexProximal:H.RightIndexProximal;
        H pinky=l?H.LeftLittleProximal:H.RightLittleProximal;
        if(!f.HasBone(h) || !f.HasBone(pinky) || !f.HasBone(index)) return;
        var body=Quaternion.Euler(0,v.Yaw,0);
        if(live) cursor=Vector3.MoveTowards(cursor,v.Goal,dt*v.Moving.Speed(cursor,v.Goal,v.Contact));
        var aim=cursor+Vector3.up*(.084f*Sin(hand*PI));
        var shoulder=P(f,a);
        var pole=body*new Vector3(side*.54f,-.79f,.36f);
        var upper=f.GetRotation(a);
        var lower=f.GetRotation(b);
        var wrist=f.GetRotation(h);
        float length=(shoulder-P(f,b)).magnitude+(P(f,b)-P(f,h)).magnitude;
        // Transport the actual index end; retain natural elbow bend.
        var finger=(P(f,pinky)-P(f,index)).normalized;
        for(int i=1;i<4;i++)
        {
            f.AddWorldRotation((H)((int)index+i*3),finger*side,-hand*(6+2.6f*i));
            f.AddWorldRotation((H)((int)index+i*3+1),finger*side,-hand*(7+2.8f*i));
        }
        var wristGoal=aim-(aim-shoulder).normalized*(Pad(f,l)-P(f,h)).magnitude;
        for(int i=0;i<3;i++)
        {
            var target=shoulder+Vector3.ClampMagnitude(wristGoal-shoulder,.974f*length);
            f.SolveTwoBone(a,b,h,target,pole,1);
            var along=P(f,h)-P(f,b);
            var tip=Pad(f,l)-P(f,h);
            var desired=Vector3.RotateTowards(along.normalized,(aim-P(f,h)).normalized,.45f,0);
            var axis=Vector3.Cross(tip,desired);
            if(axis.sqrMagnitude>1e-9f)
                f.AddWorldRotation(h,axis.normalized,Min(Vector3.Angle(tip,desired),67));
            wristGoal+=aim-Pad(f,l);
        }
        float ease=SmoothStep(0,1,hand);
        f.SetRotation(a,Quaternion.Slerp(upper,f.GetRotation(a),ease));
        f.SetRotation(b,Quaternion.Slerp(lower,f.GetRotation(b),ease));
        f.SetRotation(h,Quaternion.Slerp(wrist,f.GetRotation(h),ease));
        if(live && hand>=.985f) f.Touched41=Time.frameCount;
    }
}
#endif
