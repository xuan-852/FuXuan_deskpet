using Next.Contracts;
using Next.Runtime;

namespace Examples.World;

// A pair of anonymous rectangles, including reordering, competing motion,
// disappearance, a region-only change, revocation and a new baseline.
[Export("scene.rectangles")]
public sealed class Geometry : Component
{
    private readonly Output<WindowBatch> _windows;
    private readonly Output<BodyFacts> _body;

    public Geometry()
    {
        _windows = Out<WindowBatch>("batch", "/source/windows");
        _body = Out<BodyFacts>("body", "/source/body");
    }

    public override void Tick(long tick)
    {
        var key = new ObservationKey(22, 617, 3, (double)tick / TickHz);
        _body.Write(new BodyFacts
        {
            Key = key, Valid = true, OnGround = true, Free = true, Stable = true, Settled = true,
            Layout = new StageLayout(1280, 720, 640, 90, 1190, 410, 710, 64, 180),
            LeftRoom = 3, RightRoom = 3, CanSample = true, CanYield = true, YieldReady = true,
            GlanceReady = true, WithinView = true, Curiosity = .8f
        });
        var batch = new WindowBatch
        {
            Width = 64, Height = 36, Count = tick == 5 ? 0 : 2,
            Desktop = new DesktopFacts
            {
                Key = key, Granted = true, Windows = tick != 11, Region = true, Column = 20, Row = 8,
                Subject = tick is 9 or 10 ? new Subject(SubjectKind.Region, .38f, .50f, .80f, tick == 9, tick == 10) : default
            }
        };
        int x = tick switch { 0 => 2, 1 => 3, 2 => 4, 3 or 4 => 6, 13 => 7, >= 14 => 8, _ => 5 };
        int other = tick < 3 ? 38 : 44;
        int slot = tick == 3 ? 1 : 0;
        batch.Boxes[slot] = new WindowBox(x, 4, x + 12, 16);
        batch.Boxes[1 - slot] = new WindowBox(other, 6, other + 16, 20);
        _windows.Write(batch);
    }
}
