using Next.Contracts;
using Next.Runtime;

namespace Next.Boundary;

// Join only current publications. The host withdraws a proposal when this step
// produces nothing. Acceptance and presentation still need separate observations.
[Export("boundary.body")]
public sealed class BodyBoundary : Component
{
    private readonly Input<MeasuredBody> _body;
    private readonly Input<StageSense> _sense;
    private readonly Input<WorkRequest> _request;
    private readonly Input<WorkResult> _workspace;
    private readonly Input<LocalContext> _context;
    private readonly Input<AttentionTarget> _focus;
    private readonly Input<ActivityFrame> _frame;
    private readonly Input<ActivityDecision> _decision;
    private readonly Output<BodyIntent> _intent;

    public BodyBoundary()
    {
        _body = In<MeasuredBody>("body", "/world/body");
        _sense = In<StageSense>("sense", "/world/sense");
        _request = In<WorkRequest>("request", "/world/work-request");
        _workspace = In<WorkResult>("workspace", "/world/work-result");
        _context = In<LocalContext>("context", "/world/context");
        _focus = In<AttentionTarget>("focus", "/world/focus");
        _frame = In<ActivityFrame>("frame", "/activities/frame");
        _decision = In<ActivityDecision>("decision", "/activities/decision");
        _intent = Propose<BodyIntent>("intent", "/boundary/body");
    }

    public override void Tick(long tick)
    {
        var b = _body.Read().Facts;
        var s = _sense.Read();
        var r = _request.Read();
        var w = _workspace.Read();
        var c = _context.Read();
        var focus = _focus.Read();
        var (sample, prior) = _frame.Read();
        var d = _decision.Read();
        var i = sample.Input;
        var key = b.Key;
        if (!key.Valid || key != s.Key || key != r.Key || key != w.Key || key != c.Key || key != focus.Key ||
            key.Resident != sample.Resident || key.Seed != sample.Seed || key.Epoch != i.Epoch || key.Now != i.Now ||
            key.Resident != d.Resident || key.Epoch != d.Epoch || key.Now != d.Now) return;

        if (!b.Valid || !b.OnGround || !b.Free || !b.Layout.Valid || b.Busy || b.Cancel || b.Call ||
            b.HasCommand || b.Recall || b.GoalPending || sample.GoalPending || i.Revoked || s.Revoked ||
            prior.Status == EvidenceStatus.Pending || prior.Receipt.Status == ReceiptStatus.Pending) return;
        if (!r.Sample.Equals(s.Work) || !r.Body.Equals(b.Layout) || r.WalkingDirection != b.WalkingDirection ||
            r.ProposedPixels != b.ProposedPixels || i.Walking != b.Walking || i.Stable != b.Stable ||
            i.WorkshopId != b.WorkshopId || i.Flow != c.Flow) return;

        // Reservation blocks activities before the body is ready. Only a bounded
        // new offer may start a yield. A walk in progress never reissues it.
        if (w.RequestPixels != 0)
        {
            long goal = (long)b.Layout.Center + w.RequestPixels;
            if (w.Reserved && w.Covered && w.Brake && !w.Clearing && !w.ClearForWork &&
                w.State is ExitState.Idle or ExitState.Recheck && c.Blocked && !s.Away &&
                r.Allowed && r.Ready && r.Settled && !r.Accepted && s.Work.Valid && s.Work.FreshInput &&
                s.Work.Busy && b.CanSample && b.CanYield && b.YieldReady && !b.StayNearby &&
                b.Stable && b.Settled && !b.Walking && b.WalkingDirection == 0 && !b.SuspendedTravel &&
                !b.Carrying && !b.Engaged && !b.Viewing && goal >= b.Layout.MinCenter && goal <= b.Layout.MaxCenter)
                _intent.Write(new BodyIntent(key, BodyIntentKind.Yield, w.RequestPixels, default, 0, AllowTravel: true));
            return;
        }

        if (c.Blocked || w.Reserved || w.Clearing || w.State is not (ExitState.Idle or ExitState.Cleared) ||
            !ValidTicket(d, b, prior)) return;
        var choice = d.Choice;
        if (choice.Target > 0 && (!i.CanObserve || !c.ReadyToLook || choice.Target != i.Target ||
            choice.Target != focus.Id || focus.Kind == SubjectKind.None || !focus.Position.Valid)) return;

        if (s.Away)
        {
            // The stage may remain private while the remote pointer has no usable work sample.
            if (!c.Private || c.Shared || !b.Independent || s.Work.Valid || s.Work.Busy || i.Flow ||
                !i.Allowed || i.CanObserve || i.Target != 0 || b.Walking && !b.PrivateTravel) return;
        }
        else
        {
            if (!c.Shared || c.Private || !s.Work.Valid || !b.CanSample) return;
            // A user who restricts travel still permits stationary activity.
            if (!r.Allowed && (b.Walking || !b.Stable || b.CanYield && !b.StayNearby)) return;
            if (i.Flow)
            {
                // The planner owns the stationary privilege. No activity names are interpreted here.
                if (!c.QuietClear || !w.ClearForWork || w.Covered || b.Walking ||
                    choice.Target == 0 && (!i.QuietClear51 || !i.Stable || i.Target != 0 || i.CanObserve)) return;
            }
            else if (!i.Allowed || w.Brake && r.Allowed || s.Work.Busy || s.Flow) return;
        }
        bool travel = !i.Flow && !b.StayNearby && !b.SuspendedTravel && b.CanSample &&
            (c.Private || r.Allowed && !w.Brake) && (i.CanMove || b.Walking);
        if (b.Walking && !travel) return;
        _intent.Write(new BodyIntent(key, BodyIntentKind.Activity, 0, choice, d.Workshop, c.Private, i.Flow, travel));
    }

    private static bool ValidTicket(ActivityDecision decision, BodyFacts body, CheckedReceipt prior)
    {
        var choice = decision.Choice;
        if (!choice.Active || !choice.Authoritative || choice.Ticket <= 0 || choice.Target < 0 ||
            string.IsNullOrWhiteSpace(choice.Id) || decision.Workshop < 0) return false;
        // Only a fresh start can create a new workshop. A resumption keeps its old identity.
        if (decision.Workshop > 0 && decision.Workshop != body.WorkshopId &&
            !(choice.Started && !choice.Resumed && decision.Workshop == choice.Ticket)) return false;
        if (choice.Started) return !body.Walking && choice.Ticket != body.PresentedTicket;
        return !choice.Resumed && choice.Ticket == body.PresentedTicket && choice.Target == body.PresentedTarget &&
            prior.Status == EvidenceStatus.Accepted && prior.Receipt.Ticket == choice.Ticket &&
            prior.Receipt.Status == ReceiptStatus.Measured && !prior.Receipt.Finished && !prior.Receipt.Failed;
    }
}
