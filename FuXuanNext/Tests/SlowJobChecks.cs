using System;
using System.Threading;
using System.Threading.Tasks;
using Next.Runtime;

namespace Next.Tests;

[Export("checks.job_clock")]
public sealed class JobClockProbe : Component
{
    public override void Tick(long tick) { }
}

internal static class SlowJobChecks
{
    // A manually advanced monotonic clock and its one-shot timer. An intentionally
    // delayed timer tests the second deadline check at pickup.
    private sealed class Clock : TimeProvider
    {
        private long _now;
        private Alarm? _alarm;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state,
            TimeSpan dueTime, TimeSpan period)
        {
            if (period != Timeout.InfiniteTimeSpan || _alarm != null)
                throw new InvalidOperationException("Only one one-shot timer expected.");
            return _alarm = new Alarm(callback, state, _now + dueTime.Ticks);
        }

        internal void Advance(int milliseconds, bool fire = true)
        {
            _now += TimeSpan.FromMilliseconds(milliseconds).Ticks;
            if (fire) _alarm?.Fire(_now);
        }

        private sealed class Alarm(TimerCallback callback, object? state, long due) : ITimer
        {
            private bool _closed;
            public void Fire(long now)
            {
                if (_closed || now < due) return;
                _closed = true;
                callback(state);
            }
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => _closed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private static void Check(bool ok, string text)
    {
        if (!ok) throw new InvalidOperationException(text);
    }

    private static void Until(Func<bool> ready, string text) =>
        Check(SpinWait.SpinUntil(ready, TimeSpan.FromSeconds(5)), text);

    internal static void Run(Action<string, Action> test)
    {
        var scope = new JobScope(1, 27, 9);
        var timeout = TimeSpan.FromSeconds(20);

        test("An occupied worker never blocks the graph or queues repeated submissions", () =>
        {
            using var graph = RuntimeGraph.Compile(new Profile(60, [new("checks.job_clock", "clock", 1)], []),
                typeof(JobClockProbe).Assembly);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            int calls = 0, timedOut = 0;
            using var job = new SlowJob<int, int>((value, token) =>
            {
                Interlocked.Increment(ref calls);
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(5), token)) Interlocked.Exchange(ref timedOut, 1);
                return ValueTask.FromResult(value * 2);
            }, 64, timeout);
            try
            {
                Check(job.TrySubmit(21, graph.NextTick, scope), "initial submission");
                Check(entered.Wait(5000), "worker never started");
                for (int i = 0; i < 64; i++)
                {
                    Check(!job.TryTake(graph.NextTick, scope, out _, out _), "premature delivery");
                    Check(!job.TrySubmit(99, graph.NextTick, scope), "overload queued work");
                    graph.Step();
                }
                Check(graph.NextTick == 64 && timedOut == 0 && job.Busy && job.Rejected == 64,
                    "owner waited for unfinished work");
            }
            finally { release.Set(); }
            int result = 0;
            long source = -1;
            Until(() => job.TryTake(64, scope, out result, out source), "missing result at maxAge");
            Check(result == 42 && source == 0 && calls == 1 && !job.Busy, "wrong payload or stamp");
            Check(!job.TryTake(64, scope, out _, out _), "duplicate delivery");
            Check(!job.TrySubmit(77, 63, scope), "accepted an old tick");
        });

        foreach (string reason in new[] { "owner", "generation", "epoch", "age", "cancel", "stop" })
        test($"Slow job withdraws and signals {reason} without freeing a live slot", () =>
        {
            using var entered = new ManualResetEventSlim();
            using var cancelled = new ManualResetEventSlim();
            var late = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var job = new SlowJob<int, int>((_, token) =>
            {
                token.Register(cancelled.Set);
                entered.Set();
                return new ValueTask<int>(late.Task); // Deliberately ignores the signal.
            }, 2, timeout);
            var next = reason switch
            {
                "owner" => scope with { Owner = 2 },
                "generation" => scope with { Generation = 28 },
                "epoch" => scope with { Epoch = 10 },
                _ => scope
            };
            long now = reason == "age" ? 8 : 6;
            try
            {
                Check(job.TrySubmit(1, 5, scope) && entered.Wait(5000), "worker not running");
                if (reason == "cancel") job.Cancel();
                if (reason == "stop") job.Stop();
                Check(!job.TryTake(now, next, out _, out _), "withdrawn output escaped");
                Check(cancelled.Wait(5000), "token was not cancelled");
                Check(!job.TrySubmit(2, now, next) && job.Busy, "live worker was replaced");
            }
            finally { late.TrySetResult(999); }
            Until(() => !job.Busy, "withdrawn work did not drain");
            Check(!job.TryTake(now + 1, scope, out _, out _), "late result was resurrected");
            Check(job.Discarded == 1 && job.Timeouts == 0 && job.Failures == 0, "wrong withdrawal count");
            if (reason == "stop")
            {
                job.Stop();
                Check(job.Stopped && !job.TrySubmit(3, now + 2, scope), "stopped job restarted");
            }
        });

        test("Wall deadline signals while graph is idle and cancellation callbacks cannot stall it", () =>
        {
            var clock = new Clock();
            using var entered = new ManualResetEventSlim();
            using var callback = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var held = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            int stalled = 0;
            using var job = new SlowJob<int, int>((_, token) =>
            {
                token.Register(() =>
                {
                    callback.Set();
                    if (!release.Wait(5000)) Interlocked.Exchange(ref stalled, 1);
                });
                entered.Set();
                return new ValueTask<int>(held.Task);
            }, 10, TimeSpan.FromMilliseconds(100), clock);
            try
            {
                Check(job.TrySubmit(1, 0, scope) && entered.Wait(5000), "missing worker");
                clock.Advance(99);
                Check(!callback.IsSet, "early cancellation");
                clock.Advance(1);
                Check(callback.Wait(5000) && stalled == 0, "deadline depended on polling or blocked the clock");
                Check(!job.TryTake(1, scope, out _, out _) && job.Timeouts == 1, "deadline missed");
            }
            finally { held.TrySetResult(99); release.Set(); }
            Until(() => !job.Busy, "callback failed to drain");
            Check(!job.TryTake(2, scope, out _, out _) && job.Discarded == 1, "timeout delivered");
        });

        test("Pickup independently enforces wall time even if timer dispatch is delayed", () =>
        {
            var clock = new Clock();
            using var entered = new ManualResetEventSlim();
            using var job = new SlowJob<int, int>((n, _) =>
            {
                entered.Set();
                return ValueTask.FromResult(n);
            }, 10, TimeSpan.FromMilliseconds(50), clock);
            Check(job.TrySubmit(1, 0, scope) && entered.Wait(5000), "missing submission");
            clock.Advance(50, fire: false);
            Check(!job.TryTake(1, scope, out _, out _) && job.Timeouts == 1, "picked up an expired result");
        });

        test("Worker exceptions are observed once, without retries or ambient caller state", () =>
        {
            int calls = 0;
            var ambient = new AsyncLocal<int> { Value = 5 };
            using var job = new SlowJob<int, int>((value, _) =>
            {
                Interlocked.Increment(ref calls);
                if (value == 1) throw new InvalidOperationException("expected fault");
                return ValueTask.FromResult(ambient.Value);
            }, 10, timeout);
            Check(job.TrySubmit(1, 1, scope), "missing failing submission");
            Until(() => !job.TryTake(2, scope, out _, out _) && job.Failures == 1, "failure unobserved");
            Check(calls == 1 && !job.Busy && job.TrySubmit(2, 2, scope), "fault parked or retried");
            Check(!job.TryTake(2, scope, out _, out _), "same-tick publication");
            int value = -1;
            Until(() => job.TryTake(3, scope, out value, out _), "replacement failed");
            Check(calls == 2 && value == 0 && ambient.Value == 5, "ambient context escaped");
            ambient.Value = 0;
        });
    }
}
