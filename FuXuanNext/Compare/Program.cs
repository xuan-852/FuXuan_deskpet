using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using FuXuanPet.Soul;
using Next.Contracts;
using Next.Runtime;

namespace Next.Compare;

internal static class Program
{
    internal static readonly JsonSerializerOptions Format = new() { IncludeFields = true };

    internal static string CapturePath()
    {
        var path = Path.GetFullPath(Environment.GetCommandLineArgs()[2]);
        if (!path.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path) != "r47-activity.jsonl" ||
            !File.Exists(Path.Combine(Path.GetDirectoryName(path)!, ".test_mode")))
            throw new ArgumentException("Only an isolated test-mode r47-activity capture may be compared.");
        var marker = Path.Combine(Path.GetDirectoryName(path)!, ".test_mode");
        for (var dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new ArgumentException("Capture path must not use a directory link.");
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
            File.GetAttributes(marker).HasFlag(FileAttributes.ReparsePoint))
            throw new ArgumentException("Capture and test marker must be regular files.");
        return path;
    }

    private static JsonElement Fields<T>(T value) => JsonSerializer.SerializeToElement(value, Format);

    private sealed class Differences
    {
        public int Frames { get; private set; }
        public int? First { get; private set; }
        public Dictionary<string, int> Fields { get; } = new();
        public double MaxAbsolute { get; private set; }

        public void Add(int index, string group, JsonElement left, JsonElement right, double tolerance)
        {
            foreach (var item in left.EnumerateObject())
            {
                var other = right.GetProperty(item.Name);
                if (item.Value.ValueKind == JsonValueKind.Number)
                {
                    bool floating = item.Name is not ("Target" or "Ticket");
                    if (!floating && item.Value.GetInt64() == other.GetInt64()) continue;
                    if (floating)
                    {
                        double delta = Math.Abs(item.Value.GetDouble() - other.GetDouble());
                        MaxAbsolute = Math.Max(MaxAbsolute, delta);
                        if (delta <= tolerance) continue;
                    }
                }
                else if (item.Value.GetRawText() == other.GetRawText()) continue;
                if (First == null) First = index;
                if (_last != index) { Frames++; _last = index; }
                var key = group + "." + item.Name;
                Fields[key] = Fields.GetValueOrDefault(key) + 1;
            }
        }
        private int _last = -1;
    }

    private static int Main(string[] args)
    {
        if (args.Length is < 1 or > 3 || args.Length == 3 && args[2] != "--with-body")
            throw new ArgumentException("Expected a profile and optional isolated capture [--with-body].");
        bool capture = args.Length >= 2;
        Profile installed = Profile.Parse(File.ReadAllText(args[0]));
        var assembly = installed.Components
            .Where(n => n.Name == "planner" || n.Type.StartsWith("ability.", StringComparison.Ordinal))
            .Append(new NodeSpec(capture ? "check.capture" : "check.generated", "input", 1))
            .ToArray();
        var libraries = Catalog.Names.Select(n => Assembly.Load(n)).Append(typeof(Program).Assembly).ToArray();
        using var graph = RuntimeGraph.Compile(new Profile(4, assembly, []), libraries);
        var queries = graph.Inspect().Order.Single(n => n.Spec.Name == "planner").Queries.Select(q => q.Key).ToArray();
        using var recorded = capture ? File.OpenText(CapturePath()) : null;
        long resident = 0;
        Activity47? baseline = null;
        var compare = new Differences();
        var original = new Differences();
        var starts = new Dictionary<string, int>();
        var choices = new Dictionary<string, int>();
        int count = 0, resumes = 0, ends = 0;
        while (true)
        {
            string? line = recorded?.ReadLine();
            if (capture ? line == null : count == Generated.Residents * Generated.Steps) break;
            graph.Step();
            var publications = graph.LastPublications();
            var (sample, prior) = (ActivityFrame)publications.Single(p => p.Port == "input.frame").Value;
            var actual = (ActivityDecision)publications.Single(p => p.Port == "planner.decision").Value;
            if (baseline == null || sample.Resident != resident)
            {
                baseline = Oracle.Baseline.Create(sample.Seed);
                resident = sample.Resident;
            }
            var expected = baseline.Step(Fields(sample.Input).Deserialize<Activity47Input>(Format),
                Fields(prior.Receipt).Deserialize<Activity47Receipt>(Format));
            var choice = Fields(actual.Choice);
            var state = Fields(actual.State);
            var end = Fields(actual.End);
            compare.Add(count, "choice", Fields(expected), choice, 0);
            compare.Add(count, "state", Fields(baseline.State), state, 0);
            compare.Add(count, "end", Fields(baseline.LastEnd), end, 0);
            if (line != null)
            {
                using var archive = JsonDocument.Parse(line);
                var row = archive.RootElement;
                if (!row.GetProperty("candidates").EnumerateArray().Select(k => k.GetString()).SequenceEqual(queries))
                    throw new InvalidDataException("Unexpected candidate list.");
                original.Add(count, "choice", choice, row.GetProperty("choice"), 0.00002);
                original.Add(count, "state", state, row.GetProperty("state"), 0.00002);
                original.Add(count, "end", end, row.GetProperty("end"), 0.00002);
            }
            count++;
            string key = actual.Choice.Active ? actual.Choice.Id! : "(none)";
            choices[key] = choices.GetValueOrDefault(key) + 1;
            if (actual.Choice.Started) starts[key] = starts.GetValueOrDefault(key) + 1;
            if (actual.Choice.Resumed) resumes++;
            if (actual.End.Ticket > 0) ends++;
        }

        if (count == 0) throw new InvalidDataException("Empty replay.");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            Source = capture ? "isolated capture" : "generated",
            Workspace = capture ? null : WorkParity.Run(libraries),
            Stage = capture ? null : SenseParity.Run(libraries),
            Body = args.Length == 3 ? BodyReplay.Run(libraries, Path.GetDirectoryName(Path.GetFullPath(args[0]))!, CapturePath()) : null,
            Frames = count, Queries = queries, Choices = choices, Starts = starts, Resumes = resumes, Ends = ends,
            R51SourceDiff = compare, ArchiveDiff = capture ? original : null
        }));
        return compare.Frames != 0 ? 1 : original.Frames != 0 ? 2 : 0;
    }
}
