using System;
using Next.Contracts;
using Next.Runtime;

namespace Next.Workspace;

// Same policy with an explicit synchronous host handshake. The original
// single-request port and all existing configurations remain unchanged.
[Export("workspace.phased37")]
public sealed class PhasedWorkspace() : Workspace(true);

// Per-resident exclusion policy. No coordinate or destination survives a tick.
[Export("workspace.priority37")]
public class Workspace : Component
{
    private readonly Input<WorkRequest> _request;
    private readonly Input<WorkPhase>? _phase;
    private readonly Output<WorkResult> _result;
    private ObservationKey _last;
    private long _lastTick = -1, _hostTick = -1;
    private bool _active, _offered, _lastCaret;
    private int _fresh, _blocked, _attempts;
    private ExitState _state;
    private double _quiet, _retryUntil;
    private bool _native, _leftZone;

    public Workspace() : this(false) { }

    private protected Workspace(bool hosted)
    {
        _request = In<WorkRequest>("request", "/world/work-request");
        if (hosted) _phase = In<WorkPhase>("phase", "/host/work-phase", optional: true, requireSource: true);
        _result = Out<WorkResult>("result", "/world/work-result");
    }

    public override void Tick(long tick)
    {
        var request = _request.Read();
        var (key, sample, body, allowed, _, _, _, _, accepted) = request;
        bool preview = false;
        if (_phase != null)
        {
            bool gap = _hostTick >= 0 && tick - _hostTick != Period;
            _hostTick = tick;
            if (!_phase.TryRead(out var phase) || gap || phase == WorkPhase.None)
            {
                StopInterval(key, false);
                return;
            }
            if (phase == WorkPhase.Reset)
            {
                _lastTick = -1;
                _last = default;
                StopInterval(key, false);
                return;
            }
            if (phase == WorkPhase.Accepted)
            {
                // A synchronous receipt may settle only the last unconsumed offer.
                if (_offered && accepted && key == _last) Accepted(_lastCaret);
                _offered = false;
                _result.Write(new WorkResult(key, false, false, false, false, _state, _attempts, true, false, 0));
                return;
            }
            if (phase is not (WorkPhase.Reserve or WorkPhase.Evaluate))
            {
                StopInterval(key, false);
                return;
            }
            _offered = false;
            preview = phase == WorkPhase.Reserve;
        }
        bool sameResident = _lastTick >= 0 && _last.Resident == key.Resident;
        bool stale = sameResident && (key.Epoch < _last.Epoch ||
            key.Epoch == _last.Epoch && key.Now <= _last.Now);
        if (key.Resident <= 0 || key.Epoch < 0 || !(key.Now >= 0 && key.Now < double.MaxValue) || stale)
        {
            // Do not roll back the last valid owner and clock on a delayed observation.
            StopInterval(key, false);
            return;
        }

        double elapsed = _active ? key.Now - _last.Now : 0;
        bool interrupted = _active && (!sameResident || key.Seed != _last.Seed ||
            key.Epoch != _last.Epoch || _phase == null && tick - _lastTick != Period || elapsed > .8);
        bool valid = body.Valid && sample.Valid;
        var pointer = valid ? new Zone(body, sample.Pointer) : default;
        var caret = valid && sample.HasCaret ? new Zone(body, sample.Caret) : default;
        var work = sample.HasCaret ? caret : pointer;
        bool covered = work.Covers(body.Center);
        if (preview)
        {
            if (!allowed || !valid)
            {
                StopInterval(key, covered);
                return;
            }
            // Read before the renderer releases low-priority hand work. Do not
            // advance a counter, claim travel, or consume a second time sample.
            int fresh = _lastCaret == sample.HasCaret ? _fresh : 0;
            bool wouldReserve = Reserve(sample, covered, ref fresh, out bool inferred);
            _result.Write(new WorkResult(key, !interrupted && wouldReserve, !interrupted && inferred,
                covered, false, _state, _attempts, true, false, 0));
            return;
        }
        _last = key;
        _lastTick = tick;
        if (!allowed || !valid || interrupted)
        {
            StopInterval(key, covered);
            return;
        }

        // In R51 the locomotor acknowledged a real offer between decisions. Only the
        // preceding scheduled observation can supply that offer and its source.
        if (_offered && accepted && elapsed <= (double)Period / TickHz + 1e-9)
            Accepted(_lastCaret);

        _active = true;
        // R51 reset only reservation evidence on a source change. The exit must
        // also earn two observations from one source, even at the same position.
        if (_lastCaret != sample.HasCaret) _fresh = _blocked = 0;
        _lastCaret = sample.HasCaret;
        bool reserved = Reserve(sample, covered, ref _fresh, out bool fallback);
        var decision = Evaluate(request, elapsed, pointer, caret, work, covered, fallback);
        _offered = decision.RequestPixels != 0;
        bool clear = sample.Busy && !covered && _state is ExitState.Idle or ExitState.Cleared;
        _result.Write(new WorkResult(key, reserved, fallback, covered, clear, _state, _attempts,
            decision.Brake, decision.Clearing, decision.RequestPixels));
    }

    private void StopInterval(ObservationKey key, bool covered)
    {
        _active = _offered = _lastCaret = false;
        _fresh = 0;
        _quiet = 0;
        ResetBurst();
        _result.Write(new WorkResult(key, false, false, covered, false, ExitState.Idle, 0, true, false, 0));
    }

    private void ResetBurst()
    {
        _state = ExitState.Idle;
        _attempts = _blocked = 0;
        _native = _leftZone = false;
        _retryUntil = 0;
    }

    private bool Reserve(WorkSample sample, bool covered, ref int fresh, out bool fallback)
    {
        // A parked pointer needs renewed typing evidence. It never becomes a native caret.
        bool inferred = !sample.HasCaret && sample.Flow && sample.StillMs > 12000 &&
            sample.Moves == 0 && sample.Keys >= 2;
        if (!covered || !(sample.Typing || inferred)) fresh = 0;
        else if (sample.FreshInput) fresh = Math.Min(5, fresh + 1);
        fallback = inferred && fresh >= 3;
        return (sample.Typing && fresh >= 2 || fallback) && _state is ExitState.Idle or ExitState.Recheck;
    }

    private void Accepted(bool hasCaret)
    {
        if (_state is not (ExitState.Idle or ExitState.Recheck)) return;
        _state = ExitState.Moving;
        _attempts++;
        _native = hasCaret;
        _leftZone = false;
        _blocked = 0;
    }

    private readonly struct Zone
    {
        private readonly float _x, _radius;

        public Zone(StageLayout body, StagePoint point)
        {
            PixelPoint contact = body.ToPixels(point);
            _x = contact.X;
            float pad = Math.Max(body.Height / (float)PointerCell.Rows, (body.Bottom - body.Top) * .08f);
            _radius = contact.Y >= body.Top - pad && contact.Y <= body.Bottom + pad
                ? body.HalfWidth + Math.Max(body.Width / (float)PointerCell.Columns, pad) : 0;
        }

        public bool Covers(int center) => _radius > 0 && Math.Abs(center - _x) <= _radius;

        // A free endpoint across the user's line of work is still a crossing.
        public bool Crosses(int center, int goal)
        {
            if (_radius <= 0 || center == goal) return false;
            if (Covers(center)) return (goal - center) * (center - _x) < 0;
            return Math.Min(center, goal) <= _x + _radius && Math.Max(center, goal) >= _x - _radius;
        }

        public float Exit(int center, int side) => _radius + (_x - center) * side;
    }

    private static int Exit(StageLayout body, Zone work, Zone other, int side)
    {
        float distance = work.Exit(body.Center, side);
        if (other.Covers(body.Center)) distance = Math.Max(distance, other.Exit(body.Center, side));
        float minimum = body.ToPixels(new Metres(.25f)).Value;
        float margin = body.ToPixels(new Metres(.16f)).Value;
        double required = Math.Ceiling(Math.Max(minimum, distance + margin));
        if (required > int.MaxValue || required > body.ToPixels(new Metres(1.55f)).Value) return 0;
        int pixels = (int)required;
        long goal = (long)body.Center + side * pixels;
        if (goal < body.MinCenter || goal > body.MaxCenter ||
            !other.Covers(body.Center) && other.Crosses(body.Center, (int)goal)) return 0;
        return pixels;
    }

    private readonly record struct Decision(bool Brake, bool Clearing = false, int RequestPixels = 0);

    private Decision Evaluate(WorkRequest request, double elapsed, Zone pointer, Zone caret, Zone work,
        bool covered, bool renewed)
    {
        var (key, sample, body, _, ready, walkingDirection, proposedPixels, settled, _) = request;
        var stop = new Decision(true);
        var other = sample.HasCaret && sample.StillMs >= 500 ? pointer : default;
        int center = body.Center;
        _quiet = sample.Busy || sample.Moves > 0 ? 0 : _quiet + elapsed;
        if (_quiet >= 2 && _state is not (ExitState.Moving or ExitState.Settling)) ResetBurst();
        if (!(sample.Typing || renewed) || !covered) _blocked = 0;
        else if (sample.FreshInput) _blocked = Math.Min(2, _blocked + 1);

        bool sameSource = _native == sample.HasCaret && (_native || sample.StillMs >= 500);
        if (_state is ExitState.Moving or ExitState.Settling)
        {
            if (!sameSource)
            {
                _state = ExitState.Lost;
                return stop;
            }
            if (_state == ExitState.Moving && walkingDirection != 0)
            {
                int next = center + walkingDirection * (int)Math.Ceiling(body.ToPixels(new Metres(.31f)).Value);
                if (covered && (other.Covers(center) || !other.Crosses(center, next)))
                    return new Decision(false, true);
            }

            // Braking can precede a settled pose. Do not chase a new target after leaving the zone.
            _state = ExitState.Settling;
            _leftZone |= !covered;
            if (walkingDirection != 0 || !settled) return stop;
            if (!covered && !other.Covers(center)) _state = ExitState.Cleared;
            else if (_leftZone || _attempts >= 2) _state = ExitState.Blocked;
            else
            {
                _state = ExitState.Recheck;
                _retryUntil = key.Now + 2;
                _blocked = 0;
            }
        }
        if (_state == ExitState.Recheck)
        {
            if (!sameSource || !covered) _state = ExitState.Lost;
            else if (key.Now >= _retryUntil) _state = ExitState.Blocked;
        }
        if (walkingDirection != 0)
            proposedPixels = walkingDirection * (int)Math.Ceiling(body.ToPixels(new Metres(.31f)).Value);
        if (sample.Busy || pointer.Crosses(center, center + proposedPixels) ||
            caret.Crosses(center, center + proposedPixels))
        {
            bool canOffer = _state is ExitState.Idle or ExitState.Recheck;
            if (walkingDirection != 0 || !ready || !sample.FreshInput || !canOffer || _blocked < 2) return stop;
            int left = Exit(body, work, other, -1);
            int right = Exit(body, work, other, 1);
            bool preferLeft = left < right || left == right && center - body.MinCenter > body.MaxCenter - center;
            int offset = left != 0 && (right == 0 || preferLeft) ? -left : right;
            return new Decision(true, false, offset);
        }
        return default;
    }
}
