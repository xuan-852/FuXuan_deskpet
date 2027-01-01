using System;
using System.Collections.Generic;
using Next.Contracts;
using Next.Runtime;

namespace Next.Stage;

// One join owns the time base. A missing publication revokes the previous observation
// immediately, even though both adapters are required when assembling the machine.
[Export("sensor.stage49")]
public sealed class StageSensor : Component
{
    private readonly Input<DesktopFacts> _desktop;
    private readonly Input<BodyFacts> _body;
    private readonly Output<StageSense> _sense;
    private readonly Output<BodyFacts> _measured;
    private readonly Output<WorkRequest> _work;
    private readonly Queue<double> _moves = new(), _keys = new();
    private ObservationKey _last;
    private bool _active, _far, _hasCaret;
    private long _step = -1;
    private uint _clock;
    private int _column, _row, _edits;
    private double _moved, _lastChange, _flowUntil, _pulseAt, _edited;
    private float _pulse, _bearing, _caretX, _caretY;

    public StageSensor()
    {
        _desktop = In<DesktopFacts>("desktop", "/source/desktop", optional: true, requireSource: true);
        _body = In<BodyFacts>("body", "/source/body", optional: true, requireSource: true);
        _measured = Out<BodyFacts>("measured", "/world/body");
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
        if (!seen || d.Key != key || !d.Granted || !b.Valid || !b.OnGround || !Sane(b) ||
            !d.OffStage && (d.Column is < 0 or >= 64 || d.Row is < 0 or >= 36))
        {
            Revoke(key);
            return;
        }
        if (!continuous) Reset(key.Now);
        _active = true;
        _far = d.OffStage;
        bool changed = continuous && _clock != d.InputClock;
        _clock = d.InputClock;
        bool caret = b.CanSample && d.Windows && d.HasCaret && Point(d.CaretX, d.CaretY);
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
            Point(d.PulseX, d.PulseY) && Math.Abs(d.PulseX - subject.X) <= 1f / 63 &&
            Math.Abs(d.PulseY - subject.Y) <= 1f / 36;
        bool away = _far && !work.Valid;
        _measured.Write(b);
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

    private static bool Point(float x, float y) => x >= 0 && x <= 1 && y >= 0 && y <= 1;

    private static bool Sane(BodyFacts b) =>
        float.IsFinite(b.Yaw) && float.IsFinite(b.LeftProgress) && float.IsFinite(b.RightProgress) &&
        float.IsFinite(b.LeftRoom) && float.IsFinite(b.RightRoom) && b.WorkshopId >= 0 &&
        Point(b.Curiosity, b.Absorption) && b.RestDrive >= 0 && b.RestDrive <= 1;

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
        return grant && Point(s.X, s.Y) && s.Change > .02f && s.Change <= 1 ? s : default;
    }

    private WorkSample Away(DesktopFacts d, bool caret, bool changed)
    {
        if (!caret)
        {
            _edits = 0;
            _hasCaret = false;
            _caretX = _caretY = 0;
            return default;
        }
        double now = d.Key.Now;
        bool edit = changed && _hasCaret && (_caretX != d.CaretX || _caretY != d.CaretY);
        _hasCaret = true;
        _caretX = d.CaretX;
        _caretY = d.CaretY;
        if (now - _edited > 1.5) _edits = 0;
        if (edit)
        {
            _edited = now;
            _edits = Math.Min(2, _edits + 1);
        }
        return _edits == 0 ? default : new WorkSample(_caretX, _caretY, 0, _edits, 0, true, _caretX, _caretY, edit);
    }

    private WorkSample Local(DesktopFacts d, bool continuous, bool changed, bool caret,
        out bool flow, out float strength)
    {
        double now = d.Key.Now;
        int distance = continuous ? Math.Max(Math.Abs(d.Column - _column), Math.Abs(d.Row - _row)) : 0;
        _column = d.Column;
        _row = d.Row;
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
            _bearing = 1 - 2f * _column / 63;
        }
        strength = _pulse * Math.Max(0, 1 - (float)(now - _pulseAt) / 1.25f);
        return new WorkSample((_column + .5f) / 64, (_row + .5f) / 36,
            (int)Math.Min(600000, (now - _moved) * 1000), _keys.Count, _moves.Count,
            flow, caret ? d.CaretX : -1, caret ? d.CaretY : -1, changed && distance == 0);
    }

    private void Reset(double now)
    {
        _moves.Clear();
        _keys.Clear();
        _moved = _lastChange = now;
        _flowUntil = _pulseAt = _edited = 0;
        _pulse = _bearing = _caretX = _caretY = 0;
        _column = _row = _edits = 0;
        _clock = 0;
        _active = _hasCaret = false;
    }

    private void Revoke(ObservationKey key)
    {
        Reset(key.Now);
        _measured.Write(new BodyFacts { Key = key });
        _sense.Write(new StageSense(key, true, false, false, default, 0, 0, default, false));
        _work.Write(new WorkRequest(key, default, default, false, false, 0, 0, false, false));
    }
}
