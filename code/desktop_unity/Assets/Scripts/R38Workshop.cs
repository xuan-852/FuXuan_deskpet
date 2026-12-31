#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using FuXuanPet.Core.M4;

// One finite studio study, no idle scheduler. Shape work advances only while
// the measured carrier has actually raised her palm. A lost hold drains it.
internal sealed class R38Workshop
{
    enum Work { Invite, Gather, Inspect, Detail, Reflect, Release, Done }
    Work step;
    float work, visible, carriage, detail, fatigue;
    bool permitted;
    public bool Active => step != Work.Done;
    public bool Sculpt => step == Work.Detail;
    public string State => step.ToString();
    public float Bloom => Mathf.SmoothStep(0,1,visible);
    public float Turn { get; private set; }
    public float Revise => Mathf.SmoothStep(0,1,detail);

    public void Observe(Vector3 lead, Vector3 other, float dt)
    {
        if (!Active) return;
        float support = permitted ? Mathf.InverseLerp(-.37f,-.19f,lead.y) *
            Mathf.InverseLerp(.08f,.22f,lead.x) : 0;
        carriage = Mathf.MoveTowards(carriage,support,dt*2);
        fatigue += dt;
        if (fatigue > 136 || (!permitted && visible > 0)) step = Work.Release;
        if (carriage < .15f && step != Work.Release)
        {
            visible = Mathf.Max(0,visible-dt*.36f);
            if (visible <= 0) step = Work.Invite;
            return;
        }
        work += dt*carriage;
        switch (step)
        {
            case Work.Invite: step=Work.Gather; work=0; break;
            case Work.Gather:
                visible = Mathf.MoveTowards(visible,1,dt*carriage/6);
                if (visible >= 1) { step=Work.Inspect; work=0; }
                break;
            case Work.Inspect:
                Turn = Mathf.SmoothStep(0,.58f,work/13);
                if (work > 14) { step=Work.Detail; work=0; }
                break;
            case Work.Detail:
                float reach = Mathf.InverseLerp(-.21f,-.035f,other.y);
                detail = Mathf.MoveTowards(detail,1,dt*reach*carriage/9);
                Turn = Mathf.SmoothStep(.58f,-.50f,detail);
                if (detail >= 1 || work > 23) { step=Work.Reflect; work=0; }
                break;
            case Work.Reflect:
                Turn = Mathf.MoveTowards(Turn,0,dt*.041f*carriage);
                if (work > 21) step=Work.Release;
                break;
            case Work.Release:
                visible = Mathf.MoveTowards(visible,0,dt*.18f);
                if (visible <= 0) step=Work.Done;
                break;
        }
    }

    public void Propose(FxRuntime.PlanFrame frame,ref FxRuntime.PlanDraft draft,Vector2 projected)
    {
        var s = frame.Observation;
        permitted = frame.Available && s.Free && !s.Cancel && !s.Revoked && !s.Away &&
            !s.Sense.Flow && !s.Sense.Call && frame.Stable;
        if (!permitted || !Active) return;
        draft.Plan = new M18Plan {
            Focus=M18Focus.Hand, Look=M18Focus.Horizon, FollowWithHead=true,
            X=projected.x,Y=projected.y, Side=1, Reach=.87f, Lift=.13f + .18f*Turn,
            Spread=.78f + .16f*Turn, Depth=.18f, Bend=.38f, Incline=.09f,
            HoldTravel=true, Motive="shape38",Result="none" };
    }
}
#endif
