#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace FuXuanPet.Core.M4
{
    // Per graph, sampled at the existing heartbeat. It never issues commands.
    // Count each port, so replacing a provider does not change the check.
    public sealed class StartupHealth50
    {
        public static readonly FxPort<StartupHealth50> Port = new FxPort<StartupHealth50>("health/startup");
        [FxExport("health.startup50")]
        public static FxUnit Install() => FxUnit.Provide("health.startup50", FxDomain.Startup,
            Port, _ => new StartupHealth50(), FxRuntime.Worker);

        internal static readonly string[] Paths = {
            "desktop/sense", "resident/observed", "world/observation", "body/measured",
            "intent/proposal", "plan/snapshot", "plan/life", "plan/workspace", "plan/locomotion",
            "plan/goal", "body/goal", "body/submitted", "body/dispatch", "body/presented"
        };

        Dictionary<string,long> previous;
        long samples;
        public string Missing { get; private set; } = "none";

        public string Check(Dictionary<string,long> values, bool presenting, bool blocked, bool failed)
        {
            ++samples;
            var last = previous;
            previous = values;
            Missing = "none";
            if (failed) return "degraded";
            if (blocked) return "waiting-control";
            if (!presenting) return "starting";
            foreach (string path in Paths)
            {
                if (!values.TryGetValue(path,out long n) || n <= 0 ||
                    (last != null && last.TryGetValue(path,out long before) && n <= before))
                {
                    Missing = path.Replace('/', '-');
                    return "stalled";
                }
            }
            if (values["body/goal"] != values["body/submitted"] ||
                values["body/submitted"] != values["body/dispatch"])
                return "unmatched-receipts";
            return last == null ? "starting" : "ready";
        }

        internal void Sample(JArray nodes, JObject signals)
        {
            string Status(string name) => (string)signals[name]?["status"];
            var values = new Dictionary<string,long>(StringComparer.Ordinal);
            bool failed = false;
            foreach (JToken node in nodes)
            {
                if ((bool)node["failed"]) failed = true;
                if (!(bool)node["ready"]) continue;
                foreach (JToken output in node["outputs"])
                    values[(string)output] = (long)node["runs"];
            }
            var state = Status("motor-state");
            bool presented = state == "presented" && Status("motor-capability") == "execute" &&
                ((Status("motor-owner") == "m17" && Status("motor") == "m17-presented") ||
                 (Status("motor-owner") == "provider" && Status("motor") == "provider-presented"));
            bool blocked = state == "suspended" || state == "waiting-control" || SystemTrayManager.LifeHidden;
            failed |= state == "resident-unavailable" || state == "fallback" ||
                Status("motor-startup") == "failed" || Status("motor") == "m4-fallback";
            string result = Check(values, presented, blocked, failed);
            signals["startup-health"] = new JObject { ["status"]=result, ["count"]=samples };
            signals["startup-missing"] = new JObject { ["status"]=Missing, ["count"]=samples };
        }
    }
}
#endif
