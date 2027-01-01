using System;
using System.Threading;
using System.Threading.Tasks;

namespace Next.Runtime;

// Opaque identity supplied by the caller. Equality of all three values is required.
public readonly record struct JobScope(long Owner, long Generation, long Epoch);

// One graph owner, one slot, no queue. Construct on Start and dispose on Stop.
// Workers receive only a copied value and a token. Never close over ports or host
// state. Poll with the current scope on each tick, or Cancel if observation is lost.
public sealed class SlowJob<TIn, TOut> : IDisposable where TIn : unmanaged where TOut : unmanaged
{
    private enum End { Pending, Taken, Withdrawn, TimedOut }
    private readonly record struct Outcome(bool Success, TOut Value);

    private sealed class Flight
    {
        internal readonly long Tick, Started;
        internal readonly JobScope Scope;
        internal readonly Task<Outcome> Worker;
        internal Task? Drain;
        private readonly ITimer _timer;
        private readonly CancellationTokenSource _source = new();
        private readonly TaskCompletionSource _signalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _end;

        internal Flight(SlowJob<TIn, TOut> job, TIn input, long tick, JobScope scope)
        {
            Tick = tick;
            Scope = scope;
            Started = job._time.GetTimestamp();
            _timer = job._time.CreateTimer(static state => ((Flight)state!).Finish(End.TimedOut),
                this, job._timeout, Timeout.InfiniteTimeSpan);
            var work = job._work;
            Worker = Task.Run(async () =>
            {
                var token = _source.Token;
                try
                {
                    token.ThrowIfCancellationRequested();
                    return new Outcome(true, await work(input, token).ConfigureAwait(false));
                }
                catch (Exception) { return new Outcome(false, default); }
            });
        }

        internal End State => (End)Volatile.Read(ref _end);

        // The wall timer can race with the owner. Exactly one outcome wins.
        internal bool Finish(End end)
        {
            if (Interlocked.CompareExchange(ref _end, (int)end, (int)End.Pending) != (int)End.Pending)
                return false;
            if (end != End.Taken) _ = SignalAsync();
            return true;
        }

        private async Task SignalAsync()
        {
            try { await _source.CancelAsync().ConfigureAwait(false); }
            catch (AggregateException) { /* A cancellation callback failed. Never publish or retry. */ }
            finally { _signalled.TrySetResult(); }
        }

        internal async Task ReleaseAsync()
        {
            _timer.Dispose();
            if (State != End.Taken) await _signalled.Task.ConfigureAwait(false);
            await Worker.ConfigureAwait(false);
            _source.Dispose();
        }
    }

    private readonly int _owner = Environment.CurrentManagedThreadId;
    private readonly Func<TIn, CancellationToken, ValueTask<TOut>> _work;
    private readonly int _maxAge;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private long _tick = -1, _submitted = -1;
    private Flight? _flight;

    public SlowJob(Func<TIn, CancellationToken, ValueTask<TOut>> work, int maxAge, TimeSpan timeout,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (maxAge < 1) throw new ArgumentOutOfRangeException(nameof(maxAge));
        if (timeout < TimeSpan.FromMilliseconds(1) || timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _work = work;
        _maxAge = maxAge;
        _timeout = timeout;
        _time = timeProvider ?? TimeProvider.System;
    }

    // Diagnostics are updated by the owner on polling, submission or cancellation.
    public bool Busy => _flight != null && _flight.Drain?.IsCompleted != true;
    public bool Stopped { get; private set; }
    public long Rejected { get; private set; }
    public long Discarded { get; private set; }
    public long Timeouts { get; private set; }
    public long Failures { get; private set; }

    private void RequireOwner()
    {
        if (Environment.CurrentManagedThreadId != _owner)
            throw new InvalidOperationException("Slow job calls must run on the owning thread.");
    }

    private void Collect()
    {
        if (_flight is not { } job || job.State == End.Pending) return;
        if (job.Drain == null)
        {
            if (job.State != End.Taken) Discarded++;
            if (job.State == End.TimedOut) Timeouts++;
            job.Drain = job.ReleaseAsync();
        }
        // Ignoring cancellation cannot free a slot for a second concurrent worker.
        if (job.Drain.IsCompleted) _flight = null;
    }

    private bool Advance(long tick, JobScope scope)
    {
        RequireOwner();
        if (Stopped || tick < 0 || tick < _tick) return false;
        _tick = tick;
        if (_flight is { } job)
        {
            if (_time.GetElapsedTime(job.Started) >= _timeout) job.Finish(End.TimedOut);
            else if (scope != job.Scope || tick - job.Tick > _maxAge) job.Finish(End.Withdrawn);
            Collect();
        }
        return true;
    }

    public bool TrySubmit(TIn input, long tick, JobScope scope)
    {
        if (!Advance(tick, scope) || tick == _submitted || _flight != null)
        {
            Rejected++;
            return false;
        }
        // Do not carry ambient AsyncLocal state from the graph into the worker or timer.
        using var suppressed = ExecutionContext.IsFlowSuppressed() ? default : ExecutionContext.SuppressFlow();
        _flight = new Flight(this, input, tick, scope);
        _submitted = tick;
        return true;
    }

    // First eligible on the next global tick. maxAge is inclusive. No waiting
    // for completion, and a completed result still needs a valid lease at pickup.
    public bool TryTake(long tick, JobScope scope, out TOut result, out long sourceTick)
    {
        result = default;
        sourceTick = -1;
        if (!Advance(tick, scope) || _flight is not { } job || tick <= job.Tick ||
            !job.Worker.IsCompleted || !job.Finish(End.Taken)) return false;
        var outcome = job.Worker.GetAwaiter().GetResult();
        Collect();
        if (!outcome.Success)
        {
            Failures++;
            return false;
        }
        result = outcome.Value;
        sourceTick = job.Tick;
        return true;
    }

    public void Cancel()
    {
        RequireOwner();
        _flight?.Finish(End.Withdrawn);
        Collect();
    }

    public void Stop()
    {
        Cancel();
        Stopped = true;
    }

    public void Dispose() => Stop();
}
