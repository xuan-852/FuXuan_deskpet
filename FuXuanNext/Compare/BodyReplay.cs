using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Next.Contracts;
using Next.Runtime;

namespace Next.Compare;

// Only the six pre-decision measurements below cross into the graph.
// Identity, permissions and geometry are fixed scaffolding for this comparison.
[Export(BodyTrace.ExportName)]
public sealed class BodyTrace : Component
{
    internal const string ExportName = "check.body";
    private readonly Output<DesktopFacts> _desktop;
    private readonly Output<BodyFacts> _body;
    private StreamReader? _reader;
    private int _width, _tick, _now, _stable, _walking, _yaw, _left, _right;
    private double _last = -1;

    public BodyTrace()
    {
        _desktop = Out<DesktopFacts>("desktop", "/source/desktop");
        _body = Out<BodyFacts>("body", "/source/body");
    }

    internal static string TracePath(string capturePath)
    {
        var path = Path.Combine(Path.GetDirectoryName(capturePath)!, "trace.csv");
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected a regular trace.csv beside the isolated capture.");
        return path;
    }

    public override void Start()
    {
        _reader = File.OpenText(TracePath(Program.CapturePath()));
        // CeilingRecord emits comma-separated scalars and restricted tags without quoting.
        var header = (_reader.ReadLine() ?? throw new InvalidDataException("Empty trace.csv.")).Split(',');
        _width = header.Length;
        int Column(string name)
        {
            int index = Array.IndexOf(header, name);
            if (index < 0 || index != Array.LastIndexOf(header, name))
                throw new InvalidDataException($"Missing or duplicate trace column {name}.");
            return index;
        }
        _tick = Column("tick");
        _now = Column("now");
        _stable = Column("stable");
        _walking = Column("walking");
        _yaw = Column("yaw");
        _left = Column("lastLeft");
        _right = Column("lastRight");
    }

    public override void Stop() => _reader?.Dispose();

    public override void Tick(long tick)
    {
        var cells = (_reader!.ReadLine() ?? throw new EndOfStreamException("Short trace.csv.")).Split(',');
        var culture = CultureInfo.InvariantCulture;
        if (cells.Length != _width ||
            !long.TryParse(cells[_tick], NumberStyles.None, culture, out long sequence) || sequence != tick + 1 ||
            !double.TryParse(cells[_now], NumberStyles.Float, culture, out double now) ||
            !double.IsFinite(now) || now < 0 || now <= _last)
            throw new InvalidDataException($"Invalid trace sequence, width or clock at tick {tick}.");
        _last = now;

        bool Bit(int column) => cells[column] switch
        {
            "1" => true,
            "0" => false,
            _ => throw new InvalidDataException($"Invalid trace flag at tick {tick}.")
        };
        float Measure(int column) =>
            float.TryParse(cells[column], NumberStyles.Float, culture, out float value) && float.IsFinite(value)
                ? value : throw new InvalidDataException($"Invalid trace measurement at tick {tick}.");

        var key = new ObservationKey(1, 1, 1, now);
        _desktop.Write(new DesktopFacts { Key = key, Granted = true, Column = 32, Row = 18 });
        _body.Write(new BodyFacts
        {
            Key = key,
            Valid = true, OnGround = true, Free = true,
            Layout = new StageLayout(1280, 720, 640, 100, 1180, 420, 710, 64, 180),
            Stable = Bit(_stable), Walking = Bit(_walking),
            Yaw = Measure(_yaw), LeftProgress = Measure(_left), RightProgress = Measure(_right)
        });
    }
}

internal static class BodyReplay
{
    internal static object Run(Assembly[] libraries, string profileDirectory, string capturePath)
    {
        if (!string.Equals(capturePath, Program.CapturePath(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Trace and reference must belong to the same capture.");
        var installed = Profile.Parse(File.ReadAllText(Path.Combine(profileDirectory, "desktop.yaml")));
        var scene = installed.Components.Single(n => n.Type == "scene.desktop");
        var nodes = installed.Components.Select(n => n == scene ? n with { Type = BodyTrace.ExportName } : n);
        using var graph = RuntimeGraph.Compile(installed with { Components = nodes.ToArray() }, libraries);
        var port = graph.Inspect().Order.SelectMany(n => n.Outputs
            .Where(o => o.Channel == "/local/activity")
            .Select(o => $"{n.Spec.Name}.{o.Name}")).Single();

        const double clockTolerance = 1e-9;
        double maxClockError = 0;
        int frames = 0, walking = 0, stable = 0, blocked = 0;
        int facingOnly = 0, armOnly = 0, both = 0;
        foreach (var line in File.ReadLines(capturePath))
        {
            graph.Step();
            var publication = graph.LastPublications().Single(p => p.Port == port);
            if (publication.Stamp != frames || publication.Value is not ActivitySample sample)
                throw new InvalidDataException($"Missing fresh activity observation at tick {frames}.");
            var actual = sample.Input;

            // The reference is decoded only after the graph has published this sample.
            using var archive = JsonDocument.Parse(line);
            var row = archive.RootElement;
            if (row.GetProperty("seq").GetInt64() != frames + 1L)
                throw new InvalidDataException($"Invalid activity sequence at tick {frames}.");
            var expected = row.GetProperty("input");
            double delta = Math.Abs(actual.Now - expected.GetProperty("Now").GetDouble());
            if (!double.IsFinite(delta) || delta > clockTolerance ||
                actual.Stable != expected.GetProperty("Stable").GetBoolean() ||
                actual.Walking != expected.GetProperty("Walking").GetBoolean() ||
                actual.Load != expected.GetProperty("Load").GetSingle() ||
                actual.PostureBlocked != expected.GetProperty("PostureBlocked").GetBoolean())
                throw new InvalidDataException($"Body observation mismatch at tick {frames}.");
            maxClockError = Math.Max(maxClockError, delta);
            if (actual.Stable) stable++;
            if (actual.Walking) walking++;
            if (actual.PostureBlocked)
            {
                blocked++;
                var b = graph.LastPublications().Select(p => p.Value).OfType<BodyFacts>().First();
                bool facing = Math.Abs(MathF.Sin(Math.Clamp(b.Yaw, -90, 90) * (MathF.PI / 180f))) >= .62f;
                if (facing && actual.Load > .43f) both++;
                else if (facing) facingOnly++;
                else armOnly++;
            }
            frames++;
        }
        if (frames == 0 || File.ReadLines(BodyTrace.TracePath(capturePath)).LongCount() != frames + 1L)
            throw new InvalidDataException("Empty replay or unequal trace and activity lengths.");
        return new
        {
            Source = "isolated trace.csv body subset", Frames = frames,
            Fields = new[] { "Now", "Stable", "Walking", "Load", "PostureBlocked" },
            MaxClockErrorSeconds = maxClockError, Stable = stable, Walking = walking,
            PostureBlocked = blocked, FacingOnly = facingOnly, ArmOnly = armOnly, Both = both, Mismatches = 0
        };
    }
}
