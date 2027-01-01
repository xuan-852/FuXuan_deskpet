using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
#endif

// Only implementations registered by compiled code can be selected. A profile
// contains IDs, no DLL paths, services, credentials, permission flags or commands.
public sealed class FxCatalog
{
    readonly Dictionary<string,Func<FxUnit>> units = new Dictionary<string,Func<FxUnit>>(StringComparer.Ordinal);

    public void Register(FxUnit unit) => Register(unit.Id,() => unit);
    public void Register(string id,Func<FxUnit> create)
    {
        if (units.ContainsKey(id)) throw new InvalidOperationException("Duplicate component ID " + id);
        units.Add(id,create ?? throw new ArgumentNullException(nameof(create)));
    }

    FxUnit Create(string id)
    {
        if (!units.TryGetValue(id,out var factory)) throw new InvalidDataException("Component not in this build: " + id);
        var unit = factory();
        if (unit == null || unit.Id != id) throw new InvalidOperationException("Factory ID mismatch: " + id);
        return unit;
    }

    public FxGraph Compile(string text) => Compile(FxProfile.Parse(text));

    internal FxGraph Compile(JObject obj)
    {
        var list = (JArray)obj["components"];
        var selected = new List<FxUnit>();
        foreach (var token in list)
        {
            if (token.Type != JTokenType.String || !Regex.IsMatch((string)token, @"\A[a-zA-Z0-9._-]{1,64}\z"))
                throw new InvalidDataException("Invalid component identifier");
            selected.Add(Create((string)token));
        }
#if UNITY_EDITOR || FX_DAILY
        // Archived R33 profiles predate explicit factories. The compatibility
        // bindings appear by name in the live graph. Schema 2 never fills gaps.
        if ((int)obj["schema"] == 1 && selected.Exists(u => u.Id == "sense.desktop"))
            foreach (string id in new[] { "sensor.m15", "continuity.r33", "hands.r33" })
                selected.Add(Create(id));
#endif
        return new FxGraph(selected,(int)obj["schema"]);
    }
}

public static partial class FxRuntime
{
    static GameObject owner;
    static FxGraph graph;
    static string profile;
    static float reportAt;
    static int fileFailures;
    static readonly Dictionary<string,string> results = new Dictionary<string,string>(StringComparer.Ordinal);
    static readonly Dictionary<string,long> counts = new Dictionary<string,long>(StringComparer.Ordinal);
    static readonly HashSet<string> pending = new HashSet<string>(StringComparer.Ordinal);
    static readonly object sync = new object();
    public static event Action<FxCatalog> RegisterComponents;
    public static FxGraph Current => graph;
    public static string Profile => profile;
    public static readonly FxPort<string> Pose = new FxPort<string>("body/presented");
    public static readonly FxPort<string> ServiceEvent = new FxPort<string>("services/event");

    public static string Resolve(string[] args, bool daily)
    {
        int index = Array.IndexOf(args, "-fx-profile");
        if (index < 0) return daily ? "daily" : "standard";
        if (index+1 >= args.Length || Array.LastIndexOf(args,"-fx-profile") != index ||
            !Regex.IsMatch(args[index+1], @"\A[a-z][a-z0-9_-]{0,47}\z"))
            throw new InvalidDataException("Invalid -fx-profile");
        return args[index+1];
    }

    public static FxGraph Compile(string json, bool daily, bool review = false)
    {
        var parsed = FxProfile.Parse(json);
        bool machine = (int)parsed["schema"] == 3;
        var catalog = new FxCatalog();
        FxExports.Register(catalog);
        ProductComposition.Register(catalog);
        FxPose.Register(catalog);
        FxAvatar.Register(catalog);
        catalog.Register(Presentation("body.commit"));
        if (machine)
            catalog.Register(FxUnit.Provide("services.results",FxDomain.ServiceResult,ServiceEvent,
                x => x.Read(ServiceFeed).Status,ServiceFeed));
        else
            catalog.Register(FxUnit.Provide("services.results",FxDomain.ServiceResult,ServiceEvent,x => x.Source<string>()));
#if UNITY_EDITOR || FX_DAILY
        RegisterDaily(catalog,machine);
#else
        if (daily) throw new InvalidOperationException("Daily components not compiled");
#endif
        RegisterComponents?.Invoke(catalog);
        var compiled = catalog.Compile(parsed);
        try
        {
            ValidateAssembly(compiled, machine, daily, review);
            return compiled;
        }
        catch
        {
            compiled.Dispose();
            throw;
        }
    }

    static void ValidateAssembly(FxGraph compiled,bool machine,bool daily,bool review)
    {
        ProductComposition.Validate(compiled,review);
        FxPose.Validate(compiled);
        FxAvatar.Validate(compiled);
        compiled.RequireDomain(Pose,FxDomain.Present);
        compiled.RequireBoundary(Pose);
        compiled.RequireDomain(ServiceEvent,FxDomain.ServiceResult);
        if (machine)
        {
            compiled.RequireDomain(ServiceFeed,FxDomain.ServiceResult);
            compiled.RequireBoundary(ServiceFeed);
            compiled.RequirePath(ServiceFeed,ServiceEvent);
        }
#if UNITY_EDITOR || FX_DAILY
        ValidateDaily(compiled,daily);
        FxBody51.Validate(compiled);
#endif
    }

    public static void Mount(GameObject host, FxDomain phase)
    {
        if (host == null) throw new ArgumentNullException(nameof(host));
        if (graph == null || owner != host)
        {
            bool review = ProductComposition.PalmOnly;
            string name = review ? "palm" : Resolve(Environment.GetCommandLineArgs(),R32Daily.Enabled);
            bool daily = R32Daily.Enabled && !review;
            var text = FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),name);
            var compiled = Compile(text,daily,review);
            graph?.Dispose();
            ResetServices();
            lock (sync) { results.Clear(); counts.Clear(); pending.Clear(); }
            graph = compiled;
            owner = host;
            profile = name;
            reportAt = 0;
            fileFailures = 0;
            Debug.Log("[Fx] profile=" + name + " order=" + string.Join(",",graph.Units.Select(x => x.Id)));
        }
        if (phase != FxDomain.Startup) graph.Run(FxDomain.Startup,host);
        graph.Run(phase,host);
#if UNITY_EDITOR || FX_DAILY
        if (phase == FxDomain.Startup && DailyGraph)
        {
            Report("workspace",Workspace ? "enabled" : "disabled");
            var motor = graph.Provider(Worker);
            Report("motor-provider",motor);
            Report("motor-request",UseWorker ? "execute" : "observe-only");
            if (motor == "motion.m17" || motor == "motion.flow51" || motor == "motion.m4")
                Report("motor", UseWorker ? "m17-requested" : "m4-requested");
            else Report("motor","provider-requested");
            Report("decision","pending");
            Report("observer",Shadow ? "requested" : "disabled");
        }
#endif
        if (phase == FxDomain.Services) Flush();
    }

    // Called from service continuations as well as Unity. Accept only bounded
    // status tokens. Neither prompts nor observed desktop data enter the report.
    public static void Report(string id,string status)
    {
        if (graph == null || !Token(id) || !Token(status)) return;
        lock (sync)
        {
            if (results.Count >= 96 && !results.ContainsKey(id)) return;
            results[id] = status;
            counts.TryGetValue(id,out var count);
            counts[id] = count+1;
            if (graph != null && graph.Schema == 3) EnqueueService(id,status);
            else pending.Add(id);
        }
    }

    static bool Token(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
        foreach (char ch in value)
            if (!(ch>='a' && ch<='z' || ch>='A' && ch<='Z' || ch>='0' && ch<='9' || ch=='-' || ch=='_' || ch=='.' || ch=='+'))
                return false;
        return true;
    }

    public static void Presented(string source)
    {
        if (graph == null) return;
        graph.Run(FxDomain.Present,source);
        Report("body",graph.Read(Pose));
    }

    public static void Heartbeat(GameObject host)
    {
        if (owner != host || graph == null) return;
        DrainServices();
        if (Time.realtimeSinceStartup < reportAt) return;
        Flush();
    }

    // Async results are sampled on the main thread. No Unity objects are
    // accessed from Report, and the executor never waits on model inference.
    static void Flush()
    {
        reportAt = Time.realtimeSinceStartup + 5;
        try
        {
            DrainServices();
            var signals = new JObject();
            string[] changed;
            lock (sync)
            {
                foreach (var pair in results)
                    signals[pair.Key] = new JObject { ["status"]=pair.Value, ["count"]=counts[pair.Key] };
                changed = pending.ToArray();
                pending.Clear();
            }
            foreach (var key in changed)
                graph.Run(FxDomain.ServiceResult,key);
            var nodes = new JArray();
            foreach (var unit in graph.Units)
                nodes.Add(new JObject {
                    ["component"]=unit.Id, ["domain"]=unit.Domain.ToString(),
                    ["implementation"]=unit.Implementation?.FullName, ["boundary"]=unit.Outputs.Any(unit.IsBoundary),
                    ["output"]=unit.Output.Name, ["type"]=unit.Output.Type.Name,
                    ["inputs"]=new JArray(unit.Inputs.Select(i => i.Name)),
                    ["optionalInputs"]=new JArray(unit.Inputs.Where(i => i.Optional).Select(i => i.Name)),
                    ["outputs"]=new JArray(unit.Outputs.Select(i => i.Name)),
                    ["readers"]=new JObject(unit.Outputs.Select(i => new JProperty(i.Name,graph.Reads(i)))),
                    ["applied"]=graph.Applied(unit.Id), ["runs"]=graph.Count(unit.Id), ["failed"]=graph.Failed(unit.Id), ["ready"]=graph.Ready(unit.Id)
                });
            var report = new JObject { ["profile"]=profile, ["utc"]=DateTime.UtcNow.ToString("O"),
                ["schema"]=graph.Schema, ["serviceDrops"]=serviceDrops,
                ["build"]=typeof(FxRuntime).Module.ModuleVersionId.ToString("N"),
                ["components"]=nodes, ["signals"]=signals };
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
            graph.DescribePhases(report);
#endif
            if (Application.isEditor) return;
#if FX_DAILY
            if (graph.HasPort(StartupHealth50.Port) && graph.Ready(graph.Provider(StartupHealth50.Port)))
                graph.Read(StartupHealth50.Port).Sample(nodes,signals);
#endif
            string path = Path.Combine(DataPathConfig.DataRoot,"runtime-assembly.json");
            File.WriteAllText(path+".tmp",report.ToString(Formatting.Indented),new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(path+".tmp",path,null);
            else File.Move(path+".tmp",path);
            fileFailures = 0;
        }
        catch (IOException)
        {
            // A Windows reader can temporarily deny delete sharing. Keep the
            // last valid snapshot intact. Never sleep or spin on the game thread.
            reportAt = Time.realtimeSinceStartup + (fileFailures < 3 ? 1 : 15);
            if (++fileFailures == 3) Debug.LogWarning("[Fx] assembly snapshot temporarily locked");
        }
        catch (Exception error)
        {
            reportAt = Time.realtimeSinceStartup + 60;
            Debug.LogWarning("[Fx] diagnostic unavailable: " + error.GetType().Name);
        }
    }

    public static void Release(GameObject host)
    {
        if (owner != host || graph == null) return;
        Flush();
        owner = null;
        var retiring = graph;
        graph = null;
        profile = null;
        ResetServices();
        retiring.Dispose();
        lock (sync) { results.Clear(); counts.Clear(); pending.Clear(); }
    }
}
