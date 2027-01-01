using System;
using Next.Contracts;
using Next.Runtime;

namespace Next.Windows;

// Migrate the R51 coarse rectangle comparison without ever carrying a window
// handle, title, or a producer-supplied window identity across the boundary.
[Export("geometry.windows")]
public sealed class Windows : Component
{
    private readonly Input<WindowBatch> _input;
    private readonly Output<DesktopFacts> _output;
    private ObservationKey _last;
    private long _tick;
    private WindowBatch.Buffer _previous;
    private int _width, _height, _count;
    private WindowBox _tracked;
    private Subject _subject;

    public Windows()
    {
        _input = In<WindowBatch>("windows", "/source/windows", optional: true, requireSource: true);
        _output = Out<DesktopFacts>("desktop", "/source/desktop");
    }

    public override void Tick(long tick)
    {
        if (!_input.TryRead(out var batch))
        {
            Clear();
            return;
        }

        var d = batch.Desktop;
        var hit = d.Subject;
        d.Subject = default;
        d.HasWindowPulse = false;
        d.PulseX = d.PulseY = 0;
        var key = d.Key;
        if (!key.Valid || !d.Granted || d.OffStage ||
            d.Column is < 0 or >= 64 || d.Row is < 0 or >= 36 ||
            _last.Valid && key.Resident == _last.Resident && key.Seed == _last.Seed &&
            (key.Epoch < _last.Epoch || key.Epoch == _last.Epoch && key.Now <= _last.Now))
        {
            Clear();
            _output.Write(d);
            return;
        }

        if (!key.Follows(_last) || tick - _tick != Period) Clear();
        _last = key;
        _tick = tick;

        Pulse winner = default, follow = default;
        if (d.Windows && batch.Width > 0 && batch.Height > 0 && batch.Count is >= 0 and <= WindowBatch.Limit)
        {
            WindowBatch.Buffer current = default;
            int count = 0;
            for (int i = 0; i < batch.Count; ++i)
            {
                var r = batch.Boxes[i];
                var box = new WindowBox(Math.Clamp(r.Left, 0, batch.Width), Math.Clamp(r.Top, 0, batch.Height),
                    Math.Clamp(r.Right, 0, batch.Width), Math.Clamp(r.Bottom, 0, batch.Height));
                if (box.Width >= 2 && box.Height >= 2) current[count++] = box;
            }

            if (_width == batch.Width && _height == batch.Height)
                winner = Compare(ref current, count, out follow);
            else
                _tracked = default;
            _width = batch.Width;
            _height = batch.Height;
            _previous = current;
            _count = count;
            if (winner.Strength > 0)
            {
                d.HasWindowPulse = true;
                d.PulseX = CenterX(winner.Box) / _width;
                d.PulseY = CenterY(winner.Box) / _height;
            }
        }
        else ClearBoxes();

        // The strongest pulse stays independent of the particular subject that
        // won attention. A still-visible box alone cannot generate a new pulse.
        var selected = follow.Strength > 0 ? follow : winner;
        if (AuthorizedHit(d, hit))
        {
            d.Subject = hit with { Continuation = !hit.Fresh };
            _tracked = default;
        }
        else if (selected.Strength > 0)
        {
            _tracked = selected.Box;
            d.Subject = new Subject(SubjectKind.Window, CenterX(_tracked) / _width,
                CenterY(_tracked) / _height, selected.Strength, true, follow.Strength > 0);
        }
        else if (_subject.Kind == SubjectKind.Window && ContainsTracked())
            d.Subject = _subject with { Fresh = false, Continuation = true };
        else
            _tracked = default;

        _subject = d.Subject;
        _output.Write(d);
    }

    private bool AuthorizedHit(DesktopFacts d, Subject hit) =>
        (hit.Kind == SubjectKind.Region && d.Windows && d.Region ||
         hit.Kind == SubjectKind.Ambient && d.Ambient) &&
        hit.X is >= 0 and <= 1 && hit.Y is >= 0 and <= 1 && hit.Change is > .02f and <= 1 &&
        (hit.Fresh || hit.Continuation && _subject.Kind == hit.Kind &&
         hit.X == _subject.X && hit.Y == _subject.Y && hit.Change == _subject.Change);

    private void ClearBoxes()
    {
        _previous = default;
        _width = _height = _count = 0;
        _tracked = default;
    }

    private void Clear()
    {
        ClearBoxes();
        _subject = default;
        _last = default;
    }

    private static float CenterX(WindowBox r) => .5f * ((long)r.Left + r.Right);
    private static float CenterY(WindowBox r) => .5f * ((long)r.Top + r.Bottom);

    private bool ContainsTracked()
    {
        if (_tracked.Width <= 0) return false;
        for (int i = 0; i < _count; ++i)
        {
            var r = _previous[i];
            if (Math.Abs(CenterX(r) - CenterX(_tracked)) < .6f &&
                Math.Abs(CenterY(r) - CenterY(_tracked)) < .6f &&
                Math.Abs(r.Width - _tracked.Width) < 1.1f &&
                Math.Abs(r.Height - _tracked.Height) < 1.1f) return true;
        }
        return false;
    }

    private readonly record struct Pulse(WindowBox Box, float Strength);

    private static long Cost(WindowBox a, WindowBox b)
    {
        long dx = Math.Abs((long)a.Left + a.Right - b.Left - b.Right);
        long dy = Math.Abs((long)a.Top + a.Bottom - b.Top - b.Bottom);
        int dw = Math.Abs(a.Width - b.Width), dh = Math.Abs(a.Height - b.Height);
        bool overlap = a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;
        if (dw > Math.Min(a.Width, b.Width) || dh > Math.Min(a.Height, b.Height) ||
            !overlap && Math.Max(dx, dy) > 16) return long.MaxValue;
        return dx + dy + 2L * (dw + (long)dh);
    }

    private Pulse Compare(ref WindowBatch.Buffer current, int count, out Pulse follow)
    {
        follow = default;
        Pulse winner = default;
        int usedOld = 0, usedNew = 0;
        while (true)
        {
            int from = -1, to = -1;
            long best = long.MaxValue;
            for (int i = 0; i < _count; ++i)
            {
                if ((usedOld & (1 << i)) != 0) continue;
                for (int j = 0; j < count; ++j)
                {
                    if ((usedNew & (1 << j)) != 0) continue;
                    long cost = Cost(_previous[i], current[j]);
                    if (cost >= best) continue;
                    best = cost;
                    from = i;
                    to = j;
                }
            }
            if (from < 0) break;
            usedOld |= 1 << from;
            usedNew |= 1 << to;
            var a = _previous[from];
            var b = current[to];
            int resize = Math.Max(Math.Abs(a.Width - b.Width), Math.Abs(a.Height - b.Height));
            float motion = Math.Max(resize, Math.Max(Math.Abs(CenterX(b) - CenterX(a)), Math.Abs(CenterY(b) - CenterY(a))));
            if (motion <= 1)
            {
                // Keep the anchor through one-cell jitter so a second step accumulates.
                current[to] = a;
                continue;
            }
            var move = new Pulse(b, Math.Min(1f, .4f + .1f * motion));
            if (a == _tracked && follow.Strength == 0) follow = move;
            if (move.Strength > winner.Strength) winner = move;
        }

        if (winner.Strength > 0) return winner;
        // R51 takes the foremost unmatched change. A disappearance is never
        // a visible target, even if it precedes a newly uncovered rectangle.
        for (int i = 0; i < Math.Max(count, _count); ++i)
        {
            if (i < count && (usedNew & (1 << i)) == 0) return new Pulse(current[i], .65f);
            if (i < _count && (usedOld & (1 << i)) == 0) break;
        }
        return default;
    }
}
