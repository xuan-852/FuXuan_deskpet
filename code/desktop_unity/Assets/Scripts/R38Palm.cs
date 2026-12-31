#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// An opt-in task-space support constraint. No time track and no bone transforms
// outside the normal pose writer. The motor must raise the carrier first.
internal sealed class R38Palm : IPoseLayer
{
    [FxExport("pose.palm38")]
    static FxUnit Create() => FxPose.Extra("pose.palm38","palm38",()=>new R38Palm());
    public int Order => 5;
    float hold, edit;
    static Vector3 P(PoseFrame f,H h) => f.WorldMatrix(h).GetColumn(3);

    public void ApplyPose(PoseFrame f)
    {
        if (f.StudioTick38 != Time.frameCount || f.PoiseTick37 != Time.frameCount ||
            !f.PoiseFree37 || f.LeftHandSupport.Weight > 0 || f.RightHandSupport.Weight > 0)
        { hold = edit = 0; return; }
        float dt = Mathf.Min(.08f,Time.unscaledDeltaTime);
        Vector3 centre=P(f,H.Chest);
        float rise=P(f,H.LeftHand).y-centre.y;
        float target = f.StudioHold38 ? Mathf.InverseLerp(-.24f,-.10f,rise) : 0;
        hold = Mathf.MoveTowards(hold,target,dt*2.3f);
        edit = Mathf.MoveTowards(edit,f.StudioEdit38 ? hold : 0,dt*1.1f);
        if (hold <= .001f && edit <= .001f) return;
        float side = f.StudioTurn38;
        // The free hand can approach the near edge of the field without
        // pulling the supporting wrist back into a symmetric pair.
        Arm(f,true,centre+new Vector3(.326f+.035f*side,-.018f+.06f*side,-.202f),
            new Vector3(.95f,.18f,-.22f),hold*.90f);
        if (edit > .001f)
            Arm(f,false,centre+new Vector3(.068f,.026f+.098f*side,-.233f),
                new Vector3(.74f,.47f,-.25f),edit);
    }

    static void Arm(PoseFrame f,bool left,Vector3 point,Vector3 direction,float weight)
    {
        var a=left?H.LeftUpperArm:H.RightUpperArm;
        var b=left?H.LeftLowerArm:H.RightLowerArm;
        var h=left?H.LeftHand:H.RightHand;
        var mid=left?H.LeftMiddleProximal:H.RightMiddleProximal;
        var index=left?H.LeftIndexProximal:H.RightIndexProximal;
        var little=left?H.LeftLittleProximal:H.RightLittleProximal;
        if (!f.HasBone(mid) || !f.HasBone(index) || !f.HasBone(little)) return;
        var u=f.GetRotation(a); var l=f.GetRotation(b); var w=f.GetRotation(h);
        var pole=new Vector3(left?.75f:-.75f,-1,.38f);
        float length=(P(f,a)-P(f,b)).magnitude+(P(f,b)-P(f,h)).magnitude;
        point=P(f,a)+Vector3.ClampMagnitude(point-P(f,a),length*.945f);
        if (f.SolveTwoBone(a,b,h,point,pole,1)>.005f) weight=0;
        f.SetRotation(h,w);
        var forearm=(P(f,h)-P(f,b)).normalized;
        var normal=Vector3.Cross(P(f,mid)-P(f,h),P(f,index)-P(f,little))*(left?-1:1);
        float spin=Vector3.SignedAngle(Vector3.ProjectOnPlane(normal,forearm),
            Vector3.ProjectOnPlane(left?Vector3.up:Vector3.right,forearm),forearm);
        f.AddWorldRotation(b,forearm,Mathf.Clamp(spin,-90,90));
        var palm=P(f,mid)-P(f,h);
        var ray=Vector3.RotateTowards(forearm,direction.normalized,42f*Mathf.Deg2Rad,0);
        var axis=Vector3.Cross(palm,ray);
        if (axis.sqrMagnitude>1e-9f) f.AddWorldRotation(h,axis.normalized,Vector3.Angle(palm,ray));
        float mix=Mathf.SmoothStep(0,1,weight);
        f.SetRotation(a,Quaternion.Slerp(u,f.GetRotation(a),mix));
        f.SetRotation(b,Quaternion.Slerp(l,f.GetRotation(b),mix));
        f.SetRotation(h,Quaternion.Slerp(w,f.GetRotation(h),mix));
    }
}
#endif
