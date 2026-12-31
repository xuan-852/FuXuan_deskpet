#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using static UnityEngine.Mathf;

public static partial class FxRuntime
{
    [FxExport("plan.follow44")]
    static FxUnit Studio44()=>FxPlan.Legacy("plan.follow44",null,LifePlan,
        (host,f,d)=>((Model3DRenderer)host).Study41(f,true));
}

public partial class Model3DRenderer
{
    // Optional subject arbitration for a light field. Retains the
    // R41/R42 posture writer and its single BodyPoseCommit boundary.
    sealed class Pursuit44:IDisposable
    {
        internal readonly R44Follow State=new R44Follow();
        internal readonly StreamWriter Report;
        internal readonly R44Hands Hands;
        readonly string probe;
        float pauseAt=-1;
        internal Pursuit44(R41Bloom ink,bool integrated=false)
        {
            if(ink==null || !ink.HasField44 || (!integrated && CeilingProbe.Mode!="C"))
                throw new InvalidOperationException("Need a permitted light field");
            Hands=new R44Hands(integrated);
            if(integrated) return;
            probe=Environment.GetEnvironmentVariable("FX_PROBE44");
            Report=new StreamWriter(Path.Combine(DataPathConfig.DataRoot,"track44.csv"));
            Report.WriteLine("frame,t,owns,still,available,eyes,seenId,used,hand,applied,selected,side,dwell,seen,angle,gap,margin,landed,launch,departed,hold,px,py,pz,vx,vy,vz,ox,oy,oz,tx,ty,tz,separation,count,landings,dim,roomL,roomR,observing,rejoined,returning,progress,subject,handle,saved,reviewed,bids");
        }
        public void Dispose() { Report?.Dispose(); Hands.Dispose(); }
        internal bool Pause(float t)=>pauseAt>=0 && t>=pauseAt && t<pauseAt+2.4f;

        internal void Read(Studio41 studio,Camera cam,Vector3 offset,int frame,float time,float dt,
            bool owns,bool steady,bool eyes,Vector3 eye,Vector3 ray,int submittedHand,bool applied,
            R42Reach.Arm left,R42Reach.Arm right,R41Intent pose)
        {
            var m=studio.Mind;
            int used=State.Id;
            var o=new R44Follow.Observer { Eye=eye,Ray=ray,Left=left,Right=right,Yaw=pose.Yaw,
                Owns=owns && studio.Engaged,Still=steady,Eyes=eyes,Centre=studio.Art.Centre,
                Available=m.Attending && !m.Passive && m.Reaching<0 && !studio.Request,
                Applied=applied, Hand=submittedHand };
            var point=studio.Ink.Choose44(used,in o,studio.Art.Lit,cam,offset,out var quiet);
            State.Update(frame,dt,in o,in point,quiet);
            studio.Ink.Receive44(State,Clamp(dt,0,.06f));
            if(Report==null) return;
            // Isolated availability changes are external to the planner.
            // They occur after a proposal or a geometric receipt, never
            // direct the observer to a point, and cannot request contact.
            if(pauseAt<0 && ((probe=="lift" && State.Side!=0) || (probe=="touch" && State.Landed)))
                pauseAt=time;
            var p=point.Id<0?Vector3.zero:point.P-studio.Origin;
            float roomLeft=point.Id<0?-1:left.Margin(point.P,Vector3.zero);
            float roomRight=point.Id<0?-1:right.Margin(point.P,Vector3.zero);
            var v=point.V;
            var a=eye-studio.Origin;
            var tip=submittedHand==0?Vector3.zero:o.Arm(submittedHand).Pad-studio.Origin;
            Report.WriteLine(FormattableString.Invariant($"{frame},{time:F4},{(o.Owns?1:0)},{(steady?1:0)},{(o.Available?1:0)},{(eyes?1:0)},{point.Id},{used},{submittedHand},{(applied?1:0)},{State.Id},{State.Side},{State.Dwell:F4},{(State.Seen?1:0)},{State.Error:F3},{State.Distance:R},{State.Margin:R},{(State.Landed?1:0)},{(State.Launched?1:0)},{(State.Departed?1:0)},{State.Hold:F4},{p.x:R},{p.y:R},{p.z:R},{v.x:R},{v.y:R},{v.z:R},{a.x:R},{a.y:R},{a.z:R},{tip.x:R},{tip.y:R},{tip.z:R},{point.Separation:R},{State.Count},{State.Landings},{(quiet?1:0)},{roomLeft:R},{roomRight:R},{(pose.Observing?1:0)},{(pose.Rejoined?1:0)},{(pose.Returning?1:0)},{pose.Progress44:F4},{m.Interrupted?.Subject??-1},{m.Interrupted?.Handle??-1},{m.Interrupted?.Saved??0},{m.Interrupted?.Seen??0},{m.Interrupted?.Bids??0}"));
            if(frame%24==0 || State.Launched) Report.Flush();
        }
    }
}
#endif
