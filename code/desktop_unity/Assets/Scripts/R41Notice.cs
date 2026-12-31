#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using UnityEngine;
using static UnityEngine.Mathf;

// All positions use the same stationary stage, +x right, -z toward the viewer.
// Features are persistent addresses on the object. The controller has no
// access to the trial, media time or to the desired motor pose.
public sealed class R41Notice
{
    readonly ResidentAttention mind=new ResidentAttention();
    readonly Vector3[] detail, previous;
    readonly ResidentObservation[] candidates;
    readonly float[] studied, effort, strainOfView;
    readonly Vector3[] previousView;
    readonly int[] attempted;
    readonly Vector3[] heldAt;
    // Repeating a manipulation requires a different question or a new
    // view of the object. Rest and elapsed time alone never clear a miss.
    public static bool NewView(Vector3 was,Vector3 now)
        => (now-was).sqrMagnitude>.215f*.215f;
    readonly bool enabled;
    int prior=-1, pending=-1, reach=-1, question=-1, candidate=-1;
    float review;
    public int Question {get;private set;}=-1;
    public int Revisited {get;private set;}
    // Linearized change in visibility of one feature for a tangential
    // displacement at another (the reachable handle). World coordinates.
    public static Vector3 TurnFor(Vector3 feature,Vector3 handle,Vector3 toward)
    {
        var gradient=Vector3.Cross(feature.normalized,toward.normalized);
        return Vector3.Cross(gradient,handle.normalized);
    }
    long receipt;
    float attention, interest, dwell, strain, best=9, stalled, departure, fatigue;
    bool initialized;
    float leftView,rightView,viewLoad;
    public float Benefit {get;private set;}
    public int Crossings {get;private set;}
    public bool Visible(int id)=>id>=0 && id<candidates.Length && candidates[id].Visible;
    public int Id=>mind.TargetId;
    public int Confirmed=>mind.ConfirmedId;
    public int Reaching=>reach;
    public int Side {get;private set;}
    public float Move {get;private set;}
    public float Facing {get;private set;}
    public float Evidence {get;private set;}
    public bool Attending {get;private set;}
    public float Error {get;private set;}=180;
    public float Interest=>attention;
    public bool Passive=>!enabled;
    public long Ticket=>mind.Ticket;
    public int Corrections {get;private set;}
    internal readonly R42Reach Body;
    internal R44Return Interrupted;
    public R41Notice(Vector3[] details,bool active,R42Reach body=null)
    {
        if(details==null || details.Length==0) throw new ArgumentException("missing features");
        foreach(var d in details) if(!(d.sqrMagnitude<=1.0002f)) throw new ArgumentException("invalid feature");
        enabled=active;
        Body=body;
        detail=(Vector3[])details.Clone();
        candidates=new ResidentObservation[detail.Length];
        previous=new Vector3[detail.Length];
        studied=new float[detail.Length];
        effort=new float[detail.Length];
        strainOfView=new float[detail.Length];
        attempted=new int[detail.Length];
        heldAt=new Vector3[detail.Length];
        previousView=new Vector3[detail.Length];
    }

    public Vector3 Position(int id,Vector3 centre,float radius,Quaternion q)
        =>id<0?centre:centre+q*detail[id]*radius;

    public void Witness(Vector3 ray, Vector3 toward, bool valid,float dt)
    {
        Error=180;
        if(!valid || Id<0 || !H45Acuity.Valid(ray) || !(toward.sqrMagnitude>.0001f) ||
            !(dt>0 && dt<.10f))
        { dwell=0; pending=-1;return; }
        Error=Vector3.Angle(ray,toward);
        if(Error>23f) {dwell=0;pending=-1;return;}
        dwell+=dt;
        if(dwell>=.10f) {pending=Id;receipt=mind.Ticket;}
    }

    public void Yield()
    {
        mind.Step(41,.25f,null,new RestAttentionContext { UserPreempted=true });
        Move=interest=dwell=attention=0;
        reach=prior=pending=question=candidate=Question=-1;
        review=0;
        Side=0;
        Attending=initialized=false;
        Evidence=0;
    }

    public void EndReach(bool success)
    {
        if(reach<0) return;
        effort[reach]=success?1f:.78f;
        fatigue=success?1:.72f;
        if(success) {Corrections++; review=3.25f;}
        else {Question=-1;review=0;}
        interest=0;
        candidate=question=-1;
        reach=-1;
        Side=0;
    }

    public void Think(float dt,Vector3 centre,float radius,Quaternion q,Vector3 eye,Vector3 ray,
        float bodyX,Vector3 left,Vector3 right,bool stable,float yaw,float curiosity,float rest,
        float minX,float maxX,bool allowed)
    {
        Move=Benefit=0;
        if(!allowed || !(radius>.05f && radius<.88f) || !(centre.sqrMagnitude<1e8f)
            || !(dt>0 && dt<=.5f) || !(eye.sqrMagnitude<1e8f))
        { Yield();return; }
        Attending=true;
        var toCentre=centre-eye;
        var bearing=Atan2(-toCentre.x,-toCentre.z)*Rad2Deg;
        Facing=Clamp(.76f*bearing,-92,92);
        if(!enabled) return;
        if(Body!=null) {Body.Candidate=-1;Body.BestMargin=-1;Body.Interest=0;}
        if(Body!=null && stable)
        {
            float clear=R42Reach.Clearance(eye,centre,radius,bodyX,minX,maxX);
            if(Abs(clear)>.19f)
            {
                EndReach(false);
                Move=clear;
                departure=6.5f;
                interest=0;
                return;
            }
        }
        float drive=Clamp01(.78f+.24f*curiosity-.32f*rest);
        float side=centre.x>=bodyX?1f:-1f;
        departure=Max(0,departure-dt);
        fatigue=Max(0,fatigue-dt*.132f);
        for(int i=0;i<detail.Length;i++)
        {
            var p=Position(i,centre,radius,q);
            var d=p-eye;
            float dist=d.magnitude;
            float speed=initialized?(previous[i]-p).magnitude/dt:0;
            float near=1-Clamp01((dist-.35f)/1.35f);
            float facing=Dot((p-centre).normalized,-toCentre.normalized);
            float visible=InverseLerp(-.93f,.4f,facing);
            float quality=H45Acuity.Detail(near,ray,d.normalized,i==Id);
            float unresolved=1-studied[i];
            effort[i]=Max(0,effort[i]-.035f*dt);
            float change=Clamp01(speed*2.4f);
            // A repeatedly missed gaze is a cost, never knowledge. A real
            // change of projection or a better alignment can discharge it.
            if(stable && i==Id && reach<0 && Error<180)
                strainOfView[i]=Clamp01(strainOfView[i]+dt*(Error>23?.21f:-.34f));
            else if(i!=Id)
                strainOfView[i]=Max(0,strainOfView[i]-dt*(.01f+.16f*change));
            float attainable=Lerp(1,.13f,strainOfView[i]);
            // Familiarity can be earned only by alignment. Persistence of
            // the actual object, not time alone, decides the next bid.
            float incentive=.52f*unresolved+.20f*visible+.16f*near;
            float keep=Id>=0 && i!=Id ? Lerp(.46f,1,SmoothStep(0,1,attention)) : 1;
            if(i==Id && attention<.96f) incentive+=.18f;
            if(i==reach) incentive=1;
            candidates[i]=new ResidentObservation {
                Id=i,Visible=dist>.13f && dist<2.6f && visible>.025f,
                Position=p/1.47f,Near=near,Change=change*keep*attainable,
                Detail=quality*(.28f+.72f*visible)*keep*attainable,Resolution=near*quality,
                Known=studied[i],Unfinished=Clamp01(incentive),
                Expense=Clamp01(.46f*(1-near)+.35f*(1-visible)+.45f*effort[i]+.39f*strainOfView[i])
            };
            previous[i]=p;
        }
        if(Question>=0 && reach<0)
        {
            review-=dt;
            if(review<=0 || !candidates[Question].Visible) Question=-1;
        }
        int reviewId=Question;
        if(Interrupted?.Pending==true)
        {
            if(!Visible(Interrupted.Subject) || !Visible(Interrupted.Handle))
                Interrupted.Forget();
            else reviewId=Interrupted.Subject;
        }
        if(reviewId>=0 && candidates[reviewId].Visible)
        {
            // Reinspect the original feature while it is still present,
            // even when the nearer contact belonged to another feature.
            for(int i=0;i<candidates.Length;i++)
            {
                if(i==reviewId)
                {
                    candidates[i].Unfinished=1;
                    candidates[i].Detail=Max(.81f,candidates[i].Detail);
                }
                else {candidates[i].Change*=.23f; candidates[i].Detail*=.23f;}
            }
        }
        initialized=true;
        var bid=mind.Step(41,dt,candidates,RestAttentionContext.Default,pending,receipt);
        pending=-1;
        Evidence=bid.Value;
        Interrupted?.Witness(Id,Confirmed);
        if(Confirmed>=0)
        {
            if(reach<0 && Question==Confirmed && review>0)
            {
                Revisited++;
                Question=-1;
                review=0;
            }
            studied[Confirmed]=Clamp01(studied[Confirmed]+dt*.17f);
            if(stable)
            {
                if(side>0) leftView+=dt; else rightView+=dt;
                viewLoad+=dt*Clamp01(1f-studied[Confirmed]);
            }
        }
        if(prior!=Id) {dwell=0;attention=0;prior=Id;}
        if(Id<0) {EndReach(false);return;}
        attention=Clamp01(attention+dt*(Confirmed==Id?.26f:.145f));
        var target=previous[Id];
        float desired=Atan2(eye.x-target.x,eye.z-target.z)*Rad2Deg;
        Facing=Clamp(LerpAngle(bearing,desired,.46f)*.79f,-98,98);
        if(reach>=0)
        {
            var end=Body!=null?Body.At(Side).Pad:(Side>0?left:right);
            float gap=Vector3.Distance(end,previous[reach]);
            if(Body!=null && Body.At(Side).Margin(previous[reach],Vector3.zero)<-.054f)
            { EndReach(false);return; }
            strain+=dt;
            if(gap+.008f<best) {best=gap;stalled=0;} else stalled+=dt;
            if(!stable || Question<0 || !candidates[Question].Visible || !candidates[reach].Visible || gap>1.06f || strain>3.4f || stalled>1.7f)
                EndReach(false);
            return;
        }
        if(!stable) {interest=0;return;}
        float dx=Abs(centre.x-bodyX);
        float standoff=Body?.Standoff(radius)??radius+.116f;
        float next=Clamp(centre.x-side*standoff,minX,maxX);
        // Compare two views of the same currently unresolved surface. A
        // crossing must buy detail on the other side and pay for travel.
        float other=Clamp(centre.x+side*(standoff+(Body==null?.07f:0)),minX,maxX);
        var n=(target-centre).normalized;
        float Gain(float x)
        {
            var offset=eye+Vector3.right*(x-bodyX)-centre;
            return Dot(n,offset.normalized)-.18f*Abs(x-bodyX);
        }
        // Compare the whole unresolved frontier. The favourite near
        // detail alone cannot reveal the benefit of moving to the far side.
        float farView=side>0?rightView:leftView;
        float mine=side>0?leftView:rightView;
        if(mine>3.4f && farView<1.4f && dx<standoff+.21f &&
            Abs(other-bodyX)<1.48f && (other-centre.x)*side>radius && Crossings<2)
        {
            float predicted=0;
            for(int i=0;i<detail.Length;i++)
            {
                if(!candidates[i].Visible || studied[i]>.82f) continue;
                n=(previous[i]-centre).normalized;
                predicted=Max(predicted,(Gain(other)-Gain(bodyX))*(1-studied[i]));
            }
            Benefit=predicted;
        }
        if(attention>.36f && departure<=0 && fatigue<.32f)
        {
            if(Benefit>.34f) { next=other; Crossings++; }
            if(Abs(next-bodyX)>.315f && (dx>standoff+.26f || dx<standoff-.25f || next==other))
            {
                Move=Clamp(next-bodyX,-1.45f,1.45f);
                departure=6.5f;
                interest=0;
                return;
            }
        }

        // An available near edge is a handle for turning the chosen
        // detail into view. Never pick an unobservable or distant handle.
        if(fatigue>.015f || Abs(DeltaAngle(yaw,Facing))>38 || departure>4.9f) return;
        int pick=-1, hand=0;
        float value=0;
        for(int i=0;i<detail.Length;i++)
        {
            var d=previous[i]-eye;
            bool renewed=Interrupted?.Reconsider(Id,i)==true;
            if(!renewed && attempted[i]==Id+1 && !NewView(previousView[i],target-eye) &&
                !NewView(heldAt[i],d)) continue;
            float gap=Vector3.Distance(previous[i],centre);
            if(!candidates[i].Visible || gap<radius*.44f || d.y<-.57f || d.y>.14f ||
                d.z>.05f || Abs(previous[i].x-bodyX)>.61f || effort[i]>.62f) continue;
            var body=Quaternion.Euler(0,-yaw,0)*(previous[i]-new Vector3(bodyX,eye.y-.215f,eye.z));
            int arm=body.x>=0?1:-1;
            if(Abs(body.x)<.095f) arm=side>0?1:-1;
            float distance=(body-new Vector3(.125f*arm,.073f,0)).magnitude;
            if(body.z>.065f || (Body==null && distance>.56f)) continue;
            var tangent=TurnFor(target-centre,previous[i]-centre,eye-centre);
            if(Body!=null)
            {
                var available=Body.At(arm);
                float margin=available.Margin(previous[i],tangent);
                Body.BestMargin=Max(Body.BestMargin,margin);
                if(margin<0) continue;
                distance=Vector3.Distance(available.Shoulder,previous[i]);
            }
            float predicted=tangent.magnitude;
            if(predicted<.13f) continue;
            float score=.93f-Abs(distance-.39f)*2-.55f*effort[i]-.21f*studied[i]+
                (i==Id?.18f:0)+.23f*candidates[i].Near+.53f*predicted;
            if(renewed) score+=.24f;
            if(score>value){value=score;pick=i;hand=arm;}
        }
        if(pick<0) {interest=0;candidate=question=-1;return;}
        if(candidate!=pick || question!=Id)
        {
            interest=Body==null?0:R42Reach.Continue(interest,candidate==pick,question==Id,dt);
            candidate=pick;question=Id;
        }
        float novelty=1-.65f*studied[pick];
        float urgency=Clamp01(.80f-.42f*candidates[pick].Change+.34f*novelty-.28f*Min(1,viewLoad/10f));
        interest+=dt*drive*value*urgency*(Confirmed>=0?1:.52f);
        if(Body!=null) { Body.Candidate=pick;Body.Interest=interest; }
        if(interest>1.06f)
        {
            Question=Id;
            Interrupted?.Bid(Id,pick);
            attempted[pick]=Id+1;
            heldAt[pick]=previous[pick]-eye;
            previousView[pick]=target-eye;
            reach=pick; Side=hand; best=9; stalled=strain=interest=0;
        }
    }
    static float Dot(Vector3 a,Vector3 b)=>Vector3.Dot(a,b);
}
#endif
