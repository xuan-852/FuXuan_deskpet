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
    private string _characterId;
    private int _characterEpoch;

    internal string CharacterId => _characterId;
    internal int CharacterEpoch => _characterEpoch;

    internal BridgeMemorySync(OpenClawBridge.Phase2Connection connection, JObject baseline,
        Func<JObject> capture, Action<JObject> apply,
        string characterId = CharacterPackLoader.DefaultPackId, int characterEpoch = 0)
    {
        _connection = connection;
        _baseline = baseline;
        _capture = capture;
        _apply = apply;
        _characterId = string.IsNullOrWhiteSpace(characterId) ? CharacterPackLoader.DefaultPackId : characterId;
        _characterEpoch = characterEpoch;
    }

    internal void MarkChanged() => _written = true;

    internal void UpdateCharacterContext(string characterId, int characterEpoch, JObject baseline)
    {
        _characterId = string.IsNullOrWhiteSpace(characterId) ? CharacterPackLoader.DefaultPackId : characterId;
        _characterEpoch = characterEpoch;
        _baseline = baseline != null ? (JObject)baseline.DeepClone() : new JObject();
        _written = false;
    }

    internal static bool IsResponseForContext(string expectedCharacterId, int expectedEpoch, JObject response)
    {
        if (response == null) return false;
        string respCharId = response.Value<string>("characterId");
        if (!string.IsNullOrEmpty(respCharId) &&
            !string.Equals(respCharId, expectedCharacterId, StringComparison.OrdinalIgnoreCase))
            return false;

        int? respEpoch = response.Value<int?>("characterEpoch");
        if (respEpoch.HasValue && respEpoch.Value != expectedEpoch)
            return false;

        return true;
    }

    internal static JObject BuildPutPayload(string characterId, int characterEpoch, string revision, JObject data)
    {
        return new JObject
        {
            ["characterId"] = characterId,
            ["characterEpoch"] = characterEpoch,
            ["revision"] = revision,
            ["data"] = data,
        };
    }

    internal IEnumerator Run()
    {
        while (true)
        {
            string reqCharacterId = _characterId;
            int reqEpoch = _characterEpoch;
            JObject remote = null;
            string revision = null;
            yield return _connection.Request("GET", "/v1/runtime/memory", null, (status, value) =>
            {
                if (status != 200) return;
                if (_characterEpoch != reqEpoch ||
                    !string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
                    return;
                if (!IsResponseForContext(reqCharacterId, reqEpoch, value))
                    return;
                remote = value?["data"] as JObject;
                revision = value?.Value<string>("revision");
            });

            if (remote != null && revision != null &&
                _characterEpoch == reqEpoch &&
                string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
            {
                JObject sent = _capture();
                JObject merged = _written ? Merge(_baseline, sent, remote) : remote;
                if (!JToken.DeepEquals(remote, merged))
                {
                    string request = BuildPutPayload(reqCharacterId, reqEpoch, revision, merged).ToString(Formatting.None);
                    JObject saved = null;
                    yield return _connection.Request("PUT", "/v1/runtime/memory", request,
                        (status, value) =>
                        {
                            if (status != 200) return;
                            if (_characterEpoch != reqEpoch ||
                                !string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
                                return;
                            if (!IsResponseForContext(reqCharacterId, reqEpoch, value))
                                return;
                            saved = value?["data"] as JObject;
                        });
                    if (saved != null &&
                        _characterEpoch == reqEpoch &&
                        string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyKeepingInFlightChanges(sent, saved);
                    }
                }
                else ApplyKeepingInFlightChanges(sent, remote);
            }

            yield return new WaitForSecondsRealtime(1f);
        }
    }

    internal bool TryApplyRemoteSnapshot(string requestCharacterId, int requestEpoch, JObject value)
    {
        if (_characterEpoch != requestEpoch ||
            !string.Equals(_characterId, requestCharacterId, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!IsResponseForContext(requestCharacterId, requestEpoch, value))
            return false;
        JObject remote = value?["data"] as JObject;
        if (remote == null) return false;
        JObject sent = _capture();
        ApplyKeepingInFlightChanges(sent, remote);
        return true;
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
            if (!(entry is JObject item)) return null;
            string id = item.Value<string>("id");
            if (string.IsNullOrEmpty(id) || byId.ContainsKey(id)) return null;
            byId.Add(id, item);
        }
        return byId;
    }
}
