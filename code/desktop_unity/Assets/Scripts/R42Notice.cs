#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

public static partial class FxRuntime
{
    [FxExport("notice.reach42")]
    static FxUnit Reach42()=>FxUnit.Provide("notice.reach42",FxDomain.Startup,Think41,
        _=>features=>new R41Notice(features,true,new R42Reach()));
    [FxExport("pose.study42")]
    static FxUnit Study42()=>FxPose.Extra("pose.study42","brush39",
        ()=>new R41Pose(new R42Carriage().Shape));
}

// The sampled chain is from the last committed frame. Distances in metres.
// The estimate never moves the feature, nor can it acknowledge contact.
public sealed class R42Reach
{
    public readonly struct Arm
    {
        public readonly Vector3 Shoulder, Pad;
        public readonly float Span;
        public Arm(Vector3 shoulder,Vector3 elbow,Vector3 wrist,Vector3 pad)
        {
            Shoulder=shoulder; Pad=pad;
            Span=.974f*(Vector3.Distance(shoulder,elbow)+Vector3.Distance(elbow,wrist))
                +Vector3.Distance(wrist,pad);
        }
        public float Margin(Vector3 point,Vector3 tangent)
        {
            if(!(Span>.18f && Span<1.2f)) return -1;
            return Span-Max(Vector3.Distance(Shoulder,point),
                Vector3.Distance(Shoulder,point+.070f*tangent.normalized));
        }
    }
    public Arm Left,Right;
    public float BestMargin=-1;
    public int Candidate=-1;
    public float Interest;
    // Choose a viewing distance that leaves a wrist-length of the measured
    // arm for the stroke. Crossing into a new view must not add more
    // distance than can be covered by the same chain.
    public float Standoff(float radius)
    {
        float span=Min(Left.Span,Right.Span);
        return radius+Clamp(.5f*span-.20f,.018f,.10f);
    }
    public static float Continue(float interest,bool sameHandle,bool sameGoal,float dt)
    {
        // Evidence for the handle survives a short glance at a different
        // part of the same object. A new handle has no such evidence.
        if(!sameHandle) return 0;
        return sameGoal?interest:Max(0,interest-.38f*dt);
    }
    public Arm At(int side)=>side>0?Left:Right;
    public static float Clearance(Vector3 eye,Vector3 centre,float radius,float bodyX,float minX,float maxX)
    {
        if(!(radius>.05f && radius<.88f) || centre.z>=eye.z ||
           Abs(centre.y-eye.y)>radius+.03f || Abs(centre.x-eye.x)>.77f*radius) return 0;
        // Do not wait on an exploration cooldown with the face behind the prop.
        float left=centre.x-radius-.15f, right=centre.x+radius+.15f;
        bool canLeft=left>=minX,canRight=right<=maxX;
        if(!canLeft && !canRight) return 0;
        float end=canLeft && (!canRight || bodyX<=centre.x)?left:right;
        return Clamp(end-bodyX,-1.45f,1.45f);
    }
}
#endif
