using System;
using Next.Contracts;
using Next.Runtime;

namespace Examples.World;

// Synthetic observations, with two alternative measurement adapters. Only a real
// prior work request can change the measured centre in the responsive adapter.
public abstract class Desktop : Component
{
    private readonly Output<DesktopFacts> _desktop;
    private readonly Output<BodyFacts> _body;
    private readonly Input<WorkResult> _response;
    private readonly Input<ActivityWitness> _shown;
    private int _center = 640, _remaining;
    private uint _clock;

    private readonly bool _responsive;

    protected Desktop(bool responsive)
    {
        _responsive = responsive;
        _desktop = Out<DesktopFacts>("desktop", "/source/desktop");
        _body = Out<BodyFacts>("body", "/source/body");
        _shown = In<ActivityWitness>("shown", "/presentation/witness", 1, optional: true, previous: true, requireSource: true);
        _response = In<WorkResult>("response", "/world/work-result", 1, optional: true, previous: true, requireSource: true);
    }

    public override void Tick(long tick)
    {
        var key = new ObservationKey(1, 247, tick >= 40 ? 2 : 1, (double)tick / TickHz);
        int before = _center;
        bool accepted = false;
        if (_responsive && _response.TryRead(out var w) && key.Follows(w.Key) && w.RequestPixels != 0 && _remaining == 0)
        {
            _remaining = w.RequestPixels;
            accepted = true;
        }
        int step = Math.Clamp(_remaining, -45, 45);
        _center += step;
        _remaining -= step;
        // A separate, measured local walk while the pointer is on the far display.
        // It belongs to the preceding presentation only where that ticket actually exists.
        bool trip = tick is 35 or 36;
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
        _desktop.Write(new DesktopFacts {
            Key = key, Granted = tick != 39, Windows = true, Region = tick is 26 or 27,
            OffStage = tick is >= 32 and < 40, InputClock = _clock, Column = tick < 3 ? 30 : 5, Row = 5,
            HasCaret = tick is >= 8 and <= 23, CaretX = .50f, CaretY = .82f, Subject = subject
        });
        // Mirror only the previous simulated presentation. No receipt is inferred from a bid.
        bool shown = _shown.TryRead(out var prior) && prior.Resident == key.Resident && prior.Epoch == key.Epoch &&
            prior.Presented && prior.MeasuredAt < key.Now && prior.Requested == prior.Published;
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
