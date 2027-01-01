using System;
using Next.Runtime;
using Next.Contracts;

namespace Next.Embodied;

[Export("live.facts")]
public sealed class ResidentSource() : Ingress<ResidentObservation>("facts", "/host/observed");

[Export("live.project")]
public sealed class Project : Component
{
    private readonly Input<ResidentObservation> _facts;
    private readonly Output<ActivitySample> _sample;
    public Project()
    {
        _facts = In<ResidentObservation>("facts", "/host/observed");
        _sample = Out<ActivitySample>("sample", "/local/activity");
    }

    public override void Tick(long tick)
    {
        var s = _facts.Read();
        var k = s.Key;
        if (!k.Valid) return;
        bool invalid = s.Revoked || !s.Valid || !s.OnGround || !float.IsFinite(s.Facing) ||
            !float.IsFinite(s.LeftProgress) || !float.IsFinite(s.RightProgress) || !float.IsFinite(s.Salience) ||
            !float.IsFinite(s.Curiosity) || !float.IsFinite(s.Absorption) || !float.IsFinite(s.RestDrive) ||
            !float.IsFinite(s.SpaceNeed) || !float.IsFinite(s.WorkshopStep) || s.Workshop < 0 ||
            s.Target < 0 || s.Private && !s.Away;
        bool permitted = !invalid && s.Free && !s.Cancel && (!s.Away || s.Private) && !s.Call && !s.Blocked;
        bool shared = permitted && !s.Away;
        bool flow = s.Flow && !(s.Away && s.Private) || s.WorkFlow;
        float load = Math.Max(s.LeftProgress, s.RightProgress);
        var i = invalid ? new ActivityInput { Now = k.Now, Epoch = k.Epoch, Revoked = true } : new ActivityInput
        {
            Now = k.Now, Epoch = k.Epoch, Allowed = permitted && !flow, Stable = s.Stable,
            QuietClear51 = shared && flow && s.QuietClear && !s.GoalPending && s.Stable && !s.Walking &&
                s.Target == 0 && !s.Attentive,
            HandsFree = permitted && s.CanUseHands, Walking = s.Walking,
            PostureBlocked = Math.Abs(s.Facing) >= .62f || load > .43f,
            CanMove = permitted && s.Room && (shared || s.PrivateMove && s.Private),
            CanCreate = permitted && s.Studio, WorkshopId = s.Workshop,
            CanObserve = shared && s.Attentive && s.Target > 0, Flow = flow,
            Target = shared ? s.Target : 0, Salience = shared ? s.Salience : 0,
            Curiosity = s.Curiosity, Absorption = s.Absorption, RestDrive = s.RestDrive,
            SpaceNeed = s.SpaceNeed, WorkshopStep = s.WorkshopStep, Load = Math.Clamp(load, 0, 1)
        };
        _sample.Write(new ActivitySample(k.Resident, k.Seed, i, s.GoalPending));
    }
}

[Export("live.evidence")]
public sealed class Confirm : Component
{
    private readonly Input<ResidentObservation> _facts;
    private readonly Input<ActivitySample> _sample;
    private readonly Input<ResidentPermit> _prior;
    private readonly Output<ActivityFrame> _output;

    public Confirm()
    {
        _facts = In<ResidentObservation>("facts", "/host/observed");
        _sample = In<ActivitySample>("sample", "/local/activity");
        _prior = Dispatched<ResidentPermit>("prior", "/host/permit");
        _output = Out<ActivityFrame>("frame", "/activities/frame");
    }

    public override void Tick(long tick)
    {
        var s = _sample.Read();
        var f = _facts.Read();
        var check = _prior.TryRead(out var p) ? Check(s, f, p) : new CheckedReceipt(default, EvidenceStatus.Absent);
        _output.Write(new ActivityFrame(s, check));
    }

    private static CheckedReceipt Check(ActivitySample s, ResidentObservation f, ResidentPermit p)
    {
        static CheckedReceipt Drop(EvidenceStatus reason) => new(default, reason);
        static bool Unit(float x) => x >= 0 && x <= 1;
        var i = s.Input;
        var m = f.Motor;
        var r = m.Result;
        var c = p.Decision.Choice;
        if (i.Revoked) return Drop(EvidenceStatus.Revoked);
        if (!f.Key.Follows(p.Key, .8) || m.Epoch != p.Key.Epoch) return Drop(EvidenceStatus.OwnerMismatch);
        if (!c.Active || !c.Authoritative || c.Ticket <= 0) return Drop(EvidenceStatus.Absent);
        if (m.Ticket != c.Ticket || r.Ticket != c.Ticket) return Drop(EvidenceStatus.TicketMismatch);
        if (r.Status is < ReceiptStatus.Measured or > ReceiptStatus.Withheld) return Drop(EvidenceStatus.Invalid);
        if (r.Status is ReceiptStatus.Interrupted or ReceiptStatus.Withheld)
            return new(new ActivityReceipt { Ticket = c.Ticket, Status = r.Status }, EvidenceStatus.Control);
        // An explicit execution failure can retire a ticket, never earn its benefits.
        if (r.Failed && !r.Finished)
            return new(new ActivityReceipt { Ticket = c.Ticket, Failed = true }, EvidenceStatus.Control);
        if (!m.Admitted || m.Target != c.Target || c.Target > 0 && (!i.CanObserve || i.Target != c.Target))
            return Drop(EvidenceStatus.TargetGone);
        if (p.Decision.Workshop > 0 && (m.Workshop != p.Decision.Workshop || i.WorkshopId != p.Decision.Workshop))
            return Drop(EvidenceStatus.WorkshopGone);
        if (r.Status == ReceiptStatus.Pending || s.GoalPending)
            return new(new ActivityReceipt { Ticket = c.Ticket, Status = ReceiptStatus.Pending }, EvidenceStatus.Pending);
        if (!m.Witnessed || m.Requested < 0 || m.Published != m.Requested) return Drop(EvidenceStatus.Unseen);
        if (!Unit(r.Progress) || !Unit(r.Information) || !Unit(r.Relief) || !Unit(r.Recovery) || r.Failed)
            return Drop(EvidenceStatus.Invalid);
        return new(r, EvidenceStatus.Accepted);
    }
}

[Export("live.submit")]
public sealed class Submit : Component
{
    private readonly Input<ResidentObservation> _facts;
    private readonly Input<ActivityFrame> _frame;
    private readonly Input<ActivityDecision> _choice;
    private readonly Output<ResidentPermit> _permit;

    public Submit()
    {
        _facts = In<ResidentObservation>("facts", "/host/observed");
        _frame = In<ActivityFrame>("frame", "/activities/frame");
        _choice = In<ActivityDecision>("decision", "/activities/decision");
        _permit = Propose<ResidentPermit>("permit", "/host/permit");
    }

    public override void Tick(long tick)
    {
        var f = _facts.Read();
        var a = _frame.Read();
        var d = _choice.Read();
        var i = a.Sample.Input;
        var c = d.Choice;
        if (f.Key != new ObservationKey(d.Resident, a.Sample.Seed, d.Epoch, d.Now) ||
            f.Key.Resident != a.Sample.Resident || d.Now != i.Now || d.Epoch != i.Epoch) return;
        if (c.Active)
        {
            if (i.Revoked || !c.Authoritative || !c.Continuous || c.Ticket <= 0 || c.Target < 0 ||
                !f.Free || f.Blocked || f.Call || f.Cancel || f.Away != f.Private) return;
            if (c.Target > 0 && (!i.CanObserve || c.Target != i.Target)) return;
            if (!i.Allowed && !(i.Flow && (c.Target > 0 || i.QuietClear51))) return;
        }
        // Inactive decisions are explicit retirements, so skills can release their holds.
        bool travel = c.Active && i.Allowed && !i.Flow && (i.CanMove || !c.Started && i.Walking);
        _permit.Write(new ResidentPermit(f.Key, a, d, f.Private, travel));
    }
}
