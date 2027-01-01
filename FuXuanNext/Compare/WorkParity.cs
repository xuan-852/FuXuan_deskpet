using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;
using Oracle.Work;

namespace Next.Compare;

[Export("check.workspace")]
public sealed class WorkFeed : Component
{
    private readonly Output<WorkRequest> _request;
    public WorkFeed() => _request = Out<WorkRequest>("request", "/world/work-request");
    public override void Tick(long tick) => _request.Write(WorkParity.Cases[(int)tick].Request);
}

// Replay from measured layout and aggregated input to workspace decisions only.
// Neither the native desktop sampler nor the actual walk is part of this check.
internal static class WorkParity
{
    internal readonly record struct Case(WorkRequest Request, bool ChangedSource);
    internal static readonly Case[] Cases = Generate();

    private static Case[] Generate()
    {
        var rows = new List<Case>();
        var stage = new StageLayout(2048, 1152, 1024, 96, 1952, 800, 1088, 56, 200);
        var caret = new WorkSample(.2f, .8f, 700, 2, 0, true, .5f, .8f);
        var pointer = new WorkSample(.5f, .8f, 700, 2, 0, true);
        void Add(WorkSample input, StageLayout? geometry = null, bool allowed = true,
            bool ready = true, int direction = 0, int travel = 0, bool settled = true,
            bool accepted = false, bool changedSource = false)
        {
            var key = new ObservationKey(1, 37, 1, rows.Count * .25);
            rows.Add(new Case(new WorkRequest(key, input, geometry ?? stage, allowed, ready,
                direction, travel, settled, accepted), changedSource));
        }
        void Reset() => Add(caret, allowed: false);
        void Offer()
        {
            Reset();
            Add(caret);
            Add(caret);
        }

        // Acknowledged step, measured clearance while still walking, then settled.
        var moved = stage;
        moved.Center += 124;
        Offer();
        Add(caret, accepted: true, direction: 1, settled: false);
        Add(caret, moved, direction: 1, settled: false);
        Add(caret, moved, settled: false);
        Add(caret, moved);

        // Stopped short twice. Require two fresh samples to initiate the retry.
        Offer();
        Add(caret, accepted: true);
        Add(caret);
        Add(caret);
        Add(caret, accepted: true);
        for (int i = 0; i < 9; i++) Add(new WorkSample(.5f, .8f, 1500, 0, 0, false));
        Offer();
        Add(caret, accepted: true);
        for (int i = 0; i < 9; i++) Add(caret, ready: false);
        Offer();
        Add(pointer, accepted: true, direction: 1);
        Add(caret, default(StageLayout));
        Add(new WorkSample(-1, .8f, 700, 2, 0, true));

        // One deliberate tightening. A single sample at each of two different
        // sources must no longer trigger a walk, in either order.
        Reset();
        Add(pointer);
        Add(caret, changedSource: true);
        Reset();
        Add(caret);
        Add(pointer, changedSource: true);

        // Sweep the inclusive edges in pixels, pointer renewal, typing and freshness.
        foreach (bool native in new[] { false, true })
        foreach (int still in new[] { 0, 499, 500, 999, 1000, 12000, 12001 })
        foreach (int x in new[] { 935, 936, 1010, 1024, 1038, 1112, 1113 })
        foreach (int y in new[] { 767, 768, 950, 1120, 1121 })
        {
            Reset();
            for (int i = 0; i < 7; i++)
            {
                float u = x / 2048f, v = y / 1152f;
                int keys = i == 0 ? 1 : 2;
                Add(native ? new WorkSample(.2f, .8f, still, keys, 0, true, u, v, i != 2)
                    : new WorkSample(u, v, still, keys, 0, true, freshInput: i != 2));
            }
        }

        // Vary measured walking limits, scale, neighbouring obstructions and
        // proposed crossings. Every burst uses one stable input source.
        var random = new Random(37032);
        for (int i = 0; i < 512; i++)
        {
            Reset();
            int w = random.Next(900, 3841), h = random.Next(720, 2161);
            int c = random.Next(60, w - 60);
            var body = new StageLayout(w, h, c, 60, w - 61, h - 350, h - 40,
                random.Next(35, 140), random.Next(60, 400));
            float x = (c + random.Next(-180, 181)) / (float)w, y = (h - 170f) / h;
            int travel = random.Next(-300, 301);
            Add(new WorkSample(x, y, 0, 0, 0, false), body, travel: travel);
            var input = new WorkSample(Math.Clamp(x, 0, 1), y, 501, 2, 0, true, c / (float)w, y);
            Add(input, body, ready: false);
            Add(input, body, direction: Math.Sign(travel), settled: false);
            Add(input, body);
        }
        return rows.ToArray();
    }

    internal static object Run(IEnumerable<Assembly> plugins)
    {
        var profile = new Profile(4, [new("check.workspace", "feed", 1),
            new("workspace.priority37", "policy", 1)], []);
        using var graph = RuntimeGraph.Compile(profile, plugins.Append(typeof(WorkFeed).Assembly).Distinct().ToArray());
        var policy = new R37Workspace();
        var states = new Dictionary<string, int>();
        int left = 0, right = 0, reserved = 0, fallback = 0, clear = 0, changes = 0;
        bool offered = false, native = false;
        for (int index = 0; index < Cases.Length; index++)
        {
            var (request, changedSource) = Cases[index];
            graph.Step();
            var actual = (WorkResult)graph.LastPublications().Single(row => row.Port == "policy.result").Value;
            var (key, s, b, allowed, ready, direction, proposed, settled, accepted) = request;
            var sample = new R32Workspace.Sample(s.X, s.Y, s.StillMs, s.Keys, s.Moves, s.Flow,
                s.CaretX, s.CaretY, s.FreshInput);
            var body = new R32Workspace.Layout
            {
                Width = b.Width, Height = b.Height, Center = b.Center, MinCenter = b.MinCenter,
                MaxCenter = b.MaxCenter, Top = b.Top, Bottom = b.Bottom, HalfWidth = b.HalfWidth,
                PixelsPerMetre = b.PixelsPerMetre
            };
            if (sample.Valid != s.Valid || sample.HasCaret != s.HasCaret || sample.Typing != s.Typing ||
                sample.Busy != s.Busy || sample.MutePointer != s.MutePointer || body.Valid != b.Valid)
                throw new InvalidOperationException($"Workspace input classification changed on frame {index}.");
            if (accepted)
            {
                if (!offered) throw new InvalidOperationException($"No prior request on frame {index}.");
                policy.Accepted(native);
            }
            bool reserve = policy.Reserve(key.Now, key.Epoch, sample, body, allowed);
            var decision = policy.Evaluate(key.Now, key.Epoch, sample, body, allowed, ready, direction, proposed, settled);
            native = sample.HasCaret;
            offered = decision.RequestPixels != 0;
            var expected = new WorkResult(key, reserve, policy.Fallback, R32Workspace.InWorkingZone(body, sample),
                allowed && ActivityExecution51.ClearForWork(body, sample, policy.State),
                Enum.Parse<ExitState>(policy.State.ToString()), policy.Attempts, decision.Brake, decision.Clearing,
                decision.RequestPixels);
            if (changedSource)
            {
                if (!offered || actual.RequestPixels != 0)
                    throw new InvalidOperationException($"Expected mixed-source request suppression on frame {index}.");
                changes++;
                expected = expected with { RequestPixels = 0 };
            }
            if (actual != expected)
                throw new InvalidOperationException($"Workspace frame {index}: expected {expected}, received {actual}.");
            var state = actual.State.ToString();
            states[state] = states.GetValueOrDefault(state) + 1;
            if (actual.RequestPixels < 0) left++;
            if (actual.RequestPixels > 0) right++;
            if (actual.Reserved) reserved++;
            if (actual.Fallback) fallback++;
            if (actual.ClearForWork) clear++;
        }
        if (states.Count != Enum.GetValues<ExitState>().Length || changes != 2 ||
            left == 0 || right == 0 || reserved == 0 || fallback == 0 || clear == 0)
            throw new InvalidOperationException("Incomplete workspace comparison coverage.");
        return new
        {
            Source = "generated 4 Hz, fixed resident and epoch, measured-layout boundary",
            Frames = Cases.Length, ExactMatches = Cases.Length - changes, MixedSourceSuppressed = changes,
            UnexpectedDifferences = 0, States = states, Left = left, Right = right,
            Reserved = reserved, Fallback = fallback, ClearForWork = clear
        };
    }
}
