using Next.Contracts;
using Next.Runtime;

namespace Next.Ingress;

// Optional work can disappear completely. Preserve the clock, caret and geometry.
// A delayed answer never creates an observation; it may only admit a rechecked one.
[Export("sensor.reviewed")]
public sealed class Reviewed : Component
{
    private readonly Input<RawDesktop> _raw;
    private readonly Input<RegionReview> _review;
    private readonly Output<DesktopFacts> _desktop;
    private ObservationKey _last, _previousKey;
    private long _lastTick = -1, _previousTick = -1;
    private Subject _previous;
    private bool _admitted;
    private long _first;

    public Reviewed()
    {
        _raw = In<RawDesktop>("raw", "/source/unreviewed", optional: true, requireSource: true);
        _review = In<RegionReview>("review", "/region/review", maxAge: 2, optional: true, requireSource: true);
        _desktop = Out<DesktopFacts>("desktop", "/source/desktop");
    }

    public override void Tick(long tick)
    {
        if (!_raw.TryRead(out var raw))
        {
            Forget();
            return;
        }
        var d = raw.Measurement;
        var s = d.Subject;
        if (!RawDesktop.Eligible(d))
        {
            Forget();
            if (s.Kind == SubjectKind.Region) d.Subject = default;
        }
        else
        {
            bool same = tick == _lastTick + 1 && d.Key.Follows(_last) && s.Continuation && s.X == _previous.X &&
                s.Y == _previous.Y && s.Change == _previous.Change;
            if (!same)
            {
                _first = tick;
                _admitted = false;
            }
            bool current = _review.TryRead(out var result, out long stamp) && stamp >= _first &&
                stamp < tick && (stamp == _lastTick && result.Acquired == _last ||
                    stamp == _previousTick && result.Acquired == _previousKey) &&
                d.Key.Follows(result.Acquired) && result.Position == s.Position &&
                result.Strength == s.Change;
            // Don't keep borrowing a cached answer after the reviewer is quarantined.
            bool accepted = same && current;
            d.Subject = accepted ? s with { Fresh = !_admitted || s.Fresh, Continuation = _admitted } : default;
            _admitted = accepted;
            (_previousTick, _previousKey) = (_lastTick, _last);
            (_lastTick, _last) = (tick, d.Key);
            _previous = s;
        }
        _desktop.Write(d);
    }

    private void Forget()
    {
        _last = _previousKey = default;
        _lastTick = _previousTick = -1;
        _previous = default;
        _admitted = false;
    }
}
