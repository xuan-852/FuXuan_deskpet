using System;
using Next.Contracts;
using Next.Runtime;

namespace Next.Attention;

// Input is already a local, permitted measurement. The numeric track is scoped to
// this graph; coordinates alone never restore an identity after a discontinuity.
[Export("attention.local51")]
public sealed class Attention : Component
{
    private readonly Input<LocalContext> _context;
    private readonly Input<BodyFacts> _body;
    private readonly Input<StageSense> _sense;
    private readonly Input<ActivityDecision> _prior;
    private readonly Output<AttentionTarget> _focus;
    private ObservationKey _last;
    private AttentionTarget _offered;
    private SubjectKind _kind;
    private long _next, _track, _episode;
    private double _start, _change, _clusterAt, _typingAt, _caretAt, _visualAt, _windowAt;
    private float _cx, _cy, _lx, _ly, _vx, _vy;
    private bool _cluster, _returning, _windows, _region;
    private long _consumed;
    private double _until;

    public Attention()
    {
        _context = In<LocalContext>("context", "/world/context");
        _body = In<BodyFacts>("body", "/world/body");
        _sense = In<StageSense>("sense", "/world/sense");
        _prior = In<ActivityDecision>("prior", "/activities/decision", 1, optional: true, previous: true, requireSource: true);
        _focus = Out<AttentionTarget>("focus", "/world/focus");
    }

    public override void Tick(long tick)
    {
        var b = _body.Read();
        var s = _sense.Read();
        var c = _context.Read();
        var k = b.Key;
        if (s.Key != k || c.Key != k || s.Revoked || s.Away || !k.Valid || b.Cancel || b.Call || !b.Free || b.Busy)
        {
            Reset();
            _focus.Write(new AttentionTarget(k, default, 0, 0, 0, 0, false));
            return;
        }
        if (!k.Follows(_last) || _windows && !s.Windows || _region && !s.Region)
        {
            Reset();
            _start = k.Now;
        }
        _windows = s.Windows;
        _region = s.Region;
        bool presented = c.ReadyToLook && Presented(b);
        var subject = s.Subject;
        Track(subject, k.Now, presented && _offered.Id == _track);
        var w = s.Work;
        bool typing = w is { HasCaret: true, Typing: true };
        if (typing)
        {
            if (!_cluster) _returning = k.Now - _typingAt >= 60;
            if (!_cluster || Far(w.CaretX, w.CaretY, _cx, _cy, .04f))
                (_cx, _cy, _clusterAt) = (w.CaretX, w.CaretY, k.Now);
            _typingAt = k.Now;
        }
        _cluster = typing;
        if (!typing) _cx = _cy = 0;

        var result = new AttentionTarget(k, default, 0, 0, 0, 0, false);
        if (c.ReadyToLook && c.Shared && !c.Blocked)
        {
            float drive = Math.Clamp(.75f + .45f * b.Curiosity - .15f * b.Absorption - .12f * b.RestDrive, .5f, 1.2f);
            bool preview = b.GlanceReady && b.WithinView && b.Stable && !b.HasCommand && !b.Engaged &&
                !b.SuspendedTravel && !b.Viewing && k.Now - _start >= 2;
            bool locus = preview && typing && c.Flow && k.Now - _clusterAt >= .75 &&
                (_caretAt < 0 || (Far(_cx, _cy, _lx, _ly, .16f) ? k.Now - _caretAt >= 14 : _returning));
            bool region = subject.Kind == SubjectKind.Region;
            bool glance = preview && _track > 0 && s.PulseMatches &&
                (region ? subject.Change >= .22f && k.Now - _change <= .8 &&
                    k.Now - _visualAt >= (Far(subject.X, subject.Y, _vx, _vy, .12f) ? 8 : 26) :
                subject.Kind == SubjectKind.Window && k.Now - _change <= .45 && k.Now - _windowAt >= 1.5);
            float interest = subject.Change;
            float score = (region ? .38f + .45f * interest : .42f + .15f * interest) * drive;
            float bonus = .16f * drive * Math.Clamp(b.Absorption + (s.Flow ? .75f : 0), 0, 1);
            bool desktop = _track > 0 && (glance || !c.Flow && !region);
            // A presentation spends the next admission, not the remainder of this look.
            // Loss of the measured object or an editing-area transfer still wins immediately.
            bool continuing = preview && presented && _offered.Preview && k.Now < _until;
            if (continuing && _offered.Kind == SubjectKind.Caret && typing && c.Flow &&
                !Far(_lx, _ly, w.CaretX, w.CaretY, .16f))
                result = Pulse(k, SubjectKind.Caret, w.CaretX, w.CaretY, .46f * drive);
            else if (continuing && _offered.Id == _track && s.PulseMatches)
                result = new AttentionTarget(k, subject.Kind, _track, subject.X, subject.Y, interest, true);
            else if (locus && (!glance || .46f * drive + bonus > score))
                result = Pulse(k, SubjectKind.Caret, w.CaretX, w.CaretY, .46f * drive);
            else if (!c.Flow && c.Pointer > .02f && (!desktop ||
                !presented && c.Pointer > (subject.Fresh ? interest : .35f * interest)))
                result = Pulse(k, SubjectKind.Pointer, w.X, w.Y, c.Pointer);
            else if (desktop)
                result = new AttentionTarget(k, subject.Kind, _track, subject.X, subject.Y, interest, glance);
        }
        _offered = result;
        _last = k;
        _focus.Write(result);
    }

    private void Track(Subject s, double now, bool engaged)
    {
        bool continues = _track > 0 && s.Continuation && _kind == s.Kind;
        if (s.Kind == SubjectKind.None || !s.Fresh && (!continues || now - _change > 2 && !engaged))
        {
            _track = 0;
            _kind = default;
            return;
        }
        if (!continues) _track = _next < int.MaxValue ? ++_next : 0;
        _kind = s.Kind;
        if (s.Fresh) _change = now;
    }

    private AttentionTarget Pulse(ObservationKey k, SubjectKind kind, float x, float y, float strength)
    {
        if (_offered.Kind != kind || !k.Follows(_last, .65) ||
            kind == SubjectKind.Caret && Far(x, y, _offered.X, _offered.Y, .16f)) ++_episode;
        return new AttentionTarget(k, kind, (1L << 32) + _episode, x, y, strength, kind == SubjectKind.Caret);
    }

    // Only the adapter's presentation of the previous winning ticket consumes cooldown.
    private bool Presented(BodyFacts b)
    {
        if (b.PresentedTicket <= 0 || _offered.Id == 0 || b.PresentedTarget != _offered.Id ||
            !_prior.TryRead(out var prev) || prev.Resident != _last.Resident || prev.Epoch != _last.Epoch ||
            prev.Now != _last.Now || !prev.Choice.Active || !prev.Choice.Authoritative ||
            prev.Choice.Ticket != b.PresentedTicket || prev.Choice.Target != _offered.Id) return false;
        if (_offered.Preview && _consumed != b.PresentedTicket)
        {
            _consumed = b.PresentedTicket;
            _until = _last.Now + (_offered.Kind switch
            {
                SubjectKind.Caret => 1.30,
                SubjectKind.Region => 1.25,
                _ => 1.50
            });
            if (_offered.Kind == SubjectKind.Caret)
                (_lx, _ly, _caretAt, _returning) = (_offered.X, _offered.Y, b.Key.Now, false);
            else if (_offered.Kind == SubjectKind.Region)
                (_vx, _vy, _visualAt) = (_offered.X, _offered.Y, b.Key.Now);
            else if (_offered.Kind == SubjectKind.Window) _windowAt = b.Key.Now;
        }
        return true;
    }

    private static bool Far(float x, float y, float x0, float y0, float radius) =>
        (x - x0) * (x - x0) + (y - y0) * (y - y0) >= radius * radius;

    private void Reset()
    {
        _last = default;
        _offered = default;
        _kind = default;
        _track = _consumed = 0;
        _until = 0;
        _cluster = _returning = _windows = _region = false;
        _cx = _cy = _lx = _ly = _vx = _vy = 0;
        _typingAt = _caretAt = _visualAt = _windowAt = -100;
    }
}
