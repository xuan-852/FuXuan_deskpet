using System;
using Next.Contracts;
using Next.Runtime;

namespace Next.Projection;

// The only conversion from world facts to the P2 auction. Recheck authority at this
// boundary so that swapping a focus provider cannot grant control or reopen a lost target.
[Export("projection.activity51")]
public sealed class Project : Component
{
    private readonly Input<MeasuredBody> _body;
    private readonly Input<LocalContext> _context;
    private readonly Input<StageSense> _sense;
    private readonly Input<AttentionTarget> _target;
    private readonly Output<ActivitySample> _sample;

    public Project()
    {
        _body = In<MeasuredBody>("body", "/world/body");
        _context = In<LocalContext>("context", "/world/context");
        _sense = In<StageSense>("sense", "/world/sense");
        _target = In<AttentionTarget>("focus", "/world/focus");
        _sample = Out<ActivitySample>("sample", "/local/activity");
    }

    public override void Tick(long tick)
    {
        var body = _body.Read();
        var b = body.Facts;
        var c = _context.Read();
        var s = _sense.Read();
        var t = _target.Read();
        var k = b.Key;
        var i = new ActivityInput { Now = k.Now, Epoch = k.Epoch };
        if (k != s.Key || k != c.Key || k != t.Key || !k.Valid || s.Revoked || !b.Valid || !b.OnGround)
        {
            i.Revoked = true;
            _sample.Write(new ActivitySample(k.Resident, k.Seed, i));
            return;
        }
        bool permitted = b.Free && !b.Cancel && !b.Call && !b.Busy && !c.Blocked &&
            (s.Away ? c.Private && b.Independent && !s.Work.Valid : c.Shared);
        bool shared = permitted && !s.Away;
        bool flow = c.Flow || s.Work.Busy || s.Flow && !(s.Away && c.Private);
        bool ready = !b.Carrying && !b.GoalPending && !b.Walking && !b.Engaged && !b.Viewing &&
            !b.HasCommand && c.Pointer == 0 && !flow;
        bool room = b.Room && b.Layout.Valid;
        bool privateMove = c.Private && room && !b.Declined && !b.Supported && !b.StayNearby &&
            b.CanSample && !b.Viewing && !b.Carrying && !b.Recall && !b.SuspendedTravel && !flow;
        bool exhibit = b.StudioAvailable && !b.HideLight;
        float load = Math.Max(b.LeftProgress, b.RightProgress);
        float facing = body.Yaw.Facing;
        bool attentive = shared && c.ReadyToLook && !b.Walking && (!flow || c.QuietClear) &&
            t.Id > 0 && t.Position.Valid && t.Salience is > 0 and <= 1 && Matches(t, s, c);
        i.Allowed = permitted && !flow;
        i.QuietClear51 = shared && flow && c.QuietClear && !b.GoalPending && b.Stable && !b.Walking && !attentive;
        i.Stable = b.Stable;
        i.HandsFree = permitted && ready && !b.Supported;
        i.Walking = b.Walking;
        i.PostureBlocked = Math.Abs(facing) >= .62f || load > .43f;
        i.CanMove = permitted && room && ready && !b.StayNearby &&
            Math.Max(body.LeftRoom.Value, body.RightRoom.Value) > .70f && (shared || privateMove);
        i.CanCreate = permitted && exhibit;
        i.WorkshopId = b.WorkshopId;
        i.CanObserve = attentive;
        i.Flow = flow;
        i.Target = attentive ? t.Id : 0;
        i.Salience = attentive ? t.Salience : 0;
        i.Curiosity = b.Curiosity;
        i.Absorption = b.Absorption;
        i.RestDrive = b.RestDrive;
        i.SpaceNeed = Math.Clamp((.9f - Math.Min(body.LeftRoom.Value, body.RightRoom.Value)) / (.9f - .38f), 0, 1)
            * (exhibit ? .18f : 1);
        if (permitted && (shared || privateMove) && b.StudioClearance && ready && room &&
            !b.HideLight && !b.Supported)
            i.WorkshopStep = Clearance(b.Layout).Value;
        i.Load = Math.Clamp(load, 0, 1);
        _sample.Write(new ActivitySample(k.Resident, k.Seed, i, b.GoalPending));
    }

    private static bool Matches(AttentionTarget t, StageSense s, LocalContext c) => t.Kind switch
    {
        SubjectKind.Caret => s.Work.Typing && s.Work.HasCaret && t.Preview &&
            t.Position == s.Work.Caret,
        SubjectKind.Pointer => c.Pointer > .02f && !s.Work.MutePointer && t.Position == s.Work.Pointer,
        SubjectKind.Region or SubjectKind.Window or SubjectKind.Ambient => t.Kind == s.Subject.Kind &&
            t.Position == s.Subject.Position && (t.Preview || t.Kind != SubjectKind.Region && !c.Flow),
        _ => false
    };

    private static Metres Clearance(StageLayout stage)
    {
        var left = stage.ToMetres(new Pixels(stage.Center - stage.MinCenter));
        var right = stage.ToMetres(new Pixels(stage.MaxCenter - stage.Center));
        if (right.Value > 1.91f || left.Value <= 0) return default;
        var step = new Metres(Math.Clamp(2.12f - right.Value, .42f, 1.47f));
        return left.Value - step.Value >= .66f && left.Value + right.Value >= 2.78f ? step : default;
    }
}
