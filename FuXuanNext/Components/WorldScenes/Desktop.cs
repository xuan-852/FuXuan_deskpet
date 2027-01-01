using System;
using Next.Contracts;
using Next.Runtime;

namespace Examples.World;

// Synthetic observations, with two alternative measurement adapters. Only a real
// prior work request can change the measured centre in the responsive adapter.
public abstract class Desktop : Component
{
    private readonly Output<DesktopFacts>? _desktop;
    private readonly Output<RawDesktop>? _raw;
    private readonly Output<BodyFacts> _body;
    private readonly Input<WorkResult>? _response;
    private readonly Input<ActivityWitness>? _shown;
    private readonly Input<BodyIntent>? _dispatch;
    private readonly Output<ActivityWitness>? _measured;
    private int _center = 640, _remaining;
    private long _yieldId;
    private uint _clock;

    private readonly bool _responsive;

    protected Desktop(bool responsive, bool confirmed = false)
    {
        _responsive = responsive;
        if (confirmed) _raw = Out<RawDesktop>("raw", "/source/unreviewed");
        else _desktop = Out<DesktopFacts>("desktop", "/source/desktop");
        _body = Out<BodyFacts>("body", "/source/body");
        if (confirmed)
        {
            _dispatch = Dispatched<BodyIntent>("dispatched", "/boundary/body");
            _measured = Out<ActivityWitness>("measured", "/presentation/measured");
            return;
        }
        _shown = In<ActivityWitness>("shown", "/presentation/witness", 1, optional: true, previous: true, requireSource: true);
        _response = In<WorkResult>("response", "/world/work-result", 1, optional: true, previous: true, requireSource: true);
    }

    public override void Tick(long tick)
    {
        var key = new ObservationKey(1, 247, tick >= 40 ? 2 : 1, (double)tick / TickHz);
        int before = _center;
        bool accepted = false;
        BodyIntent sent = default;
        bool received = _dispatch != null && _dispatch.TryRead(out sent) && key.Follows(sent.Key);
        // The guarded plant consumes exactly one interval of travel authority.
        // Withdrawing a goal must actually stop progress, even with pixels left.
        if (_dispatch != null && (!received || !sent.AllowTravel ||
            sent.Kind != BodyIntentKind.ContinueYield || sent.RequestPixels != 0 || sent.YieldId != _yieldId))
            _remaining = 0;
        int request = received && sent.Kind == BodyIntentKind.Yield && sent.AllowTravel &&
            sent.YieldId == tick && sent.YieldId > _yieldId ? sent.RequestPixels : 0;
        if (_response != null && _response.TryRead(out var w) && key.Follows(w.Key)) request = w.RequestPixels;
        if (_responsive && request != 0 && _remaining == 0)
        {
            _yieldId = sent.YieldId;
            _remaining = request;
            accepted = true;
        }
        int step = Math.Clamp(_remaining, -45, 45);
        _center += step;
        _remaining -= step;
        // A separate, measured local walk while the pointer is on the far display.
        // It belongs to the preceding presentation only where that ticket actually exists.
        bool trip = tick is 35 or 36 &&
            (_dispatch == null || _responsive && received && sent.Kind == BodyIntentKind.Activity && sent.AllowTravel);
        if (trip) _center -= 12;
        bool walking = _center != before;
        if (tick is 3 or >= 8 and <= 23 or >= 33 and < 40) ++_clock;
        var subject = tick switch
        {
            0 or 1 => new Subject(SubjectKind.Window, .15f + .05f * tick, .28f, .97f, true, tick > 0),
            2 => new Subject(SubjectKind.Window, .20f, .28f, .97f, false, true),
            26 or 27 => new Subject(SubjectKind.Region, .36f, .22f, .85f, true, tick == 27),
            _ => default
        };
        var desktop = new DesktopFacts {
            Key = key, Granted = tick != 39, Windows = true, Region = tick is 26 or 27,
            OffStage = tick is >= 32 and < 40, InputClock = _clock, Column = tick < 3 ? 30 : 5, Row = 5,
            HasCaret = tick is >= 8 and <= 23, CaretX = .50f, CaretY = .82f, Subject = subject
        };
        if (_raw != null) _raw.Write(new RawDesktop(desktop));
        else _desktop!.Write(desktop);
        // Mirror only the previous simulated presentation. No receipt is inferred from a bid.
        ActivityWitness prior = default;
        bool shown = _shown != null && _shown.TryRead(out prior) && prior.Resident == key.Resident &&
            prior.Epoch == key.Epoch && prior.Presented && prior.MeasuredAt < key.Now && prior.Requested == prior.Published;
        if (received && sent.Kind == BodyIntentKind.Activity && tick != 39 && _responsive)
        {
            // Synthetic plant only. A stationary adapter deliberately acknowledges
            // neither activities nor trips, even with a successful host handoff.
            int generation = checked((int)tick);
            prior = new ActivityWitness(key.Resident, key.Epoch, tick, sent.Choice.Target, sent.Workshop,
                sent.Key.Now, generation, generation, generation, true, new ActivityReceipt
                {
                    Ticket = sent.Choice.Ticket, Progress = Math.Min(1, sent.Choice.Progress + .125f)
                });
            _measured!.Write(prior);
            shown = true;
        }
        _body.Write(new BodyFacts {
            PresentedTicket = shown ? prior.Receipt.Ticket : 0, PresentedTarget = shown ? prior.Target : 0,
            WorkshopId = shown ? prior.Workshop : 0,
            Key = key, Valid = true, OnGround = true, Free = true, Stable = !walking, Settled = !walking,
            Walking = walking, WalkingDirection = Math.Sign(_center - before), Accepted = accepted,
            PrivateTravel = trip && shown,
            Layout = new StageLayout(1280, 720, _center, 90, 1190, 410, 710, 64, 180),
            LeftRoom = (_center - 90) / 180f, RightRoom = (1190 - _center) / 180f,
            Room = true, Independent = true, Available = true, CanSample = true, CanYield = true,
            YieldReady = true, GlanceReady = true, WithinView = true, StudioAvailable = true, Curiosity = .67f
        });
    }
}

[Export("scene.desktop")]
public sealed class Responsive() : Desktop(true);

[Export("scene.stationary")]
public sealed class Stationary() : Desktop(false);

[Export("scene.confirmed")]
public sealed class Confirmed() : Desktop(true, true);

[Export("scene.unresponsive")]
public sealed class Unresponsive() : Desktop(false, true);
