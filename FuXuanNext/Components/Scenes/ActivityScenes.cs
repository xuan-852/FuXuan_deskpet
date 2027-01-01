using Next.Contracts;
using Next.Runtime;

namespace Examples.Scenes;

// Short, synthetic stimulus pair. Only world conditions and available space are changed.
// Movement in the first interval represents a workspace interruption, not a motor command.
public abstract class DesktopScene : Component
{
    private readonly Output<ActivitySample> _sample;
    private readonly Input<ActivityDecision> _prior;
    private readonly bool _remove;
    private long _surface;

    protected DesktopScene(bool remove)
    {
        _remove = remove;
        _sample = Out<ActivitySample>("sample", "/local/activity");
        _prior = In<ActivityDecision>("prior", "/activities/decision", 1,
            optional: true, previous: true, requireSource: true);
    }

    public override void Tick(long tick)
    {
        if (_prior.TryRead(out var last) && last.Workshop > 0) _surface = last.Workshop;
        if (tick >= 20) _surface = 0;
        bool busy = tick is >= 3 and <= 5 or >= 13 and <= 15;
        bool visible = tick < 9 && (!_remove || tick < 4);
        var input = new ActivityInput
        {
            Now = (double)tick / TickHz, Epoch = tick >= 22 ? 2 : 1, Revoked = tick == 21,
            Allowed = !busy, Stable = !busy, HandsFree = !busy, Flow = busy, Walking = busy,
            Target = visible ? 41 : 0, CanObserve = visible, Salience = visible ? .97f : 0,
            Curiosity = tick < 9 ? .7f : .06f, CanCreate = tick is >= 9 and < 20 && !busy, WorkshopId = _surface
        };
        _sample.Write(new ActivitySample(1, 247, input));
    }
}

[Export("scene.retained")]
public sealed class Retained() : DesktopScene(false);

[Export("scene.removed")]
public sealed class Removed() : DesktopScene(true);
