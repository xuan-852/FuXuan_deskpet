using System;
using Next.Contracts;
using Next.Runtime;

namespace Next.Tests;

// Numeric stimuli only. No ability names, target IDs, activity samples or receipts.
[Export("checks.desktop")]
public sealed class WorldInput : Component
{
    private readonly Output<DesktopFacts> _desktop;
    private readonly Output<BodyFacts> _body;

    public WorldInput()
    {
        _desktop = Out<DesktopFacts>("desktop", "/source/desktop");
        _body = Out<BodyFacts>("body", "/source/body");
    }

    public override void Tick(long tick)
    {
        var k = new ObservationKey(71, 45, 4, (double)tick / TickHz);
        var d = new DesktopFacts {
            Key = k, Granted = true, Windows = true, Column = 7, Row = 6,
            Subject = new Subject(SubjectKind.Window, .5f, .23f, .9f, tick == 0, tick != 0)
        };
        var b = new BodyFacts {
            Key = k, Valid = true, OnGround = true, Free = true, Stable = true, Settled = true,
            Layout = new StageLayout(1280, 720, 640, 90, 1190, 410, 710, 64, 180),
            LeftRoom = 2, RightRoom = 2, Room = true, Independent = true, Available = true,
            CanSample = true, CanYield = true, YieldReady = true, GlanceReady = true, WithinView = true
        };

        switch (Instance)
        {
            case "window": break;
            case "stay_local": b.StayNearby = true; break;
            case "gone": if (tick == 1) d.Subject = default; break;
            case "epoch":
                if (tick > 0) b.Key = d.Key = k with { Epoch = 5 };
                d.Subject = d.Subject with { Fresh = true };
                break;
            case "resident":
                if (tick > 0) b.Key = d.Key = k with { Resident = 72 };
                d.Subject = d.Subject with { Fresh = true };
                break;
            case "miss":
            case "body_gap":
            case "duplicate":
            case "rollback":
            case "wrong_seed":
            case "denied":
            case "wrong_time":
            case "not_finite":
            case "not_grounded":
            case "off_grid":
                if (tick == 1)
                {
                    if (Instance == "duplicate") b.Key = d.Key = k with { Now = 0 };
                    if (Instance == "rollback") b.Key = d.Key = k with { Epoch = 3 };
                    if (Instance == "wrong_seed") b.Key = d.Key = k with { Seed = 46 };
                    if (Instance == "denied") d.Granted = false;
                    if (Instance == "wrong_time") d.Key = k with { Now = k.Now + .01 };
                    if (Instance == "not_finite") b.Yaw = float.NaN;
                    if (Instance == "not_grounded") b.OnGround = false;
                    if (Instance == "off_grid") d.Column = 64;
                }
                break;
            case "stationary":
            case "mixed":
            case "typing":
            case "local_no_permission":
            case "command":
            case "blocked":
            case "not_ready":
                d.Subject = default;
                d.InputClock = (uint)tick;
                if (Instance == "stationary") break;
                d.HasCaret = true;
                d.CaretX = .11f + (tick % 3) * .004f;
                d.CaretY = .83f;
                if (Instance == "mixed") d.Subject = new Subject(SubjectKind.Window, .52f, .24f, .31f, true, true);
                if (Instance == "local_no_permission") d.Windows = false;
                if (Instance is "blocked" or "command") d.CaretX = .5f;
                b.HasCommand = Instance == "command";
                if (Instance == "not_ready") b.GlanceReady = false;
                break;
            case "cross":
            case "clock_only":
            case "cell_only":
            case "far":
            case "stay":
            case "unowned":
            case "no_private":
                d.OffStage = true;
                d.Column = int.MaxValue;
                d.Row = int.MinValue;
                d.InputClock = Instance == "cell_only" ? 4 : (uint)tick;
                d.HasCaret = Instance is "cross" or "clock_only" or "cell_only";
                d.CaretX = Instance == "clock_only" ? .5f : .5f + .005f * tick;
                d.CaretY = .84f;
                b.StudioAvailable = true;
                b.Independent = Instance != "no_private";
                if (Instance == "unowned" && tick > 0)
                {
                    b.Walking = b.PrivateTravel = true;
                    b.PresentedTicket = 999;
                }
                b.StayNearby = Instance == "stay";
                break;
            case "pointer":
                if (tick > 0) { d.Column = 12; d.InputClock = 9; }
                break;
            case "inside":
            case "hidden":
            case "revoked":
            case "no_windows":
            case "ambient":
                d.Windows = Instance is not ("no_windows" or "ambient");
                d.Region = Instance != "hidden" && !(Instance == "revoked" && tick == 9);
                d.Ambient = Instance == "ambient";
                d.Subject = tick < 8 ? default : new Subject(d.Ambient ? SubjectKind.Ambient : SubjectKind.Region,
                    .35f, .8f, .88f, tick <= 9, tick > 8);
                break;
            case "matched":
            case "different":
                d.InputClock = (uint)tick;
                d.HasWindowPulse = true;
                d.PulseX = Instance == "matched" ? .5f : .9f;
                d.PulseY = .23f;
                d.Subject = d.Subject with { Fresh = true };
                break;
            case "pending": b.GoalPending = true; break;
            case "interrupted": b.Cancel = tick == 0; break;
            case "busy": b.Busy = true; break;
            case "cancel": b.Cancel = true; break;
            case "call": b.Call = true; break;
            case "manual": b.Free = false; break;
            case "edge":
                d.Subject = default;
                b.Layout.Center = 1010;
                b.RightRoom = .25f;
                b.StudioClearance = true;
                b.StudioAvailable = tick == 1;
                b.HideLight = tick == 2;
                break;
            default: throw new InvalidOperationException(Instance);
        }
        if (Instance != "miss" || tick != 1) _desktop.Write(d);
        if (Instance != "body_gap" || tick != 1) _body.Write(b);
    }
}
