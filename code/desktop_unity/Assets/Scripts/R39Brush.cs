#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// Anatomical hands, independent of world X after the actor turns.
internal readonly struct R39Arm
{
    internal readonly bool Left;
    internal R39Arm(bool left) => Left=left;
    internal H Shoulder => Left?H.LeftShoulder:H.RightShoulder;
    internal H Upper => Left?H.LeftUpperArm:H.RightUpperArm;
    internal H Lower => Left?H.LeftLowerArm:H.RightLowerArm;
    internal H Wrist => Left?H.LeftHand:H.RightHand;
    internal H Index => Left?H.LeftIndexProximal:H.RightIndexProximal;
    internal H Joint => Left?H.LeftIndexIntermediate:H.RightIndexIntermediate;
    internal H Tip => Left?H.LeftIndexDistal:H.RightIndexDistal;
    internal H Middle => Left?H.LeftMiddleProximal:H.RightMiddleProximal;
    internal H Ring => Left?H.LeftRingProximal:H.RightRingProximal;
    internal H RingJoint => Left?H.LeftRingIntermediate:H.RightRingIntermediate;
    internal H Little => Left?H.LeftLittleProximal:H.RightLittleProximal;
    internal H LittleJoint => Left?H.LeftLittleIntermediate:H.RightLittleIntermediate;
}

// A probe attached to a vertex bound to distal phalanx 3. Calibrate once,
// then recompute after every commit. Never use the requested IK position.
internal sealed class R39Brush
{
    readonly Transform distal;
    internal readonly Vector3 Offset;
    internal readonly bool Left;
    internal readonly int Vertex;
    internal bool Valid => distal && Vertex >= 0;
    internal Vector3 Tip => distal.TransformPoint(Offset);

    internal R39Brush(Animator rig,bool left=false)
    {
        Left=left;
        Vertex=-1;
        var hand=new R39Arm(left);
        distal=rig.GetBoneTransform(hand.Tip);
        var joint=rig.GetBoneTransform(hand.Joint);
        if (!distal || !joint) return;
        float far=0;
        foreach(var skin in rig.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if(!skin.enabled || !skin.sharedMesh) continue;
            var bones=skin.bones;
            int id=Array.IndexOf(bones,distal), mid=Array.IndexOf(bones,joint);
            if (id<0 || mid<0) continue;
            var mesh=skin.sharedMesh;
            var bases=mesh.bindposes;
            var weights=mesh.boneWeights;
            if(bases.Length!=bones.Length || weights.Length!=mesh.vertexCount) continue;
            var forward = -bases[id].MultiplyPoint3x4(bases[mid].inverse.MultiplyPoint3x4(Vector3.zero)).normalized;
            var bake=new Mesh();
            try
            {
                skin.BakeMesh(bake);
                var verts=bake.vertices;
                var toFinger=distal.worldToLocalMatrix*skin.localToWorldMatrix;
                if (verts.Length!=weights.Length) continue;
                for (int i=0;i<verts.Length;i++)
                {
                    var bw=weights[i];
                    if(bw.boneIndex0!=id || bw.weight0<.98f) continue;
                    var local=toFinger.MultiplyPoint3x4(verts[i]);
                    float len=distal.TransformVector(local).magnitude;
                    float d=Vector3.Dot(local,forward);
                    if(d<=far || len<.005f || len>.035f) continue;
                    Vertex=i;
                    Offset=local;
                    far=d;
                }
            }
            finally { UnityEngine.Object.Destroy(bake); }
        }
    }
}

// The pose channel carries a tool objective, never a target outline or image id.
internal struct R39Request
{
    internal int Frame;
    internal bool Hold, Draw, Constrain, LeftPen, Bilateral;
    internal Vector3 Anchor, Point, Offset;
}

internal sealed class R39Hand : IPoseLayer
{
    [FxExport("pose.brush39")]
    static FxUnit Create() => FxPose.Extra("pose.brush39","brush39",()=>new R39Hand());
    public int Order => 20;
    float lift, pressure, extend, proximal, middle, distalBend, spread;
    Vector3 cursor;
    bool tracking;
    static Vector3 P(PoseFrame f,H bone)=>f.WorldMatrix(bone).GetColumn(3);

    public void ApplyPose(PoseFrame f)
    {
        var request=f.Brush39;
        var pen=new R39Arm(request.LeftPen);
        var supportArm=new R39Arm(!request.LeftPen);
        float side=request.LeftPen?-1:1;
        if(request.Frame!=Time.frameCount || f.PoiseTick37!=Time.frameCount ||
            !f.PoiseFree37 || f.LeftHandSupport.Weight>0 || f.RightHandSupport.Weight>0 ||
            !f.HasBone(pen.Tip) || !f.HasBone(pen.Joint) ||
            !f.HasBone(pen.Upper) || !f.HasBone(pen.Lower) || !f.HasBone(pen.Wrist) ||
            !f.HasBone(pen.Index) || !f.HasBone(pen.Little) ||
            !f.HasBone(pen.Middle) || !f.HasBone(supportArm.Wrist))
        {
            lift=pressure=extend=0;
            tracking=false;
            proximal=middle=distalBend=spread=0;
            return;
        }
        float dt=Mathf.Min(.06f,Time.unscaledDeltaTime);
        float rise=P(f,supportArm.Wrist).y-P(f,H.Chest).y;
        float support = request.Hold ? Mathf.InverseLerp(-.26f,-.14f,rise) : 0;
        lift=Mathf.MoveTowards(lift,support,dt*1.85f);
        bool draw=request.Draw && request.Hold && lift>.82f;
        pressure=Mathf.MoveTowards(pressure,draw?1:0,dt*1.45f);
        if(lift>0)
        {
            // Keep the supporting wrist low and outside the tracing hand.
            // The actual palm, not this goal, must still satisfy the hold test.
            var rest=request.Bilateral ? new Vector3(side*.043f,-.177f,.032f)
                : new Vector3(-.036f,-.157f,.025f);
            Hold(f,supportArm,request.Anchor+rest,Eased(lift),request.Bilateral);
        }
        if (pressure<=0)
        {
            tracking=false;
            proximal=middle=distalBend=spread=0;
            return;
        }
        var distal=f.WorldMatrix(pen.Tip);
        Vector3 tip=distal.MultiplyPoint3x4(request.Offset);
        if(!tracking) { cursor=tip; tracking=true; }
        float travel=Vector3.Distance(cursor,request.Point);
        if (draw)
            cursor=Vector3.MoveTowards(cursor,request.Point,dt*
                Mathf.Lerp(.036f,.72f,Mathf.InverseLerp(.035f,.26f,travel)));
        float closeness=1-Mathf.InverseLerp(.018f,.15f,travel);
        extend=Mathf.MoveTowards(extend,draw?closeness:0,dt*3);
        Stroke(f,pen,cursor,request.Offset,Eased(pressure),extend,request.Constrain,request.Point,dt);
        f.BrushSolved39=Time.frameCount;
    }

    static float Eased(float t)=>Mathf.SmoothStep(0,1,t);
    static Vector3 Palm(PoseFrame f,bool left)
    {
        Vector3 fore=P(f,left?H.LeftMiddleProximal:H.RightMiddleProximal)-P(f,left?H.LeftHand:H.RightHand);
        Vector3 span=P(f,left?H.LeftIndexProximal:H.RightIndexProximal)-P(f,left?H.LeftLittleProximal:H.RightLittleProximal);
        return Vector3.Cross(fore,span).normalized*(left?-1:1);
    }

    static void Align(PoseFrame f,H bone,Vector3 from,Vector3 to,float limit)
    {
        var axis=Vector3.Cross(from,to);
        if(axis.sqrMagnitude>1e-12f)
            f.AddWorldRotation(bone,axis.normalized,Mathf.Min(limit,Vector3.Angle(from,to)));
    }

    static void Hold(PoseFrame f,R39Arm support,Vector3 wrist,float mix,bool bilateral)
    {
        H a=support.Upper,b=support.Lower,h=support.Wrist;
        float side=support.Left?1:-1;
        if(!f.HasBone(a)||!f.HasBone(b)||!f.HasBone(h)||!f.HasBone(support.Middle)||
            !f.HasBone(support.Index)||!f.HasBone(support.Little)) return;
        var u=f.GetRotation(a);var l=f.GetRotation(b);var w=f.GetRotation(h);
        f.SolveTwoBone(a,b,h,wrist,new Vector3(side*.84f,-1,.28f),1);
        f.SetRotation(h,w);
        var arm=(P(f,h)-P(f,b)).normalized;
        var roll=Vector3.SignedAngle(Vector3.ProjectOnPlane(Palm(f,support.Left),arm),
            Vector3.ProjectOnPlane(Vector3.up,arm),arm);
        f.AddWorldRotation(b,arm,Mathf.Clamp(roll,-95,95));
        var direction=bilateral?new Vector3(-.26f*side,.12f,-.71f):new Vector3(.9f,.15f,-.42f);
        var dir=Vector3.RotateTowards(arm,direction.normalized,.87f,0);
        Align(f,h,P(f,support.Middle)-P(f,h),dir,85);
        f.SetRotation(a,Quaternion.Slerp(u,f.GetRotation(a),mix));
        f.SetRotation(b,Quaternion.Slerp(l,f.GetRotation(b),mix));
        f.SetRotation(h,Quaternion.Slerp(w,f.GetRotation(h),mix));
    }

    void Stroke(PoseFrame f,R39Arm pen,Vector3 target,Vector3 offset,float mix,float reach,bool clamp,Vector3 sample,float dt)
    {
        H a=pen.Upper,b=pen.Lower,h=pen.Wrist;
        H kn=pen.Index,mid=pen.Joint,end=pen.Tip;
        float side=pen.Left?-1:1;
        if(!f.HasBone(a)||!f.HasBone(b)||!f.HasBone(h)||!f.HasBone(kn)||
            !f.HasBone(pen.Little)||!f.HasBone(pen.Middle)) return;
        var u=f.GetRotation(a);var l=f.GetRotation(b);var w=f.GetRotation(h);
        Vector3 Tip()=>f.WorldMatrix(end).MultiplyPoint3x4(offset);
        Vector3 shoulder=P(f,a);
        var axis=(target-shoulder).normalized;
        float length=Vector3.Distance(shoulder,P(f,b))+Vector3.Distance(P(f,b),P(f,h));
        Vector3 pole=new Vector3(-.58f*side,-1,.04f);
        // Aim along the metacarpals, letting the tip follow on approach.
        var normal=Palm(f,pen.Left);
        Vector3 forward=(P(f,pen.Middle)-P(f,h)).normalized;
        var curl=Vector3.Cross(forward,normal).normalized;
        var p1=(P(f,mid)-P(f,kn)).normalized;
        var p2=(P(f,end)-P(f,mid)).normalized;
        var p3=(Tip()-P(f,end)).normalized;
        float endBend=Mathf.Lerp(22,13,reach);
        f.AddWorldRotation(kn,curl,mix*Mathf.Clamp(endBend-Vector3.SignedAngle(forward,p1,curl),-62,35));
        f.AddWorldRotation(mid,curl,mix*Mathf.Clamp(endBend-Vector3.SignedAngle(p1,p2,curl),-74,35));
        f.AddWorldRotation(end,curl,mix*Mathf.Clamp(.42f*endBend-Vector3.SignedAngle(p2,p3,curl),-36,25));
        // Other fingers flex with precision demand, never keyed to a timeline.
        for(int i=1;i<4;i++)
        {
            var finger=(H)((int)kn+3*i);
            f.AddWorldRotation(finger,curl,mix*reach*(8+3*i));
            f.AddWorldRotation((H)((int)finger+1),curl,mix*reach*(12+3*i));
        }
        var wish=(axis+new Vector3(.24f*side,.56f,.08f)).normalized;
        var wrist=target-wish*Vector3.Distance(Tip(),P(f,h));
        for(int iter=0;iter<3;iter++)
        {
            wrist=shoulder+Vector3.ClampMagnitude(wrist-shoulder,.965f*length);
            f.SolveTwoBone(a,b,h,wrist,pole,1);
            if(iter==0)
            {
                f.SetRotation(h,w);
                Vector3 fore=(P(f,h)-P(f,b)).normalized;
                float roll=Vector3.SignedAngle(Vector3.ProjectOnPlane(Palm(f,pen.Left),fore),
                    Vector3.ProjectOnPlane(new Vector3(.15f*side,-1,.38f),fore),fore);
                f.AddWorldRotation(b,fore,Mathf.Clamp(roll,-85,85));
                Align(f,h,Tip()-P(f,h),Vector3.RotateTowards(fore,wish,.75f,0),80);
            }
            wrist+=target-Tip();
        }
        // The slower wrist transports the brush. Close the remaining gap by
        // bending the three index joints and spreading at the knuckle. Project
        // the error onto the joint planes; limit both range and angular speed.
        // Save the no-fine-motion prediction before touching any of the joints.
        f.BrushCoarse39=Tip();
        f.BrushFine39=mix>=1 && !clamp;
        var inward=Palm(f,pen.Left);
        var hingeAxis=Vector3.Cross(P(f,mid)-P(f,kn),inward).normalized;
        var fine=Vector3.MoveTowards(target,sample,.012f*reach);
        void Correct(H joint,Vector3 hinge,ref float previous,float lo,float hi,float gain)
        {
            var pivot=P(f,joint);
            var v=Vector3.ProjectOnPlane(Tip()-pivot,hinge);
            var d=Vector3.ProjectOnPlane(fine-pivot,hinge);
            float requested=mix*reach*Mathf.Clamp(Vector3.SignedAngle(v,d,hinge)*gain,lo,hi);
            previous=Mathf.MoveTowards(previous,requested,dt*80);
            f.AddWorldRotation(joint,hinge,previous);
        }
        Correct(kn,inward,ref spread,-8,8,.95f);
        Correct(kn,hingeAxis,ref proximal,-11,14,.66f);
        Correct(mid,hingeAxis,ref middle,-11,17,.69f);
        Correct(end,hingeAxis,ref distalBend,-4,10,.6f);
        // Mechanical interference in one isolated control, downstream of the
        // requested stroke. No change to the canvas, hit test or output mask.
        if(clamp)
        {
            var hinge=Vector3.Cross(P(f,mid)-P(f,kn),Palm(f,pen.Left)).normalized;
            f.AddWorldRotation(kn,hinge,39*mix);
            f.AddWorldRotation(mid,hinge,48*mix);
            f.AddWorldRotation(end,hinge,25*mix);
        }
        f.SetRotation(a,Quaternion.Slerp(u,f.GetRotation(a),mix));
        f.SetRotation(b,Quaternion.Slerp(l,f.GetRotation(b),mix));
        f.SetRotation(h,Quaternion.Slerp(w,f.GetRotation(h),mix));
    }
}
#endif
