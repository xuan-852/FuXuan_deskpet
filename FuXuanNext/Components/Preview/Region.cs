using System;
using System.Threading;
using System.Threading.Tasks;
using Next.Contracts;
using Next.Runtime;

namespace Next.Preview;

// A replaceable, deliberately small numerical worker. No screenshots or model calls.
// Only a sanitized position and strength leave the graph thread.
[Export("review.region")]
public sealed class Review : Component
{
    private readonly Input<RawDesktop> _raw;
    private readonly Output<RegionReview> _answer;
    private SlowJob<RegionReview, RegionReview>? _job;
    private ObservationKey _last;
    private Subject _previous;

    public Review()
    {
        _raw = In<RawDesktop>("raw", "/source/unreviewed", optional: true, requireSource: true);
        _answer = Out<RegionReview>("answer", "/region/review");
    }

    public override void Start() =>
        _job = new(Analyze, maxAge: 2, timeout: TimeSpan.FromMilliseconds(600));

    private static ValueTask<RegionReview> Analyze(RegionReview input, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        return ValueTask.FromResult(input.Strength >= .22f ? input : default);
    }

    public override void Tick(long tick)
    {
        var job = _job!;
        if (!_raw.TryRead(out var raw) || !RawDesktop.Eligible(raw.Measurement))
        {
            job.Cancel();
            _last = default;
            _previous = default;
            return;
        }
        var d = raw.Measurement;
        var key = d.Key;
        var s = d.Subject;
        var scope = new JobScope(key.Resident, key.Seed, key.Epoch);
        if (!key.Follows(_last) || !s.Continuation || s.X != _previous.X || s.Y != _previous.Y)
            job.Cancel();
        if (job.TryTake(tick, scope, out var answer, out var acquired) && answer.Acquired.Valid)
            _answer.TryWrite(answer, acquired);
        if (s.Fresh && !job.Busy)
            job.TrySubmit(new RegionReview(key, new StagePoint(s.X, s.Y), s.Change), tick, scope);
        _last = key;
        _previous = s;
    }

    public override void Stop() => _job?.Dispose();
}
