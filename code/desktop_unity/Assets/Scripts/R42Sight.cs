#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H=UnityEngine.HumanBodyBones;
using static UnityEngine.Mathf;

// Carry a point, never an animation or a screen offset. All axes are calibrated
// with the imported rest transform. Offsets live only in a per-avatar writer.
internal struct R42Look
{
    internal bool Owns;
    internal Vector3 Point,Head,Left,Right;
}

public sealed class R42Sight : IPoseLayer
{
    [FxExport("pose.sight42")]
    static FxUnit Create()=>FxPose.Extra("pose.sight42","fixation",()=>new R42Sight());
    [FxExport("pose.near42")]
    static FxUnit Near()=>FxPose.Extra("pose.near42","fixation",()=>new R42Sight(true));
    readonly bool near;
    public R42Sight() : this(false) { }
    R42Sight(bool near) => this.near=near;
    public int Order=>110;
    Vector3 neck, eyes;
    int last=-1;

    static Vector3 At(PoseFrame f,H joint)=>f.WorldMatrix(joint).GetColumn(3);
    static Vector3 Ray(PoseFrame f,R42Look v)=>
        (f.WorldRotation(H.LeftEye)*v.Left+f.WorldRotation(H.RightEye)*v.Right).normalized;
    static Vector3 Eye(PoseFrame f)=>(At(f,H.LeftEye)+At(f,H.RightEye))*.5f;
    public static Vector3 Correction(Vector3 from,Vector3 to,float limit)
    {
        if(!(from.sqrMagnitude>.0001f && from.sqrMagnitude<1e6f &&
             to.sqrMagnitude>.0001f && to.sqrMagnitude<1e6f && limit>0)) return Vector3.zero;
        var axis=Vector3.Cross(from.normalized,to.normalized);
        float angle=Vector3.Angle(from,to);
        // Let locomotion turn first. Do not chase a target behind the head.
        if(angle>=88 || axis.sqrMagnitude<1e-9f) return Vector3.zero;
        return axis.normalized*(Min(limit,angle)*(1-InverseLerp(63,88,angle)));
    }
    static float Down(Vector3 direction)=>
        Atan2(-direction.y,new Vector2(direction.x,direction.z).magnitude)*Rad2Deg;

    // Share downward work with the neck only for a close point below the
    // eye line. Keep the horizontal turn budget and eye limits unchanged.
    public static Vector3 Incline(Vector3 facing,Vector3 toward)
    {
        var turn=Correction(facing,toward,25)*.84f;
        if(!(toward.sqrMagnitude>.0121f && toward.sqrMagnitude<1.44f &&
             facing.sqrMagnitude>.001f && Vector3.Dot(facing,toward)>0)) return turn;
        var axis=Vector3.Cross(facing,Vector3.down).normalized;
        float close=1-InverseLerp(.65f,1.2f,toward.magnitude);
        float steep=SmoothStep(0,1,InverseLerp(28,53,Down(toward)));
        float current=Down(facing)+Vector3.Dot(turn,axis);
        float available=Max(0,Min(43,Down(toward)-8)-current);
        float front=1-InverseLerp(62,84,Vector3.Angle(facing,toward));
        return Vector3.ClampMagnitude(turn+axis*(Min(14,available)*steep*close*front),35);
    }
    public static Vector3 Follow(Vector3 old,Vector3 wanted,float tau,float speed,float dt)
    {
        if(!(dt>0 && dt<=.10f)) return Vector3.zero;
        var next=Vector3.Lerp(old,wanted,1-Exp(-dt/Max(.001f,tau)));
        return Vector3.MoveTowards(old,next,dt*speed);
    }
    static void Rotate(PoseFrame f,H joint,Vector3 turn,float share)
    {
        if(turn.sqrMagnitude>.00001f) f.AddWorldRotation(joint,turn.normalized,turn.magnitude*share);
    }

    public void ApplyPose(PoseFrame f)
    {
        var intent=f.Study41;
        var v=intent.Look;
        int frame=Time.frameCount;
        if(last==frame) return;
        if(last+1!=frame) neck=eyes=Vector3.zero;
        last=frame;
        if(intent.Frame!=frame || !v.Owns || !f.HasBone(H.LeftEye) || !f.HasBone(H.RightEye)
            || !f.HasBone(H.Neck) || !f.HasBone(H.Head) || f.LeftHandSupport.Weight>0 || f.RightHandSupport.Weight>0)
        {neck=eyes=Vector3.zero;return;}
        var toward=v.Point-Eye(f);
        if(!(toward.sqrMagnitude>.11f*.11f && toward.sqrMagnitude<9f))
        {neck=eyes=Vector3.zero;return;}
        float dt=Min(Time.unscaledDeltaTime,.06f);
        var facing=f.WorldRotation(H.Head)*v.Head;
        f.Study41.Before=Vector3.Angle(Ray(f,v),toward);
        // Offload sustained ocular deviation to the neck. Apply to the proposed
        // pose, never to the previous committed eye transform.
        var demand=near?Incline(facing,toward):Correction(facing,toward,25f)*.84f;
        neck=Follow(neck,demand,.145f,86f,dt);
        Rotate(f,H.Neck,neck,.38f);
        Rotate(f,H.Head,neck,.62f);
        facing=f.WorldRotation(H.Head)*v.Head;
        toward=v.Point-Eye(f);
        var desired=Vector3.RotateTowards(facing.normalized,toward.normalized,12*Deg2Rad,0);
        var want=Vector3.Angle(facing,toward)<80 ? Correction(Ray(f,v),desired,21f) : Vector3.zero;
        eyes=Follow(eyes,want,.042f,192f,dt);
        Rotate(f,H.LeftEye,eyes,1);
        Rotate(f,H.RightEye,eyes,1);
        f.Study41.After=Vector3.Angle(Ray(f,v),v.Point-Eye(f));
        f.Study41.Applied=true;
    }
}
#endif
