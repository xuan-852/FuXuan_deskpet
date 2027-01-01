using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;
using Oracle.Work;

namespace Next.Compare;

[Export("check.stage")]
public sealed class SenseFeed : Component
{
    private readonly Output<DesktopFacts> _desktop;
    private readonly Output<BodyFacts> _body;

    public SenseFeed()
    {
        _desktop = Out<DesktopFacts>("desktop", "/source/desktop");
        _body = Out<BodyFacts>("body", "/source/body");
    }

    public override void Tick(long tick)
    {
        var d = SenseParity.Frames[(int)tick];
        _desktop.Write(d);
        _body.Write(new BodyFacts { Key = d.Key, Valid = true, OnGround = true, CanSample = true });
    }
}

// The same authorized cells enter the extracted M15/R49 methods and the real
// sensor plugin. No native input, window geometry or permission changes here.
internal static class SenseParity
{
    internal static readonly DesktopFacts[] Frames = Generate();

    private static DesktopFacts[] Generate()
    {
        var frames = new List<DesktopFacts>();
        uint clock = uint.MaxValue - 3;
        double now = 0;
        void Add(int x, int y, bool changed = false, bool away = false, int caret = -1,
            int line = 29, double elapsed = .25)
        {
            if (changed) clock = unchecked(clock + 1);
            now += elapsed;
            frames.Add(new DesktopFacts
            {
                Key = new ObservationKey(1, 49, 1, now), Granted = true, Windows = true,
                OffStage = away, Column = away ? 0 : x, Row = away ? 0 : y, InputClock = clock,
                HasCaret = caret >= 0, CaretX = caret >= 0 ? (caret + .5f) / 64 : -1,
                CaretY = caret >= 0 ? (line + .5f) / 36 : -1
            });
        }

        // Cursor sweep, decay without input, input timestamp wraparound, flow and dwell cap.
        Add(0, 0);
        Add(1, 0, true);
        Add(63, 35, true);
        for (int i = 0; i < 7; i++) Add(63, 35);
        Add(31, 17);
        for (int i = 0; i < 16; i++) Add(31, 17, true, caret: i);
        for (int i = 0; i < 2402; i++) Add(31, 17);
        Add(32, 17, true, elapsed: 1);
        Add(2, 4, true, elapsed: 1.25);

        // Pointer off stage, then an on-stage caret. Neither clock-only nor
        // caret-only changes provide the same evidence as simultaneous changes.
        for (int i = 0; i < 11; i++) Add(0, 0, away: true);
        Add(0, 0, true, true, 4);
        Add(0, 0, true, true, 4);
        Add(0, 0, false, true, 5);
        Add(0, 0, true, true, 6);
        Add(0, 0, true, true, 6, 30);
        for (int i = 0; i < 10; i++) Add(0, 0, away: true, caret: 6, line: 30);
        Add(0, 0, true, true, 10);
        Add(0, 0, true, true, 11, elapsed: 1.25);
        Add(63, 35, true);

        for (int seed = 0; seed < 8; seed++)
        {
            var rng = new Random(49000 + seed);
            bool away = false;
            int column = 32, row = 17, edit = 20;
            for (int i = 0; i < 512; i++)
            {
                if (rng.Next(17) == 0) away = !away;
                if (!away && rng.Next(4) == 0) { column = rng.Next(64); row = rng.Next(36); }
                if (rng.Next(3) == 0) edit = rng.Next(64);
                Add(column, row, rng.Next(2) == 0, away, rng.Next(6) == 0 ? -1 : edit,
                    elapsed: i == 0 ? 1.25 : .25);
            }
        }
        return frames.ToArray();
    }

    private static void Check<T>(int index, string field, T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Stage frame {index} {field}: expected {expected}, received {actual}.");
    }

    internal static object Run(IEnumerable<Assembly> plugins)
    {
        var profile = new Profile(4, [new("check.stage", "source", 1), new("sensor.stage49", "stage", 1)], []);
        using var graph = RuntimeGraph.Compile(profile, plugins.Append(typeof(SenseFeed).Assembly).Distinct().ToArray());
        var sensor = new M15DesktopSense { StageWork = new StageSense49(), WorkspaceEnabled = true };
        int switches = 0, busyAway = 0, quietAway = 0, editsAway = 0, flow = 0, pointer = 0, capped = 0;
        for (int i = 0; i < Frames.Length; i++)
        {
            var d = Frames[i];
            graph.Step();
            var actual = (StageSense)graph.LastPublications().Single(p => p.Port == "stage.sense").Value;
            var observed = d.OffStage
                ? sensor.ObserveAway(d.Key.Now, d.InputClock, d.CaretX, d.CaretY)
                : sensor.Observe(d.Key.Now, d.InputClock, d.Column, d.Row, d.CaretX, d.CaretY);
            var work = sensor.TakeWorkspace();
            var output = actual.Work;
            Check(i, "Key", d.Key, actual.Key);
            Check(i, "Revoked", false, actual.Revoked);
            Check(i, "Away", sensor.IsAway, actual.Away);
            Check(i, "Flow", observed.Flow, actual.Flow);
            Check(i, "Pointer", observed.Strength, actual.Pointer);
            Check(i, "Bearing", observed.Cue, actual.Bearing);
            Check(i, "Subject", default(Subject), actual.Subject);
            Check(i, "PulseMatches", true, actual.PulseMatches);
            Check(i, "Work.X", work.X, output.X);
            Check(i, "Work.Y", work.Y, output.Y);
            Check(i, "Work.CaretX", work.CaretX, output.CaretX);
            Check(i, "Work.CaretY", work.CaretY, output.CaretY);
            Check(i, "Work.StillMs", work.StillMs, output.StillMs);
            Check(i, "Work.Keys", work.Keys, output.Keys);
            Check(i, "Work.Moves", work.Moves, output.Moves);
            Check(i, "Work.Valid", work.Valid, output.Valid);
            Check(i, "Work.Flow", work.Flow, output.Flow);
            Check(i, "Work.FreshInput", work.FreshInput, output.FreshInput);
            Check(i, "Work.HasCaret", work.HasCaret, output.HasCaret);
            Check(i, "Work.Busy", work.Busy, output.Busy);
            Check(i, "Work.MutePointer", work.MutePointer, output.MutePointer);
            Check(i, "Work.Typing", work.Typing, output.Typing);
            if (i > 0 && Frames[i - 1].OffStage != d.OffStage) switches++;
            if (actual.Away && actual.Flow) busyAway++;
            if (actual.Away && !actual.Flow) quietAway++;
            if (d.OffStage && output.HasCaret && output.FreshInput) editsAway++;
            if (!d.OffStage && actual.Flow) flow++;
            if (actual.Pointer > 0) pointer++;
            if (output.StillMs == 600000) capped++;
        }
        if (switches < 2 || busyAway == 0 || quietAway == 0 || editsAway == 0 ||
            flow == 0 || pointer == 0 || capped == 0 || sensor.ValidSamples != Frames.Length)
            throw new InvalidOperationException("Incomplete stage sensor comparison coverage.");
        return new
        {
            Source = "generated 4 Hz with pauses, authorized cells, fixed resident and epoch, no windows",
            Frames = Frames.Length, ExactMatches = Frames.Length, UnexpectedDifferences = 0,
            MonitorSwitches = switches, BusyAway = busyAway, QuietAway = quietAway, CaretEditsAway = editsAway,
            LocalFlow = flow, Pointer = pointer, CappedDwell = capped
        };
    }
}
