#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M4;
using Draft = FxRuntime.PlanDraft;
using Frame = FxRuntime.PlanFrame;
using H = UnityEngine.HumanBodyBones;

// The target provider only supplies a final drawing and its renderer.
public static partial class FxRuntime
{
    internal static readonly FxPort<Func<R39Ink>> InkPort39=new FxPort<Func<R39Ink>>("trial/ink39");
    static FxUnit Drawing39(string name,bool alternate)=>FxUnit.Provide(name,FxDomain.Startup,
        InkPort39,_=>()=>new R39Ink(alternate));
    [FxExport("ink.wing39")] static FxUnit Wing39()=>Drawing39("ink.wing39",false);
    [FxExport("ink.moon39")] static FxUnit Moon39()=>Drawing39("ink.moon39",true);

    [FxExport("plan.touch39")]
    static FxUnit Touch39()=>FxPlan.Legacy("plan.touch39",null,LifePlan,
        (host,f,d)=>((Model3DRenderer)host).TouchProposal39(f));
}

public partial class Model3DRenderer
{
    sealed class Study39 : IDisposable
    {
        internal readonly R39Ink Ink;
        internal readonly R39Canvas Canvas;
        internal readonly R39Brush Brush;
        internal readonly StreamWriter Receipt;
        internal readonly Vector3 Centre;
        internal Vector3 Tip;
        internal int Last = -1;
        internal bool Permitted, Visible, Mark;
        internal float Pause, Inspect;
        internal Vector3 Aim=>Centre+Canvas.Goal;
        internal bool Available=>Brush.Valid && !Canvas.Exhausted && Inspect<10;
        internal Study39(R39Ink ink,Animator rig,Vector3 origin)
        {
            Ink=ink;
            Canvas=new R39Canvas(ink.Points);
            Brush=new R39Brush(rig);
            // A stationary canvas is essential. Never pull it toward the pen.
            Centre=origin+new Vector3(.202f,.030f,-.224f);
            string dir=DataPathConfig.DataRoot;
            using(var samples=new StreamWriter(Path.Combine(dir,"samples39.csv")))
            {
                samples.WriteLine("x,y,z");
                foreach(var p in ink.Points)
                    samples.WriteLine(FormattableString.Invariant($"{p.x:R},{p.y:R},{p.z:R}"));
            }
            Receipt=new StreamWriter(Path.Combine(dir,"touch39.csv"));
            Receipt.WriteLine("frame,t,vertex,selected,x,y,z,tipX,tipY,tipZ,wristX,wristY,wristZ,leadX,leadY,leadZ,valid,support,solved,clamp,pause,new,total,n,retries,maxHit,flex,compare,coarseX,coarseY,coarseZ");
        }
        internal void Record(int frame,float t,int id,Vector3 point,Vector3 hand,Vector3 lead,
            bool valid,bool support,bool solved,bool clamp,int added,float flex,bool compare,Vector3 coarse)
        {
            var p=Tip-Centre;
            Receipt.WriteLine(FormattableString.Invariant($"{frame},{t:F4},{Brush.Vertex},{id},{point.x:R},{point.y:R},{point.z:R},{p.x:R},{p.y:R},{p.z:R},{hand.x:R},{hand.y:R},{hand.z:R},{lead.x:R},{lead.y:R},{lead.z:R},{(valid?1:0)},{(support?1:0)},{(solved?1:0)},{(clamp?1:0)},{(Pause>0?1:0)},{added},{Canvas.Count},{Ink.Points.Length},{Canvas.Retries},{Canvas.MaxHit:R},{flex:F2},{(compare?1:0)},{coarse.x:R},{coarse.y:R},{coarse.z:R}"));
            if (frame%30==0 || added>0) Receipt.Flush();
        }
        public void Dispose() { Receipt.Dispose(); Ink.Dispose(); }
    }
    Func<R39Ink> _ink39;
    Study39 _touch39;
    // Experimental intervention only, on the isolated empty stage.
    bool Challenge39 => Environment.GetEnvironmentVariable("FX_TOUCH39_CONTROL")=="1";
    bool Interrupt39 => Challenge39 && CeilingElapsed>=23 && CeilingElapsed<29;
    bool Clamp39 => Challenge39 && CeilingElapsed>=7 && CeilingElapsed<15;

    internal Draft TouchProposal39(Frame frame)
    {
        var r=Review38();
        if(_ink39==null) throw new InvalidOperationException("Missing target provider");
        if(_touch39==null)
        {
            _touch39=new Study39(_ink39(),_animator,r.Origin);
            _bodyPoseCommit.BeforeLayers37+=Prepare39;
            _bodyPoseCommit.PoseCommitted+=Measure39;
            Camera.onPreCull+=Display39;
        }
        var study=_touch39;
        var d=Rest38;
        var o=frame.Observation;
        study.Permitted=frame.Available && frame.Stable && o.Free && !o.Cancel && !o.Revoked &&
            !o.Away && !o.Sense.Flow && !o.Sense.Call && !Interrupt39 && study.Available;
        if(study.Permitted)
        {
            var point=Screen38(study.Aim);
            d.Plan=new M18Plan
            {
                Focus=M18Focus.Hand,Look=M18Focus.Horizon,FollowWithHead=true,
                X=point.x,Y=point.y,Side=1,Reach=.87f,Lift=.13f,Spread=.72f,Depth=.19f,
                Bend=.38f,Incline=.08f,HoldTravel=true,Motive="trace39",Result="none"
            };
        }
        return Publish38(d);
    }
    void Prepare39(PoseFrame f)
    {
        var s=_touch39;
        bool ok=s.Permitted && s.Available && !Interrupt39 &&
            _m18Plan.Motive=="trace39" && _m18Plan.Reach>0;
        f.Brush39=new R39Request { Frame=Time.frameCount,Hold=ok,Draw=ok && s.Canvas.Target>=0,
            Point=s.Aim,Anchor=s.Centre,Offset=s.Brush.Offset,Constrain=Clamp39 };
    }
    void Measure39(IPoseSource source)
    {
        var s=_touch39;
        int frame=Time.frameCount;
        if (frame==s.Last) return;
        s.Last=frame;
        var f=_bodyPoseCommit.Frame;
        float dt=Mathf.Min(.08f,Time.unscaledDeltaTime);
        bool ok=f.Brush39.Frame==frame && f.Brush39.Hold && f.PoiseTick37==frame && f.PoiseFree37 &&
            f.LeftHandSupport.Weight<=0 && f.RightHandSupport.Weight<=0 && s.Brush.Valid && !Interrupt39;
        bool solved=f.BrushSolved39==frame;
        var lead=Palm38(true)-s.Centre;
        bool support=lead.y>-.22f && lead.y<-.075f && Mathf.Abs(lead.x)<.105f && Mathf.Abs(lead.z)<.12f;
        s.Tip=s.Brush.Valid?s.Brush.Tip:Vector3.zero;
        int target=s.Canvas.Target;
        var requested=s.Canvas.Goal;
        // The first observation only selects a goal. Thereafter a missing
        // writer, uncommitted pose or lost support can never mark the canvas.
        bool ready=ok && support && (target<0 || solved);
        int added=s.Canvas.Observe(frame,s.Tip-s.Centre,ready,support,dt);
        s.Pause=Interrupt39?1:0;
        s.Mark=added>0;
        s.Visible=ok && support;
        if(s.Canvas.Done && s.Visible) s.Inspect+=dt;
        float flex=0;
        if(s.Brush.Valid)
            flex=Vector3.Angle(Joint38(H.RightIndexIntermediate)-Joint38(H.RightIndexProximal),
                Joint38(H.RightIndexDistal)-Joint38(H.RightIndexIntermediate));
        s.Record(frame,CeilingElapsed,target,requested,Joint38(H.RightHand)-s.Centre,lead,ok,support,solved,
            f.Brush39.Constrain,added,flex,solved && f.BrushFine39,f.BrushCoarse39-s.Centre);
    }
    void Display39(Camera camera)
    {
        if(camera!=_trial38.Camera) return;
        var s=_touch39;
        if (!s.Visible || s.Last!=Time.frameCount) { s.Ink.Hide(); return; }
        float visibility=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(8.8f,10,s.Inspect));
        s.Ink.Present(camera,s.Centre,s.Canvas.Mask,s.Tip,s.Mark,Mathf.Min(.08f,Time.unscaledDeltaTime),visibility);
    }
    void Close39()
    {
        _ink39=null;
        if(_touch39==null) return;
        Camera.onPreCull-=Display39;
        if(_bodyPoseCommit)
        {
            _bodyPoseCommit.BeforeLayers37-=Prepare39;
            _bodyPoseCommit.PoseCommitted-=Measure39;
        }
        _touch39.Dispose();
        _touch39=null;
    }
}
#endif
