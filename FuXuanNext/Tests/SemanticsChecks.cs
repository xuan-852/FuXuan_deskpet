using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;

namespace Next.Tests;

internal static class SemanticsChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(Action<string, Action> test, Assembly[] plugins, string profiles)
    {
        var profile = Profile.Parse(File.ReadAllText(Path.Combine(profiles, "desktop.yaml")));
        var libraries = plugins.Append(typeof(SemanticsChecks).Assembly).ToArray();
        var source = profile.Components.Single(n => n.Type == "scene.desktop");
        var sensor = profile.Components.Single(n => n.Type == "sensor.stage49");

        void Reject(string from, string to)
        {
            var bad = profile with { Connections = [new LinkSpec(from, to)] };
            try { using var graph = RuntimeGraph.Compile(bad, libraries); }
            catch (ArgumentException ex) when (ex.Message.Contains("Type mismatch") &&
                ex.Message.Contains(nameof(MeasuredBody)) && ex.Message.Contains(nameof(BodyFacts)) &&
                ex.Message.Contains(from) && ex.Message.Contains(to)) { return; }
            throw new InvalidOperationException($"Assembly allowed {from} -> {to}.");
        }

        foreach (string type in new[] { "world.local49", "attention.local51", "projection.activity51" })
            test($"Raw body cannot explicitly bypass validation at {type}", () =>
            {
                var consumer = profile.Components.Single(n => n.Type == type);
                Reject(source.Name + ".body", consumer.Name + ".body");
            });

        test("A measurement cannot be wired back as raw evidence", () =>
            Reject(sensor.Name + ".measured", sensor.Name + ".body"));

        RuntimeGraph Play(string name)
        {
            var nodes = profile.Components.Select(n => n == source
                ? n with { Type = "checks.desktop", Name = name } : n).ToArray();
            return RuntimeGraph.Compile(profile with { Components = nodes }, libraries);
        }

        foreach (string name in new[] { "off_grid", "denied", "wrong_time", "not_finite", "wrong_seed" })
            test($"Measured body withdraws all authority on {name}", () =>
            {
                using var graph = Play(name);
                graph.Step();
                var first = graph.LastPublications().Select(p => p.Value).OfType<MeasuredBody>().Single();
                Require(first.Facts.Free && first.Facts.Valid && first.Facts.Room, "Missing live measurement.");
                graph.Step();
                var rows = graph.LastPublications().Select(p => p.Value).ToArray();
                var raw = rows.OfType<BodyFacts>().Single();
                var measured = rows.OfType<MeasuredBody>().Single();
                var input = rows.OfType<ActivitySample>().Single().Input;
                Require(raw.Free && raw.Valid && measured.Key == rows.OfType<StageSense>().Single().Key &&
                    measured.Key.Resident == first.Key.Resident && measured.Key.Seed == first.Key.Seed &&
                    !measured.Facts.Valid && !measured.Facts.Free && !measured.Facts.CanYield &&
                    !measured.Facts.Room && !measured.Facts.Layout.Valid && input.Revoked &&
                    !input.Allowed && !input.CanMove && !input.CanObserve, "Raw capabilities leaked.");
            });

        test("Resident change does not carry a target or an earlier control lease", () =>
        {
            using var graph = Play("resident");
            graph.Step();
            var before = graph.LastPublications().Select(p => p.Value).OfType<ActivitySample>().Single();
            graph.Step();
            var rows = graph.LastPublications().Select(p => p.Value).ToArray();
            var after = rows.OfType<ActivitySample>().Single();
            var body = rows.OfType<MeasuredBody>().Single();
            Require(body.Key.Resident == after.Resident && after.Resident != before.Resident &&
                body.Facts.Free && after.Input.Allowed && before.Input.Target > 0 && after.Input.Target > 0 &&
                after.Input.Target != before.Input.Target, "Resident scope mismatch.");
        });

        test("Manual control remains manual after measurement", () =>
        {
            using var graph = Play("manual");
            graph.Step();
            var rows = graph.LastPublications().Select(p => p.Value).ToArray();
            var body = rows.OfType<MeasuredBody>().Single();
            var input = rows.OfType<ActivitySample>().Single().Input;
            Require(body.Facts.Valid && !body.Facts.Free && !input.Revoked && !input.Allowed &&
                !input.CanObserve && !input.CanMove && !input.HandsFree, "Authority was promoted.");
        });

        var layout = new StageLayout(1280, 720, 640, 90, 1190, 410, 710, 64, 180);
        test("Pointer and window grids agree only after normalization", () =>
        {
            var point = new PointerCell(63, 35).Center();
            var box = new WindowBox(126, 70, 128, 72);
            Require(point == box.Center(128, 72) && layout.ToPixels(point) == new PixelPoint(1270, 710),
                "Cell centres were interpreted as pixels.");
            Require(layout.ToMetres(new Pixels(90)) == new Metres(.5f) &&
                layout.ToPixels(new Metres(.5f)) == new Pixels(90), "Physical distance conversion changed.");
            Require(!new PointerCell(64, 0).Valid && !new PointerCell(0, -1).Valid &&
                !new StagePoint(float.NaN, .5f).Valid && !new StagePoint(.5f, 1.01f).Valid &&
                !new WorkSample(.2f, .3f, 0, 3, 0, true, 45, 48).HasCaret,
                "Out-of-stage measurement was accepted.");
            try { layout.ToPixels(new StagePoint(1270, 710)); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Pixel coordinates were interpreted as fractions.");
        });

        test("Unsafe geometry and overflow cannot reach a measured movement", () =>
        {
            var b = new BodyFacts { Key = new ObservationKey(1, 1, 1, 0), Layout = layout,
                Valid = true, OnGround = true, Free = true, Room = true };
            Require(MeasuredBody.TryMeasure(b, out var measured) && measured.Facts.Room, "Valid body denied.");
            b.Layout.Center = 1280;
            Require(!MeasuredBody.TryMeasure(b, out _), "Off-stage centre admitted.");
            b.Layout = layout;
            b.ProposedPixels = int.MaxValue;
            Require(!MeasuredBody.TryMeasure(b, out _), "Overflowing step admitted.");
            b.ProposedPixels = 0;
            b.Layout.PixelsPerMetre = float.PositiveInfinity;
            Require(!MeasuredBody.TryMeasure(b, out _), "Infinite scale admitted.");
            b.Layout.PixelsPerMetre = float.Epsilon;
            Require(!MeasuredBody.TryMeasure(b, out _), "Non-finite conversion admitted.");
        });
    }
}
