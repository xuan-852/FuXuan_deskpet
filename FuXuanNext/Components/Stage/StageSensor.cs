using System;
using System.Collections.Generic;
using Next.Contracts;
using Next.Runtime;

namespace Next.Stage;

// One join owns the time base. A missing publication revokes the previous observation
// immediately, even though both adapters are required when assembling the machine.
[Export("sensor.stage49")]
public sealed class StageSensor() : StagePolicy(false);

[Export("sensor.confirmed")]
public sealed class ConfirmedSensor() : StagePolicy(true);

public abstract class StagePolicy : Component
{
    private readonly Input<BodyIntent>? _dispatch;
    private readonly Input<DesktopFacts> _desktop;
    private readonly Input<BodyFacts> _body;
    private readonly Output<StageSense> _sense;
    private readonly Output<MeasuredBody> _measured;
    private readonly Output<WorkRequest> _work;
    private readonly Queue<double> _moves = new(), _keys = new();
    private ObservationKey _last;
    private bool _active, _far, _hasCaret;
    private long _step = -1;
    private uint _clock;
    private PointerCell _cell;
    private StagePoint _caret;
    private int _edits;
    private double _moved, _lastChange, _flowUntil, _pulseAt, _edited;
    private float _pulse, _bearing;

    protected StagePolicy(bool requireDispatch)
    {
        if (requireDispatch) _dispatch = Dispatched<BodyIntent>("dispatched", "/boundary/body");
        _desktop = In<DesktopFacts>("desktop", "/source/desktop", optional: true, requireSource: true);
        _body = In<BodyFacts>("body", "/source/body", optional: true, requireSource: true);
        _measured = Out<MeasuredBody>("measured", "/world/body");
        _sense = Out<StageSense>("sense", "/world/sense");
        _work = Out<WorkRequest>("request", "/world/work-request");
    }

    public override void Tick(long tick)
    {
        bool seen = _desktop.TryRead(out var d);
        bool measured = _body.TryRead(out var b);
        var key = b.Key;
        bool same = _last.Valid && key.Resident == _last.Resident;
        if (!measured || !key.Valid || same && (key.Seed != _last.Seed || key.Epoch < _last.Epoch ||
            key.Epoch == _last.Epoch && key.Now <= _last.Now))
        {
            if (_last.Valid) Revoke(_last);
            return;
        }

        bool continuous = _active && key.Follows(_last) && tick - _step == Period && d.OffStage == _far;
        _last = key;
        _step = tick;
        if (_dispatch != null)
        {
            // Preserve measured positions even when the operator or another system moved
            // the body. Only credit this graph for requests it actually delivered.
            bool sent = _dispatch.TryRead(out var prior) && key.Follows(prior.Key);
            b.Accepted &= sent && prior.Kind == BodyIntentKind.Yield && prior.RequestPixels != 0;
            if (!sent || prior.Kind != BodyIntentKind.Activity ||
                b.PresentedTicket != prior.Choice.Ticket || b.PresentedTarget != prior.Choice.Target)
            {
                b.PresentedTicket = b.PresentedTarget = 0;
                b.PrivateTravel = false;
            }
            b.PrivateTravel &= prior.Private && prior.AllowTravel;
        }
        if (!seen || d.Key != key || !d.Granted || !MeasuredBody.TryMeasure(b, out var body) ||
            !d.OffStage && !d.Cell.Valid)
        {
            Revoke(key);
            return;
        }
        if (!continuous) Reset(key.Now);
        _active = true;
        _far = d.OffStage;
        bool changed = continuous && _clock != d.InputClock;
        _clock = d.InputClock;
        bool caret = b.CanSample && d.Windows && d.HasCaret && d.Caret.Valid;
        WorkSample work;
        bool flow;
        float strength = 0;
        if (_far)
        {
            if (changed) _lastChange = key.Now;
            work = Away(d, caret, changed);
            flow = work.Valid || key.Now - _lastChange < 2;
        }
        else
        {
            work = Local(d, continuous, changed, caret, out flow, out strength);
            if (!b.CanSample) work = default;
        }

        Subject subject = _far ? default : Authorize(d);
        bool matched = subject.Kind != SubjectKind.Window || !d.HasWindowPulse ||
            subject.Position.MatchesPulse(d.Pulse);
        bool away = _far && !work.Valid;
        _measured.Write(body);
        _sense.Write(new StageSense(key, false, away, flow, work, strength,
            strength > 0 ? _bearing : 0, subject, matched, d.Windows, d.Windows && d.Region));

        bool allowed = !away && b.CanSample && b.CanYield && b.Free && !b.Cancel && !b.Call &&
            !b.StayNearby && !b.Busy;
        bool settled = b.Stable && b.Settled && !b.Walking;
        bool ready = settled && !b.GoalPending && !b.Engaged && !b.SuspendedTravel &&
            !b.Recall && !b.Viewing && !b.Carrying && !b.HasCommand && b.YieldReady;
        _work.Write(new WorkRequest(key, work, b.Layout, allowed, ready, b.WalkingDirection,
            b.ProposedPixels, settled, b.Accepted && continuous));
    }

    private static Subject Authorize(DesktopFacts d)
    {
        var s = d.Subject;
        bool grant = s.Kind switch
        {
            SubjectKind.Window => d.Windows,
            SubjectKind.Region => d.Windows && d.Region,
            SubjectKind.Ambient => d.Ambient,
            _ => false
        };
        return grant && s.Position.Valid && s.Change > .02f && s.Change <= 1 ? s : default;
    }

    private WorkSample Away(DesktopFacts d, bool caret, bool changed)
    {
        if (!caret)
        {
            _edits = 0;
            _hasCaret = false;
            _caret = default;
            return default;
        }
        double now = d.Key.Now;
        bool edit = changed && _hasCaret && _caret != d.Caret;
        _hasCaret = true;
        _caret = d.Caret;
        if (now - _edited > 1.5) _edits = 0;
        if (edit)
        {
            _edited = now;
            _edits = Math.Min(2, _edits + 1);
        }
        return _edits == 0 ? default : new WorkSample(_caret, 0, _edits, 0, true, _caret, edit);
    }

    private WorkSample Local(DesktopFacts d, bool continuous, bool changed, bool caret,
        out bool flow, out float strength)
    {
        double now = d.Key.Now;
        int distance = continuous ? d.Cell.DistanceTo(_cell) : 0;
        _cell = d.Cell;
        if (distance > 0)
        {
            _moves.Enqueue(now);
            _moved = now;
        }
        else if (changed) _keys.Enqueue(now);
        while (_moves.TryPeek(out var move) && now - move >= 1) _moves.Dequeue();
        while (_keys.TryPeek(out var key) && now - key >= 1) _keys.Dequeue();
        if (_keys.Count >= 3 || _keys.Count >= 1 && _moves.Count + _keys.Count >= 6)
            _flowUntil = now + 1.25;
        flow = now < _flowUntil;
        if (flow) _pulse = _bearing = 0;
        else if (distance > 0 && changed)
        {
            _pulse = Math.Min(1, distance / 10f);
            _pulseAt = now;
            _bearing = 1 - 2f * _cell.Column / (PointerCell.Columns - 1);
        }
        strength = _pulse * Math.Max(0, 1 - (float)(now - _pulseAt) / 1.25f);
        return new WorkSample(_cell.Center(),
            (int)Math.Min(600000, (now - _moved) * 1000), _keys.Count, _moves.Count,
            flow, caret ? d.Caret : null, changed && distance == 0);
    }

    private void Reset(double now)
    {
        _moves.Clear();
        _keys.Clear();
        _moved = _lastChange = now;
        _flowUntil = _pulseAt = _edited = 0;
        _pulse = _bearing = 0;
        _cell = default;
        _caret = default;
        _edits = 0;
        _clock = 0;
        _active = _hasCaret = false;
    }

    private void Revoke(ObservationKey key)
    {
        Reset(key.Now);
        _measured.Write(MeasuredBody.Revoked(key));
        _sense.Write(new StageSense(key, true, false, false, default, 0, 0, default, false));
        _work.Write(new WorkRequest(key, default, default, false, false, 0, 0, false, false));
    }
}
