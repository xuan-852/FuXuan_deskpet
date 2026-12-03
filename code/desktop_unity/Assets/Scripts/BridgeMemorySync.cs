using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

// Bridge owns the file in connected mode. Compare the native view against its last
// baseline so a browser deletion never returns in a concurrent native write.
internal sealed class BridgeMemorySync
{
    private readonly OpenClawBridge.Phase2Connection _connection;
    private readonly Func<JObject> _capture;
    private readonly Action<JObject> _apply;
    private JObject _baseline;
    private bool _written;

    internal BridgeMemorySync(OpenClawBridge.Phase2Connection connection, JObject baseline,
        Func<JObject> capture, Action<JObject> apply)
    {
        _connection = connection;
        _baseline = baseline;
        _capture = capture;
        _apply = apply;
    }

    internal void MarkChanged() => _written = true;

    internal IEnumerator Run()
    {
        while (true)
        {
            JObject remote = null;
            string revision = null;
            yield return _connection.Request("GET", "/v1/runtime/memory", null, (status, value) =>
            {
                if (status != 200) return;
                remote = value?["data"] as JObject;
                revision = value?.Value<string>("revision");
            });

            if (remote != null && revision != null)
            {
                JObject sent = _capture();
                JObject merged = _written ? Merge(_baseline, sent, remote) : remote;
                if (!JToken.DeepEquals(remote, merged))
                {
                    string request = new JObject { ["revision"] = revision, ["data"] = merged }.ToString(Formatting.None);
                    JObject saved = null;
                    yield return _connection.Request("PUT", "/v1/runtime/memory", request,
                        (status, value) => { if (status == 200) saved = value?["data"] as JObject; });
                    if (saved != null) ApplyKeepingInFlightChanges(sent, saved);
                }
                else ApplyKeepingInFlightChanges(sent, remote);
            }

            yield return new WaitForSecondsRealtime(1f);
        }
    }

    private void ApplyKeepingInFlightChanges(JObject before, JObject accepted)
    {
        JObject current = _capture();
        if (!JToken.DeepEquals(before, current))
        {
            _baseline = accepted;
            _apply(Merge(before, current, accepted));
            _written = true;
            return;
        }
        if (!JToken.DeepEquals(current, accepted)) _apply(accepted);
        _baseline = _capture();
        _written = false;
    }

    internal static JObject Merge(JObject baseline, JObject local, JObject remote)
    {
        var result = (JObject)remote.DeepClone();
        foreach (JProperty attribute in local.Properties())
        {
            string key = attribute.Name;
            if (JToken.DeepEquals(attribute.Value, baseline[key])) continue;
            if (JToken.DeepEquals(remote[key], baseline[key]))
            {
                result[key] = attribute.Value.DeepClone();
            }
            else if (key == "entries" && attribute.Value is JArray localEntries && remote[key] is JArray remoteEntries)
            {
                result[key] = MergeEntries(baseline[key] as JArray, localEntries, remoteEntries);
            }
        }
        return result;
    }

    private static JArray MergeEntries(JArray baseline, JArray local, JArray remote)
    {
        Dictionary<string, JToken> old = Index(baseline ?? new JArray());
        Dictionary<string, JToken> changed = Index(local);
        Dictionary<string, JToken> trusted = Index(remote);
        if (old == null || changed == null || trusted == null) return (JArray)remote.DeepClone();
        var result = new JArray();
        foreach (var pair in trusted)
        {
            bool unchanged = old.TryGetValue(pair.Key, out JToken previous) && JToken.DeepEquals(previous, pair.Value);
            if (!unchanged) result.Add(pair.Value.DeepClone());
            else if (changed.TryGetValue(pair.Key, out JToken updated)) result.Add(updated.DeepClone());
        }
        foreach (var pair in changed)
            if (!old.ContainsKey(pair.Key) && !trusted.ContainsKey(pair.Key))
                result.Add(pair.Value.DeepClone());
        return result;
    }

    private static Dictionary<string, JToken> Index(JArray entries)
    {
        var byId = new Dictionary<string, JToken>();
        foreach (JToken entry in entries)
        {
            if (!(entry is JObject item) || string.IsNullOrEmpty(item.Value<string>("id")) ||
                !byId.TryAdd(item.Value<string>("id"), item)) return null;
        }
        return byId;
    }
}
