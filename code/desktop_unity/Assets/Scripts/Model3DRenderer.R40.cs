#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M4;
using H=UnityEngine.HumanBodyBones;
using Draft=FxRuntime.PlanDraft;
using Frame=FxRuntime.PlanFrame;

public static partial class FxRuntime
{
    internal static readonly FxPort<Func<R40Orrery>> InkPort40=new FxPort<Func<R40Orrery>>("trial/volume40");
    [FxExport("ink.armillary40")]
    static FxUnit Globe40()=>FxUnit.Provide("ink.armillary40",FxDomain.Startup,InkPort40,_=>()=>new R40Orrery());
    [FxExport("plan.orbit40")]
    static FxUnit Orbit40()=>FxPlan.Legacy("plan.orbit40",null,LifePlan,
        (host,f,d)=>((Model3DRenderer)host).OrbitProposal40(f));
}

internal struct R40Intent
{
    public int Frame;
    public R39Request Hand;
    public bool Block;
    public float Open, Direction;
}

// Carry the original distal-joint solver as a private skill, with a single
// registered pose writer. The scorer sees neither the steering nor the block.
internal sealed class R40Gesture : IPoseLayer
{
    [FxExport("pose.cast40")]
    static FxUnit Create()=>FxPose.Extra("pose.cast40","brush39",()=>new R40Gesture());
    public int Order=>20;
    R39Hand pen=new R39Hand();
    int lastCast=-1;
    bool leftPen;
    float bias, spread, precision;
    static Vector3 At(PoseFrame f,H h)=>f.WorldMatrix(h).GetColumn(3);
    public void ApplyPose(PoseFrame f)
    {
        var v=f.Cast40;
        if(v.Frame!=Time.frameCount || f.PoiseTick37!=Time.frameCount || !f.PoiseFree37 ||
            f.LeftHandSupport.Weight>0 || f.RightHandSupport.Weight>0)
        { bias=spread=precision=0;return; }
        var h=v.Hand;
        if(h.Bilateral && (lastCast!=v.Frame-1 || h.LeftPen!=leftPen))
        {
            // A new cast cannot inherit a cursor or pressure from the other hand.
            bias=spread=precision=0;
            pen=new R39Hand();
        }
        lastCast=v.Frame;
        leftPen=h.LeftPen;
        var writing=new R39Arm(h.LeftPen);
        var holding=new R39Arm(!h.LeftPen);
        float side=h.LeftPen?-1:1;
        float dt=Mathf.Min(.06f,Time.unscaledDeltaTime);
        float reach=h.Hold?Mathf.Clamp(side*(h.Point.x-h.Anchor.x)*1.65f+.55f,-.52f,.8f):0;
        bias=Mathf.MoveTowards(bias,reach,dt*1.45f);
        spread=Mathf.MoveTowards(spread,h.Hold?v.Open:0,dt*1.6f);
        f.AddWorldRotation(H.Spine,Vector3.up,-7*bias*side);
        f.AddWorldRotation(H.Chest,Vector3.up,-12*bias*side);
        f.AddWorldRotation(H.Chest,Vector3.forward,(-4*bias+3*spread*v.Direction)*side);
        f.AddWorldRotation(writing.Shoulder,Vector3.up,-5*bias*side);
        f.AddWorldRotation(holding.Shoulder,Vector3.forward,5*spread*side);
        h.Anchor+=spread*new Vector3(side*(h.Bilateral?.143f:.190f),.104f,.022f);
        if(v.Block)
        {
            // Interfere with the arm after the proposal, not with the hit mask.
            h.Point=h.Anchor+new Vector3(-.47f,-.06f,-.045f);
            h.Constrain=true;
        }
        f.Brush39=h;
        pen.ApplyPose(f);
        precision=Mathf.MoveTowards(precision,h.Draw?1:0,dt*3.4f);
        if(precision>0 && f.HasBone(writing.Little) && f.HasBone(writing.Middle) &&
            f.HasBone(writing.Index))
        {
            // Keep the index free. The two trailing fingers close as the
            // sleeve opens, retaining a narrow, legible pointing silhouette.
            var across=side*(At(f,writing.Little)-At(f,writing.Index)).normalized;
            float w=precision*(.65f+.35f*spread);
            f.AddWorldRotation(writing.Ring,across,17*w);
            f.AddWorldRotation(writing.RingJoint,across,20*w);
            f.AddWorldRotation(writing.Little,across,19*w);
            f.AddWorldRotation(writing.LittleJoint,across,23*w);
        }
    }
}

public partial class Model3DRenderer
{
    sealed class Lab40 : IDisposable
    {
        internal readonly R40Orrery Ink;
        internal readonly R40Orbit Field;
        internal readonly R39Brush Brush;
        internal readonly R40Spill Light;
        internal readonly StreamWriter Log;
        internal readonly Vector3 Origin;
        internal readonly string Trial;
        internal Vector3 Tip, Destination;
        internal int Last=-1;
        internal bool Permit, Visible, Viewer, Interrupt, Block;
        internal float Opacity, GoalRadius, ShowTime, Strength;
        internal bool Reverse=>Trial=="reverse";
        internal bool Offering=>Field.State==R40Orbit.Task.Show && Viewer && Field.Radius<.622f;
        internal Lab40(Animator rig,Camera camera,Vector3 chest,R40Orrery ink)
        {
            Trial=Environment.GetEnvironmentVariable("FX_ORBIT40")??"";
            Origin=chest;
            Ink=ink;
            Field=new R40Orbit(Ink.Points,chest+new Vector3(.173f,.021f,-.212f),Reverse);
            Light=new R40Spill(rig,camera);
            Brush=new R39Brush(rig);
            var dir=DataPathConfig.DataRoot;
            using(var points=new StreamWriter(Path.Combine(dir,"volume40.csv")))
            {
                points.WriteLine("x,y,z");
                foreach(var v in ink.Points) points.WriteLine(FormattableString.Invariant($"{v.x:R},{v.y:R},{v.z:R}"));
            }
            Log=new StreamWriter(Path.Combine(dir,"orbit40.csv"));
            Log.WriteLine("frame,t,task,before,count,new,n,retries,tipX,tipY,tipZ,leadX,leadY,leadZ,valid,solved,block,pause,touch,angle,open,ix,iy,iz,sx,sy,sz,rot,wx,wy,wz,radius,qx,qy,qz,qw,yaw,viewer,light,brightness,opacity,vx,vy,vz");
        }
        public void Dispose() { Log.Dispose();Ink.Dispose();Light.Dispose(); }

        // Only the observer, work interruption and requested free space are
        // supplied by this isolated fixture. It has no way to advance the ink.
        internal void Inputs(float t)
        {
            Block=Trial=="reverse" && t>=6 && t<13;
            Interrupt=Trial=="reverse" && t>=18 && t<24;
            Viewer=Field.State==R40Orbit.Task.Show && ShowTime<9;
            Destination=Origin+new Vector3(.89f,.055f,-.44f);
            GoalRadius=.635f;
            if(Trial=="reverse")
            {
                if(t>=91 && t<114)
                {
                    Destination=Origin+new Vector3(.09f,-.045f,.67f);
                    GoalRadius=.43f;
                }
                else if(t>=114 && t<134)
                {
                    Destination=Origin+new Vector3(.09f,-.045f,-.67f);
                    GoalRadius=.43f;
                }
            }
        }
        internal void Save(float t,R40Orbit.Task before,Vector3 lead,bool ok,bool solved,float yaw,Vector3 bounds)
        {
            var f=Field;
            var p=Tip-f.Hub;
            var c=f.Centre-Origin;
            var i=f.Impulse;
            var s=f.Spin;
            var q=f.Attitude;
            Log.WriteLine(FormattableString.Invariant($"{Last},{t:F4},{f.State},{before},{f.Count},{f.Added},{f.Total},{f.Retries},{p.x:R},{p.y:R},{p.z:R},{lead.x:R},{lead.y:R},{lead.z:R},{(ok?1:0)},{(solved?1:0)},{(Block?1:0)},{(Interrupt?1:0)},{(f.Contact?1:0)},{f.Angle:R},{f.Opened:R},{i.x:R},{i.y:R},{i.z:R},{s.x:R},{s.y:R},{s.z:R},{f.Travel:R},{c.x:R},{c.y:R},{c.z:R},{f.Radius:R},{q.x:R},{q.y:R},{q.z:R},{q.w:R},{yaw:F2},{(Viewer?1:0)},{(Light.Ready?1:0)},{Strength:F4},{Opacity:F4},{bounds.x:F4},{bounds.y:F4},{bounds.z:F4}"));
            if (Last%30==0 || f.Added>0) Log.Flush();
        }
    }
    Func<R40Orrery> _ink40;
    Lab40 _orbit40;
    internal Draft OrbitProposal40(Frame f)
    {
        var r=Review38();
        if(_ink40==null) throw new InvalidOperationException("No volume provider");
        if(_orbit40==null)
        {
            _orbit40=new Lab40(_animator,r.Camera,r.Origin,_ink40());
            _bodyPoseCommit.BeforeLayers37+=Prepare40;
            _bodyPoseCommit.PoseCommitted+=Measure40;
            Camera.onPreCull+=Draw40;
        }
        var l=_orbit40;
        l.Inputs(CeilingElapsed);
        var o=f.Observation;
        var globe=l.Field;
        bool show=globe.State==R40Orbit.Task.Show;
        l.Permit=l.Brush.Valid && f.Available && o.Free && !o.Cancel && !o.Revoked && !o.Away &&
            !o.Sense.Flow && !o.Sense.Call && !l.Interrupt && (show || f.Stable) && globe.State!=R40Orbit.Task.Rest;
        var d=Rest38;
        if(l.Permit)
        {
            Vector2 p=Screen38(globe.Goal);
            bool arm=!show || l.Offering;
            d.Plan=new M18Plan { Focus=arm?M18Focus.Hand:M18Focus.Horizon,
                Look=l.Viewer?M18Focus.Viewer:M18Focus.Horizon,FollowWithHead=true,
                X=p.x,Y=p.y,Side=arm?1:0,Reach=arm?.87f:0,Lift=.14f,Spread=.70f,
                Depth=.19f,Bend=.36f,Incline=.07f,HoldTravel=true,Motive="orbit40",Result="none" };
            if(show && !l.Viewer)
            {
                var v=globe.Centre-l.Origin;
                float bearing=Mathf.Atan2(-v.x,-v.z)*Mathf.Rad2Deg;
                float desired=Mathf.Clamp(.72f*bearing,-139,139);
                if(Mathf.Abs(Mathf.DeltaAngle(f.Yaw,desired))>25) d.RoomFacing=desired;
            }
        }
        return Publish38(d);
    }
    void Prepare40(PoseFrame f)
    {
        var l=_orbit40;
        l.Inputs(CeilingElapsed);
        var g=l.Field;
        bool ok=l.Permit && !l.Interrupt && (g.Working || l.Offering) && _m18Plan.Motive=="orbit40" && _m18Plan.Reach>0;
        f.Cast40=new R40Intent { Frame=Time.frameCount,Block=l.Block,Direction=l.Reverse?-1:1,
            Open=g.State==R40Orbit.Task.Open || l.Offering?1:0,
            Hand=new R39Request {Frame=Time.frameCount,Hold=ok,Draw=ok && g.WantsPen,
                Anchor=g.Hub,Point=g.Goal,Offset=l.Brush.Offset} };
    }
    void Measure40(IPoseSource source)
    {
        var l=_orbit40;
        int frame=Time.frameCount;
        if(frame==l.Last) return;
        l.Last=frame;
        var f=_bodyPoseCommit.Frame;
        var g=l.Field;
        float dt=Mathf.Min(Time.unscaledDeltaTime,.06f);
        bool free=f.Cast40.Frame==frame && f.Cast40.Hand.Hold && f.PoiseFree37 &&
            f.PoiseTick37==frame && f.LeftHandSupport.Weight<=0 && f.RightHandSupport.Weight<=0;
        bool solved=f.BrushSolved39==frame;
        bool show=g.State==R40Orbit.Task.Show;
        bool ok=!l.Interrupt && l.Brush.Valid && (show || (l.Permit && free));
        l.Tip=l.Brush.Valid?l.Brush.Tip:Vector3.zero;
        var lead=Palm38(true);
        var prior=g.State;
        g.Observe(frame,l.Tip,lead,ok,solved,dt,l.Destination,l.GoalRadius);
        l.Ink.Trace(l.Tip,ok && solved && !l.Block && (g.Contact || prior==R40Orbit.Task.Open),dt);
        if(show) l.ShowTime+=dt;
        l.Visible=ok && g.State!=R40Orbit.Task.Rest && (show || g.Count>0 || g.Target>=0);
        l.Opacity=Mathf.MoveTowards(l.Opacity,l.Visible?1:0,dt*3);
        l.Strength=l.Trial=="dark"?0:l.Opacity*g.Energy;
        var cam=_trial38.Camera;
        var vp=cam.WorldToViewportPoint(g.Centre);
        float ry=g.Radius/(2*cam.orthographicSize);
        l.Save(CeilingElapsed,prior,lead-g.Hub,ok,solved,Mathf.DeltaAngle(_frontFacingYaw,_smoothYaw),
            new Vector3(Mathf.Min(vp.x,1-vp.x)-ry/cam.aspect,Mathf.Min(vp.y,1-vp.y)-ry,vp.z-g.Radius));
    }
    void Draw40(Camera cam)
    {
        if(cam!=_trial38.Camera) return;
        var l=_orbit40;
        var g=l.Field;
        if(l.Opacity<=0 || l.Last!=Time.frameCount) { l.Light.Hide();l.Ink.Hide();return; }
        Vector3 lamp=g.Centre+g.Attitude*new Vector3(-.42f,.16f,-.26f)*g.Radius;
        Color tint=Color.Lerp(new Color(.20f,.72f,1f),new Color(1,.48f,.16f),
            .5f+.5f*(g.Attitude*Vector3.right).x);
        l.Light.Present(lamp,g.Radius,tint,l.Strength);
        l.Ink.Present(cam,g.Centre,g.Radius,g.Attitude,g.Lit,l.Tip,g.Contact,g.Energy,l.Opacity,Time.unscaledDeltaTime);
    }
    void Close40()
    {
        _ink40=null;
        if(_orbit40==null) return;
        Camera.onPreCull-=Draw40;
        if(_bodyPoseCommit)
        {
            _bodyPoseCommit.BeforeLayers37-=Prepare40;
            _bodyPoseCommit.PoseCommitted-=Measure40;
        }
        _orbit40.Dispose();
        _orbit40=null;
    }
}
#endif
