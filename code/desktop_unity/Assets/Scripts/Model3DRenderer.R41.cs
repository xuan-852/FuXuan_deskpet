#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M4;
using H=UnityEngine.HumanBodyBones;
using Frame41=FxRuntime.PlanFrame;
using Draft41=FxRuntime.PlanDraft;
using static UnityEngine.Mathf;

public static partial class FxRuntime
{
    internal static readonly FxPort<Func<R41Bloom>> Ink41=new FxPort<Func<R41Bloom>>("trial/ink41");
    internal static readonly FxPort<Func<Vector3[],R41Notice>> Think41=new FxPort<Func<Vector3[],R41Notice>>("trial/attention41");
    [FxExport("ink.lotus41")]
    static FxUnit Lotus41()=>FxUnit.Provide("ink.lotus41",FxDomain.Startup,Ink41,_=>()=>new R41Bloom());
    static FxUnit Interest41(string name,bool active)=>FxUnit.Provide(name,FxDomain.Startup,Think41,
        _=>features=>new R41Notice(features,active));
    [FxExport("notice.study41")]
    static FxUnit Explore41()=>Interest41("notice.study41",true);
    [FxExport("notice.centre41")]
    static FxUnit Centre41()=>Interest41("notice.centre41",false);
    [FxExport("plan.study41")]
    static FxUnit Studio41()=>FxPlan.Legacy("plan.study41",null,LifePlan,
        (host,f,d)=>((Model3DRenderer)host).Study41(f));
}

public partial class Model3DRenderer
{
    sealed class Studio41 : IDisposable
    {
        internal readonly R41Bloom Ink;
        internal Pursuit44 Pursuit;
        internal readonly R40Orbit Art;
        internal readonly R41Notice Mind;
        internal readonly R39Brush Brush;
        internal readonly R40Spill Light;
        internal readonly Vector3 Origin;
        internal readonly StreamWriter Log;
        internal readonly bool Change,Interruption,Integrated,Bilateral;
        internal readonly int Side,SupportSide;
        internal float LostAt=-1;
        internal R41Swivel Rotation;
        internal bool Permit,Stable,StopTrip,Hidden,Pause,Request;
        internal float Opacity,ShowTime,Heat,LastDecision,Step,Intensity;
        internal int Last=-1;
        internal long Epoch;
        internal Vector3 Exhibit,Tip,Gaze,GazeVelocity;
        internal bool Tracking;
        internal bool Open=>Art.State==R40Orbit.Task.Show;
        internal Studio47Attention Attention47;
        internal bool Engaged=>Open && (Attention47==null?ShowTime>3.8f:Attention47.Detached && !Attention47.Viewer);
        internal Quaternion Q=>Rotation?.Rotation??Quaternion.identity;
        internal Vector3 At(int id)=>Mind.Position(id,Art.Centre,Art.Radius,Q);
        internal bool Offer=>Open && (Attention47==null?ShowTime<3.1f:!Attention47.Detached);
        internal Studio41(Animator rig,Camera cam,Vector3 origin,R41Bloom ink,Func<Vector3[],R41Notice> brain,bool integrated=false,int exhibitSide=0)
        {
            Origin=origin;
            Ink=ink;
            Mind=brain(ink.Details);
            Light=new R40Spill(rig,cam);
            Bilateral=integrated && exhibitSide!=0;
            Side=Bilateral?exhibitSide:1;
            // Screen right is anatomical left. Keep the supporting palm
            // underneath the near edge and the pen on the opposite arm.
            Brush=new R39Brush(rig,Side<0);
            if(Side<0 && !Brush.Valid) Brush=new R39Brush(rig);
            SupportSide=Brush.Left?-1:1;
            Integrated=integrated;
            var condition=integrated?null:Environment.GetEnvironmentVariable("FX_STUDY41");
            Interruption=condition=="interrupt";
            Change=Interruption || condition=="change";
            var hub=new Vector3(.173f,.021f,-.212f);
            if(Bilateral)
            {
                var eye=rig.GetBoneTransform(H.LeftEye);
                float height=eye ? eye.position.y-origin.y : .27f;
                hub=FxExhibit49.Hub(SupportSide,height);
            }
            Art=new R40Orbit(ink.Points,origin+hub,false,SupportSide,Bilateral?Side:0);
            if(integrated) return;
            var dir=DataPathConfig.DataRoot;
            using (var table=new StreamWriter(Path.Combine(dir,"features41.csv")))
            {
                table.WriteLine("id,x,y,z");
                for(int i=0;i<ink.Details.Length;i++)
                {
                    var p=ink.Details[i];
                    table.WriteLine(FormattableString.Invariant($"{i},{p.x:R},{p.y:R},{p.z:R}"));
                }
            }
            Log=new StreamWriter(Path.Combine(dir,"study41.csv"));
            Log.WriteLine("frame,t,phase,n,total,permit,blocked,missing,steady,walk,shift,yaw,step,face,selected,witnessed,ticket,err,reach,hand,submitted,gap,touch,sweep,done,stepX,stepY,stepZ,tipX,tipY,tipZ,atX,atY,atZ,px,py,pz,cx,cy,cz,r,qx,qy,qz,qw,omega,light,visible,footL,footR,footLY,footRY,wx,wy,wz,ux,uy,uz,heat,drive,gain,cross,eyes,ex,ey,ez,rx,ry,rz,aimed,dt,question,revisited,ax,ay,az,sx,sy,sz,fixX,fixY,fixZ,corrected,beforeDeg,afterDeg,spanL,spanR,bestMargin,candidate,interest");
        }

        // The second fixture changes only the external availability and
        // destination of the display. It sends no attention or movement goals.
        internal void World(float t)
        {
            Pause=(Change && t>=38 && t<43) || Pursuit?.Pause(t)==true;
            if(Interruption && LostAt>=0 && t>=LostAt && t<LostAt+2.4f) Pause=true;
            Hidden=Change && t>=82 && t<89;
            var place=Change?new Vector3(.72f,.015f,-.35f):new Vector3(1.12f,.018f,-.32f);
            if(Change && t>=48 && t<101) place=new Vector3(1.49f,.143f,-.27f);
            if(Change && t>=101) place=new Vector3(.73f,-.066f,-.38f);
            Exhibit=Origin+(Bilateral?FxExhibit49.Centre(Side):place);
        }
        public void Dispose() { Pursuit?.Dispose();Log?.Dispose();Light.Dispose();Ink.Dispose(); }
    }

    Func<R41Bloom> _ink41;
    Func<Vector3[],R41Notice> _think41;
    Studio41 _study41;
    Vector3 _r42HeadAxis;
    R42Reach.Arm SampleArm42(bool left,Vector3 shift)=>new R42Reach.Arm(
        Joint38(left?H.LeftUpperArm:H.RightUpperArm)+shift,
        Joint38(left?H.LeftLowerArm:H.RightLowerArm)+shift,
        Joint38(left?H.LeftHand:H.RightHand)+shift,Pad41(left)+shift);
    void Bind41(FxGraph graph)
    {
        _ink41=CeilingMode=="C" && graph!=null && graph.HasPort(FxRuntime.Ink41)?graph.Read(FxRuntime.Ink41):null;
        _think41=_ink41!=null && graph.HasPort(FxRuntime.Think41)?graph.Read(FxRuntime.Think41):null;
    }
    Vector3 Offset41=>_stage46!=null ?
        (StageCenter-_stage46.RootX)*_modelHeightMeters/Max(1,FuXuan3DDefaults.BasePixelHeight*modelScale)*Vector3.right
        : Shift38*Vector3.right;
    float Clock41=>_stage46!=null ? Time.realtimeSinceStartup-_began46 : CeilingElapsed;
    Vector3 Focus41()
    {
        var l=_study41;
        if(!l.Open) return l.Art.Goal;
        int aim=l.Mind.Reaching>=0?l.Mind.Reaching:l.Mind.Id;
        return (l.Tracking?l.Gaze:l.At(aim))-Offset41;
    }
    bool Eyes41(out Vector3 eye,out Vector3 ray)
    {
        eye=Joint38(H.Head)+Offset41;
        ray=Vector3.zero;
        if(!_r32Left || !_r32Right || _r32Blink<0 || !_meshRenderer) return false;
        eye=(_r32Left.position+_r32Right.position)*.5f+Offset41;
        ray=(_r32Left.rotation*_r32LeftAxis+_r32Right.rotation*_r32RightAxis).normalized;
        return _meshRenderer.GetBlendShapeWeight(_r32Blink)<48 && H45Acuity.Valid(ray);
    }
    void Reconsider44(Studio41 l,long epoch,bool allowed,bool invalidate)
    {
        var m=l.Mind;
        var note=m.Interrupted;
        if(note==null) return;
        if(invalidate || !l.Engaged || l.Hidden || l.Epoch!=epoch)
        { note.Forget();return; }
        float time=Clock41;
        note.Check(true,l.At(note.Handle),time,epoch);
        var turn=l.Rotation;
        if(allowed || turn==null || m.Reaching<0 || m.Reaching!=turn.Handle || m.Question<0) return;
        note.Pause(m.Question,m.Reaching,l.At(m.Reaching),time,epoch,turn.Contact,turn.Sweep);
    }
    internal Draft41 Study41(Frame41 f,bool follow=false)
    {
        var r=Review38();
        return RunStudy41(f,r,follow,false);
    }
    Draft41 RunStudy41(Frame41 f,Trial38 r,bool follow,bool integrated,int exhibitSide=0)
    {
        if(_ink41==null || _think41==null) throw new InvalidOperationException("Missing study provider");
        if(_study41==null)
        {
            _study41=new Studio41(_animator,r.Camera,r.Origin,_ink41(),_think41,integrated,exhibitSide);
            if(follow) _study41.Pursuit=new Pursuit44(_study41.Ink,integrated);
            _bodyPoseCommit.BeforeLayers37+=Prepare41;
            _bodyPoseCommit.PoseCommitted+=Measure41;
            Camera.onPreCull+=Draw41;
        }
        var l=_study41;
        var m=l.Mind;
        l.World(Clock41);
        var o=f.Observation;
        float dt=Clock41-l.LastDecision;
        l.LastDecision=Clock41;
        long epoch=_screenAttention.CurrentControl.Epoch;
        if(epoch!=l.Epoch) {m.Interrupted?.Forget();m.Yield();l.Pursuit?.State.Cancel();l.Rotation?.ResetContact();}
        l.Epoch=epoch;
        l.Permit=l.Brush.Valid && f.Available && o.Free && !o.Cancel && !o.Revoked && !o.Away &&
            !o.Sense.Flow && !o.Sense.Call && !l.Pause && !l.Hidden && (l.Open || f.Stable) &&
            l.Art.State!=R40Orbit.Task.Rest;
        l.Stable=f.Stable && !M17Walking && !o.Walking && _m17.Settled && _m17Drive.Command==null;
        Reconsider44(l,epoch,l.Permit,o.Revoked || o.Away || o.Cancel || !l.Brush.Valid);
        l.StopTrip=!l.Permit && l.Request;
        if(!M17Walking && !_m17Drive.ForPurpose) l.Request=false;
        var d=Rest38;
        l.Step=0;
        if(!l.Permit)
        {
            m.Yield();
            l.Pursuit?.State.Cancel();
            l.Tracking=false;
            l.Rotation?.ResetContact();
            return Publish38(d);
        }
        OfferViewer47(l,f);
        if(l.Engaged && l.Pursuit?.State.Following!=true)
        {
            var shift=Offset41;
            Eyes41(out var eye,out var ray);
            Vector2 limits=l.Bilateral
                ? FxExhibit49.ViewBounds((r.RootX-f.Stage.Left)/f.Ppm,(f.Stage.Right-r.RootX)/f.Ppm,l.Side)
                : new Vector2(Max(-.20f,(.44f*f.Ppm-r.RootX)/Max(1,f.Ppm)),
                    Min(2.16f,(Screen.width-r.RootX-.43f*f.Ppm)/Max(1,f.Ppm)));
            if(m.Body!=null)
            {
                m.Body.Left=SampleArm42(true,shift);
                m.Body.Right=SampleArm42(false,shift);
            }
            m.Think(dt,l.Art.Centre,l.Art.Radius,l.Q,eye,ray,l.Origin.x+shift.x,
                Palm38(true)+shift,Palm38(false)+shift,l.Stable,f.Yaw,o.Drives.Curiosity,o.Drives.RestDrive,
                l.Origin.x+limits.x,l.Origin.x+limits.y,true);
            if(m.Attending && m.Reaching<0 && (m.Move!=0 || Abs(Mathf.DeltaAngle(f.Yaw,m.Facing))>23))
            {
                d.RoomFacing=m.Facing;
                if(m.Move!=0 && l.Stable)
                {
                    d.Approach=m.Move*f.Ppm/Max(1,f.Height);
                    // The daily plan only owns a trip once its locomotor accepts it.
                    l.Request=!integrated;l.Step=m.Move;
                }
            }
        }
        var p=Screen38(Focus41());
        bool make=!l.Open || l.Offer;
        // The private frame has already stripped the off-stage observation.
        // Never reconstruct a viewer from that frame, even during a hand-off.
        bool viewer=!(l.Bilateral && f.Personal.Independent) && (l.Attention47?.Viewer??l.Offer);
        d.Plan=new M18Plan { Look=viewer?M18Focus.Viewer:M18Focus.Horizon,
            Focus=make?M18Focus.Hand:M18Focus.Horizon,FollowWithHead=true,
            X=p.x,Y=p.y,Side=make?l.SupportSide:0,Reach=make?.87f:0,Lift=.14f,Spread=.70f,
            Depth=.19f,Bend=.36f,Incline=.07f,HoldTravel=true,Motive="study41",Result="none" };
        return Publish38(d);
    }

    void Prepare41(PoseFrame f)
    {
        var l=_study41;
        if(l.Integrated && !MayPose46(l,f))
        {
            // Walking to a better viewpoint keeps the world-space object visible.
            // The gait owns the hands and no reach is credited while travelling.
            if(l.Open && l.Permit && _m18Plan.Motive=="study41" &&
                l.Epoch==_screenAttention.CurrentControl.Epoch && !DailyUserActive &&
                !_pet.isDragging && !ScreenOwnsPose && !_m17Call && !_m18Cancel &&
                (Reposition46 || M17Walking || !_m17.Settled))
                return;
            l.Permit=false;
            l.Mind.Yield();
            l.Rotation?.ResetContact();
            l.Pursuit?.State.Cancel();
            return;
        }
        l.World(Clock41);
        var g=l.Art;
        var m=l.Mind;
        bool ok=l.Permit && !l.Hidden && !l.Pause && l.Epoch==_screenAttention.CurrentControl.Epoch;
        Reconsider44(l,_screenAttention.CurrentControl.Epoch,ok,false);
        if(!ok && m.Body!=null && m.Attending)
        {
            m.Yield();
            l.Tracking=false;
            l.Rotation?.ResetContact();
        }
        if(!ok) l.Pursuit?.State.Cancel();
        bool make=ok && (!l.Open || l.Offer);
        f.Cast40=new R40Intent { Frame=Time.frameCount,Direction=1,
            Open=g.State==R40Orbit.Task.Open || l.Offer?1:0,
            Hand=new R39Request {Frame=Time.frameCount,Hold=make,Draw=make && g.WantsPen,
                Anchor=g.Hub,Point=g.Goal,Offset=l.Brush.Offset,LeftPen=l.Brush.Left,Bilateral=l.Bilateral} };
        float yaw=DeltaAngle(_frontFacingYaw,_smoothYaw);
        // A valid, familiar subject can still be admired as a whole.
        // Losing a fine-detail bid never releases the body to neutral.
        bool study=ok && l.Engaged && !m.Passive && m.Attending;
        bool free=study && !M17Walking && _m17.Settled && l.Stable && _m17Drive.Command==null;
        var aim=m.Reaching<0?Focus41():l.At(m.Reaching)-Offset41;
        if(m.Reaching>=0 && l.Rotation.Contact && l.Rotation.Handle==m.Reaching)
            aim+=l.Rotation.Tangent*.070f;
        var trace=l.Pursuit?.State;
        bool follow=study && trace?.Following==true;
        if(follow && trace.Side!=0) aim=trace.Goal-Offset41;
        var local=Quaternion.Euler(0,-yaw,0)*(Focus41()-Joint38(H.Chest));
        f.Study41=new R41Intent { Frame=Time.frameCount,Cast=!l.Open || (l.Attention47==null?l.ShowTime<4.25f:l.Offer),Ready=study,
            Yaw=yaw, Engagement=(m.Id<0?.84f:.68f+.32f*m.Interest)*(free?1:.29f),
            Side=follow?trace.Side:m.Side,Free=free,Local=local,Goal=aim,
            Moving=follow && trace.Side!=0?new R44Pad(trace.Tip-Offset41):default,
            Observing=follow && !trace.Departed && trace.Side==0,
            Contact=follow?trace.Landed:l.Rotation?.Contact==true,
            Look=new R42Look { Owns=study && _m22AimFrame==Time.frameCount && _m22AimEpoch==l.Epoch &&
                _r32Left && _r32Right && _r42HeadAxis.sqrMagnitude>.5f && !DailyUserActive && !ScreenOwnsPose &&
                !_lookAtController.BenchmarkEyeOwned, Point=Focus41(), Head=_r42HeadAxis,
                Left=_r32LeftAxis,Right=_r32RightAxis } };
    }
    Vector3 Pad41(bool left)
    {
        var end=Joint38(left?H.LeftIndexDistal:H.RightIndexDistal);
        var mid=Joint38(left?H.LeftIndexIntermediate:H.RightIndexIntermediate);
        return end+(end-mid).normalized*.013f;
    }
    void Measure41(IPoseSource source)
    {
        var l=_study41;
        int frame=Time.frameCount;
        if(frame<=l.Last) return;
        l.Last=frame;
        var f=_bodyPoseCommit.Frame;
        var g=l.Art;
        var m=l.Mind;
        float gap=Time.unscaledDeltaTime,dt=Min(gap,.06f);
        bool free=f.Study41.Frame==frame && f.PoiseFree37 && f.PoiseTick37==frame &&
            f.LeftHandSupport.Weight<=0 && f.RightHandSupport.Weight<=0;
        bool open=l.Open;
        bool ok=l.Permit && !l.Hidden && !l.Pause && l.Epoch==_screenAttention.CurrentControl.Epoch;
        // Retain the exhibit during publication latency. No point, turn,
        // gaze or completion credit from a previous ticket or motor goal.
        var actor = _actor47;
        if (ok && l.Integrated && actor != null && actor.Last.Continuous &&
            (!actor.Grant || _m17 == null || source != _motion ||
             !_execution51.CanMeasure(actor.Last.Ticket,l.Epoch,
                  _m17.RequestedGeneration,_m17.PublishedGeneration)))
        {
            if (l.Ink.Inertial52 && open && ExhibitClock52.Coast(l.Rotation, gap))
            {
                // Keep the display moving, never grant a stroke or age the ticket.
                // Clear the touch differentiator as well as the swivel's handle.
                l.Ink.AfterPose(frame,Clock41,gap,false,true,false,false,-1,0,Vector3.zero,
                    g.Centre,g.Radius,l.Q,g.Lit);
                l.Heat*=Exp(-gap*2.9f);
                l.Intensity=l.Opacity*Clamp01(.82f*g.Energy+.30f*l.Heat);
                FxRuntime.Report("exhibit-inertia","coast");
            }
            return;
        }
        bool valid=ok && (open || free && f.Cast40.Hand.Hold);
        var shift=Offset41;
        var lead=Palm38(l.SupportSide>0);
        var tip=l.Brush.Valid?l.Brush.Tip:Vector3.zero;
        bool solved=f.BrushSolved39==frame;
        var before=g.State;
        g.Observe(frame,tip,lead,valid,solved,dt,l.Exhibit,FxExhibit49.Radius);
        if(l.Open && l.Rotation==null) l.Rotation=new R41Swivel(g.Spin);
        int id=m.Reaching,side=m.Side;
        bool fresh=ok && free && open && id>=0 && f.Touched41==frame && f.Study41.Free && gap<=.06f;
        var hit=l.At(id);
        var active=l.Rotation;
        var q=l.Q;
        bool eyes=Eyes41(out var eye,out var ray);
        if(open)
        {
            tip=Pad41(side>0)+shift;
            if(ok) l.ShowTime+=dt;
            if(l.Engaged && ok)
            {
                if(!l.Tracking) { l.Gaze=g.Centre;l.GazeVelocity=Vector3.zero; }
                l.Tracking=true;
                bool pursuing=l.Pursuit?.State.Following==true;
                var goal=pursuing?l.Pursuit.State.Fix:l.At(id>=0?id:m.Id);
                l.Gaze=Vector3.SmoothDamp(l.Gaze,goal,ref l.GazeVelocity,pursuing?.061f:.21f,1.45f,dt);
            }
            var desired=R41Notice.TurnFor(l.At(m.Question)-g.Centre,hit-g.Centre,eye-g.Centre);
            if(!ok)
            {
                // Retraction is still visible. Preserve spin until the light is gone.
                bool afterglow = l.Ink.Inertial52 && l.Integrated && !l.Permit &&
                    !l.Pause && !l.Hidden && l.Opacity > .001f && l.Epoch == _screenAttention.CurrentControl.Epoch;
                if (afterglow) ExhibitClock52.Coast(active, gap);
                else active.ResetContact();
            }
            else if (l.Ink.Inertial52 && gap > .06f) ExhibitClock52.Coast(active,gap);
            else active.Advance(dt,id,side,tip,hit,g.Centre,desired,fresh);
            // Test fixture takes control on the frame after the first actual
            // contact. No pose, hand, movement or gaze is specified here.
            if(l.Interruption && l.LostAt<0 && active.Contact) l.LostAt=Clock41;
            m.Witness(ray,l.At(m.Id)-eye,eyes && ok && _m22AimFrame==frame &&
                l.Pursuit?.State.Following!=true && (id<0 || id==m.Id),gap);
        }
        l.Tip=tip-shift;
        bool shine=open?active.Contact && active.Gap<.092f:solved && (g.Contact || before==R40Orbit.Task.Open);
        l.Ink.Trace(l.Tip,ok && shine,dt);
        l.Ink.AfterPose(frame,Clock41,gap,ok,open,fresh && shine,
            active!=null && active.Push.sqrMagnitude>0,id,side,tip,g.Centre,g.Radius,l.Q,g.Lit);
        l.Pursuit?.Hands.Record(this,frame,Clock41,shift-l.Origin);
        if(l.Pursuit!=null && open)
        {
            bool owns=ok && free && f.Study41.Ready && !DailyUserActive && !ScreenOwnsPose;
            l.Pursuit.Read(l,(_stage46??_trial38).Camera,shift,frame,Clock41,gap,owns,f.Study41.Free,
                eyes && f.Study41.Look.Owns && _m22AimFrame==frame,eye,ray,
                f.Study41.Free?f.Study41.Side:0,owns && f.Touched41==frame && f.Study41.Free,
                SampleArm42(true,shift),SampleArm42(false,shift),f.Study41);
        }
        float fade = !l.Permit && l.Attention47 != null ? 1.15f : 3.2f;
        l.Opacity=MoveTowards(l.Opacity,ok && g.State!=R40Orbit.Task.Rest && (open || g.Count>0)?1:0,dt*fade);
        l.Heat=Max(l.Heat*Exp(-dt*2.9f),shine?1:0);
        l.Intensity=l.Opacity*Clamp01(.82f*g.Energy+.30f*l.Heat);
        if(id>=0 && active!=null && active.Sweep>.058f) m.EndReach(true);
        WitnessStudio47(l,frame,ok);
        if(l.Integrated) { Receipt46(l,frame); return; }
        var delta=active?.Push??Vector3.zero;
        var originEye=eye-l.Origin;
        var c=g.Centre-l.Origin;
        var t=tip-l.Origin;
        var a=hit-l.Origin;
        var target=Focus41()+shift-l.Origin;
        var fixation=f.Study41.Look.Point+shift-l.Origin;
        var wl=Joint38(H.LeftHand)-Joint38(H.Chest);
        var wr=Joint38(H.RightHand)-Joint38(H.Chest);
        var fl=Joint38(H.LeftFoot)-l.Origin+shift;
        var fr=Joint38(H.RightFoot)-l.Origin+shift;
        float yaw=DeltaAngle(_frontFacingYaw,_smoothYaw);
        l.Log.WriteLine(FormattableString.Invariant($"{frame},{Clock41:F4},{g.State},{g.Count},{g.Total},{(ok?1:0)},{(l.Pause?1:0)},{(l.Hidden?1:0)},{(l.Stable?1:0)},{(M17Walking?1:0)},{shift.x:R},{yaw:F3},{l.Step:R},{m.Facing:F2},{m.Id},{m.Confirmed},{m.Ticket},{m.Error:F2},{id},{side},{(fresh?1:0)},{active?.Gap??9:R},{(active?.Contact==true?1:0)},{active?.Sweep??0:R},{m.Corrections},{delta.x:R},{delta.y:R},{delta.z:R},{t.x:R},{t.y:R},{t.z:R},{a.x:R},{a.y:R},{a.z:R},{target.x:R},{target.y:R},{target.z:R},{c.x:R},{c.y:R},{c.z:R},{g.Radius:R},{q.x:R},{q.y:R},{q.z:R},{q.w:R},{active?.Spin.magnitude??0:R},{l.Intensity:F3},{l.Opacity:F3},{fl.x:R},{fr.x:R},{fl.y:R},{fr.y:R},{wl.x:R},{wl.y:R},{wl.z:R},{wr.x:R},{wr.y:R},{wr.z:R},{l.Heat:F3},{m.Evidence:F3},{m.Benefit:F3},{m.Crossings},{(eyes?1:0)},{originEye.x:R},{originEye.y:R},{originEye.z:R},{ray.x:R},{ray.y:R},{ray.z:R},{(_m22AimFrame==frame?1:0)},{dt:R},{m.Question},{m.Revisited},{active?.Angles.x??0:R},{active?.Angles.y??0:R},{active?.Angles.z??0:R},{active?.Spin.x??0:R},{active?.Spin.y??0:R},{active?.Spin.z??0:R},{fixation.x:R},{fixation.y:R},{fixation.z:R},{(f.Study41.Applied?1:0)},{f.Study41.Before:F3},{f.Study41.After:F3},{m.Body?.Left.Span??0:F4},{m.Body?.Right.Span??0:F4},{m.Body?.BestMargin??-1:F4},{m.Body?.Candidate??-1},{m.Body?.Interest??0:F3}"));
        if(frame%24==0 || delta.sqrMagnitude>0) l.Log.Flush();
    }
    void Draw41(Camera camera)
    {
        if(camera!=(_stage46??_trial38)?.Camera) return;
        var l=_study41;
        if (DrawRelease47(camera,l)) return;
        if(l.Last!=Time.frameCount || l.Opacity<=0 || (l.Integrated && !l.Permit))
        {l.Light.Hide();l.Ink.Hide();ReportExhibit49(null,null,0);return;}
        var g=l.Art;
        var centre=g.Centre-Offset41;
        var glow=centre+l.Q*new Vector3(-.15f*l.Side,.15f,-.12f)*g.Radius;
        Color tint=Color.Lerp(new Color(.76f,.54f,1),new Color(1,.58f,.29f),.35f+.56f*l.Heat);
        l.Light.Present(glow,g.Radius,tint,l.Intensity);
        l.Ink.Present(camera,centre,g.Radius,l.Q,g.Lit,l.Tip,l.Heat>.62f,Clamp01(g.Energy+.17f*l.Heat),l.Opacity,Time.unscaledDeltaTime);
        ReportExhibit49(l,camera,l.Opacity);
    }
    void Close41()
    {
        if (_stage46==null) { _ink41=null;_think41=null; }
        if(_study41==null) return;
        if(_bodyPoseCommit)
        {
            _bodyPoseCommit.BeforeLayers37-=Prepare41;
            _bodyPoseCommit.PoseCommitted-=Measure41;
        }
        Camera.onPreCull-=Draw41;
        _study41.Dispose();_study41=null;
    }
}
#endif
