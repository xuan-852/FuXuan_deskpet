using Next.Contracts;
using Next.Runtime;

namespace Next.Local;

// Resolve the local/shared distinction before any attention or activity bidding.
[Export("world.local49")]
public sealed class Context : Component
{
    private readonly Input<StageSense> _sense;
    private readonly Input<MeasuredBody> _body;
    private readonly Input<WorkResult> _work;
    private readonly Input<ActivityDecision> _prior;
    private readonly Output<LocalContext> _context;

    public Context()
    {
        _sense = In<StageSense>("sense", "/world/sense");
        _body = In<MeasuredBody>("body", "/world/body");
        _work = In<WorkResult>("workspace", "/world/work-result");
        _prior = In<ActivityDecision>("prior", "/activities/decision", 1, optional: true, previous: true, requireSource: true);
        _context = Out<LocalContext>("context", "/world/context");
    }

    public override void Tick(long tick)
    {
        var b = _body.Read().Facts;
        var s = _sense.Read();
        var w = _work.Read();
        var k = b.Key;
        bool clearing = w.Reserved || w.Clearing || w.RequestPixels != 0 ||
            w.State is ExitState.Moving or ExitState.Settling or ExitState.Recheck;
        bool blocked = s.Revoked || !b.Valid || !b.OnGround || !b.Free || b.Cancel || b.Call ||
            b.Busy || clearing || k != s.Key || k != w.Key;
        bool owns = b.Walking && b.PrivateTravel && b.PresentedTicket > 0 && _prior.TryRead(out var last) &&
            last.Resident == k.Resident && last.Epoch == k.Epoch && k.Now > last.Now && k.Now - last.Now <= .8 &&
            last.Choice is { Active: true, Authoritative: true, Target: 0 } &&
            last.Choice.Ticket == b.PresentedTicket;
        bool local = !blocked && b.Independent && s.Away && (b.Available || s.Flow) && !b.Minimal &&
            !s.Work.Valid && !s.Work.Busy && s.Pointer == 0 && b.Layout.Valid &&
            (!b.Walking || owns && b.Room && !b.Declined && !b.Supported);
        bool shared = !blocked && !s.Away;
        bool flow = !local && s.Flow || s.Work.Busy;
        bool quiet = shared && !b.Walking && flow && b.CanSample && b.Layout.Valid && w.ClearForWork;
        bool look = shared && !b.Walking && (!flow || quiet);
        float pointer = look && !flow && !s.Work.MutePointer && s.Pointer > .02f ? s.Pointer : 0;
        _context.Write(new LocalContext(k, local, shared, blocked, flow, quiet, look, pointer));
    }
}
