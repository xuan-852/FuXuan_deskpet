using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using Next.Runtime;

namespace Next.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            if (args.Length == 0 || args[0] == "--help")
            {
                Console.WriteLine("Next.Cli PROFILE.yaml [--ticks N] [--trace] [--paced] [--inspect]");
                return args.Length == 0 ? 2 : 0;
            }
            bool trace = false, paced = false, inspect = false;
            int ticks = 24;
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--trace": trace = true; break;
                    case "--paced": paced = true; break;
                    case "--inspect": inspect = true; break;
                    case "--ticks" when i + 1 < args.Length && int.TryParse(args[i + 1], out ticks) && ticks > 0:
                        i++;
                        break;
                    default: throw new ArgumentException($"Invalid argument or tick count: {args[i]}");
                }
            }
            var traceOptions = new JsonSerializerOptions { IncludeFields = true };
            var profile = Profile.Parse(File.ReadAllText(args[0], new UTF8Encoding(false, true)));
            var libraries = Catalog.Names.Select(name => Assembly.Load(name)).ToArray();
            using var graph = RuntimeGraph.Compile(profile, libraries);
            if (!inspect)
            {
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < ticks; i++)
                {
                    if (paced)
                    {
                        // Demonstration pacing only. Preserve every logical step on a slow host.
                        var delay = TimeSpan.FromSeconds((double)i / graph.TickHz) - timer.Elapsed;
                        if (delay > TimeSpan.Zero) Thread.Sleep(delay);
                    }
                    graph.Step();
                    if (trace) Console.WriteLine(JsonSerializer.Serialize(new { Tick = i, Publications = graph.LastPublications() }, traceOptions));
                }
                graph.Dispose();
            }
            Console.WriteLine(JsonSerializer.Serialize(graph.Inspect()));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
