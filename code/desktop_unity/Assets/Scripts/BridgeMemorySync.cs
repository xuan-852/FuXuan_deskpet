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
    private readonly HashSet<string> _forgottenStars = new HashSet<string>();
    private string _characterId;
    private int _characterEpoch;
    private string _firstMeetingName;
    private Func<bool> _arrivalAllowed;
    private float _arrivalDeadline;
    private const float ArrivalLifetime = 3f;

    internal string CharacterId => _characterId;
    internal int CharacterEpoch => _characterEpoch;
    internal bool ArrivalMeetingReady => _arrivalAllowed != null &&
        Time.realtimeSinceStartup < _arrivalDeadline && _arrivalAllowed();
    internal string FirstMeetingName => _arrivalAllowed == null || ArrivalMeetingReady ? _firstMeetingName : null;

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

    // Explicit review uses the existing GET cadence. There is no writable local view
    // and no caller-supplied snapshot can serve as confirmation.
    internal static BridgeMemorySync ForArrival(OpenClawBridge.Phase2Connection connection,
        string role, int epoch, Func<bool> allowed)
    {
        if (allowed == null || !allowed()) return null;
        return new BridgeMemorySync(connection, null, null, null, role, epoch) { _arrivalAllowed = allowed };
    }

    private void ClearAddress()
    {
        _firstMeetingName = null;
        _arrivalDeadline = 0;
    }

    internal void MarkChanged()
    {
        if (_arrivalAllowed == null) _written = true;
    }

    internal void ForgetStars(IEnumerable<string> ids)
    {
        if (_arrivalAllowed != null) return;
        foreach (string id in ids)
            if (Guid.TryParseExact(id, "N", out _)) _forgottenStars.Add(id);
        _written = true;
    }

    internal void UpdateCharacterContext(string characterId, int characterEpoch, JObject baseline)
    {
        ClearAddress();
        _characterId = string.IsNullOrWhiteSpace(characterId) ? CharacterPackLoader.DefaultPackId : characterId;
        _characterEpoch = characterEpoch;
        _baseline = baseline != null ? (JObject)baseline.DeepClone() : new JObject();
        _written = false;
        _forgottenStars.Clear();
    }

    internal static bool IsResponseForContext(string expectedCharacterId, int expectedEpoch, JObject response)
    {
        if (response == null) return false;
        if (response["characterId"] != null && response["characterId"].Type != JTokenType.String) return false;
        string respCharId = response.Value<string>("characterId");
        if (!string.IsNullOrEmpty(respCharId) &&
            !string.Equals(respCharId, expectedCharacterId, StringComparison.OrdinalIgnoreCase))
            return false;

        var respEpoch = response["characterEpoch"];
        if (respEpoch != null && (respEpoch.Type != JTokenType.Integer ||
            !JToken.DeepEquals(respEpoch, new JValue(expectedEpoch))))
            return false;

        return true;
    }

    // The bridge owns firstMeeting. It must not become a normal Unity memory field:
    // an old local snapshot must neither restore it nor trigger a re-apply every poll.
    private JObject ReadMemory(int status, JObject response, bool copy = false, float deadline = 0)
    {
        ClearAddress();
        if (status != 200 || !IsResponseForContext(_characterId, _characterEpoch, response)) return null;
        if (!(response["data"] is JObject data)) return null;
        if (data["firstMeeting"] == null) return data;
        if (response.Value<string>("characterId") == _characterId &&
            response["characterEpoch"] != null && response["revision"]?.Type == JTokenType.String &&
            !string.IsNullOrWhiteSpace((string)response["revision"]) &&
            data["entries"] is JArray && data["coreFacts"] is JArray &&
            data["firstMeeting"] is JObject meeting && meeting["completed"]?.Type == JTokenType.Boolean &&
            (bool)meeting["completed"] && meeting["name"]?.Type == JTokenType.String)
        {
            string name = (string)meeting["name"];
            if (name.Length <= 40 && !name.Any(c =>
                char.IsControl(c) || c == '<' || c == '>' || c == '\u2028' || c == '\u2029' ||
                (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069')))
            {
                if (_arrivalAllowed != null)
                {
                    if (!ValidMeetingLink(meeting, (JArray)data["entries"]) ||
                        !_arrivalAllowed() || Time.realtimeSinceStartup >= deadline) return null;
                    _arrivalDeadline = deadline;
                }
                if (!string.IsNullOrWhiteSpace(name)) _firstMeetingName = name.Trim();
            }
        }
        if (_arrivalAllowed != null) return null;
        // HTTP callbacks own their response. A snapshot supplied by another caller can be reused.
        var local = copy ? (JObject)data.DeepClone() : data;
        local.Remove("firstMeeting");
        return local;
    }

    // A real authenticated read for a one-shot display. Never apply the snapshot,
    // create a local mirror or transfer a previous confirmation to a new epoch.
    internal static string ConfirmedMeetingName(JObject reply, string role, int epoch)
    {
        if (reply == null || string.IsNullOrEmpty(role) || epoch <= 0) return null;
        var check = new BridgeMemorySync(null, null, null, null, role, epoch);
        var data = check.ReadMemory(200, reply, copy: true);
        if (data == null || check.FirstMeetingName == null ||
            !(reply["data"]?["firstMeeting"] is JObject meeting) ||
            !check.ValidMeetingLink(meeting, (JArray)data["entries"])) return null;
        return check.FirstMeetingName;
    }

    private bool ValidMeetingLink(JObject meeting, JArray entries)
    {
        // Skipping, leaving only a name and withdrawing a drawing all have an empty link.
        if (meeting["eventId"]?.Type != JTokenType.String) return false;
        string id = (string)meeting["eventId"];
        if (id == "") return true;
        if (!Guid.TryParseExact(id, "N", out _)) return false;
        var matches = entries.OfType<JObject>().Where(row => JToken.DeepEquals(row["id"], meeting["eventId"]))
            .Take(2).ToArray();
        return matches.Length == 1 && matches[0]["star"] is JObject star &&
            JToken.DeepEquals(star["kind"], new JValue("first-star-v1")) &&
            star["receipt"]?.Type == JTokenType.String && ((string)star["receipt"]).Length == 64 &&
            PetMemory.TryReadStarPayload(star, _characterId, id, (string)star["receipt"], out _);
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

    // Explicit user-confirmed event only. The regular sync loop owns local snapshots:
    // do not replace pending ordinary edits with a potentially late creation response.
    internal IEnumerator CreateStar(string role, int epoch, JArray ink, Action<int, string, string> completed)
    {
        if (_arrivalAllowed != null) { completed?.Invoke(403, null, null); yield break; }
        bool Current() => _characterId == role && _characterEpoch == epoch;
        if (!Current()) yield break;
        string revision = null;
        int status = 0;
        yield return _connection.Request("GET", "/v1/runtime/memory", null, (code, response) =>
        {
            status = code;
            if (code == 200 && IsResponseForContext(role, epoch, response))
                revision = response.Value<string>("revision");
        });
        if (!Current()) yield break;
        if (string.IsNullOrEmpty(revision))
        {
            completed?.Invoke(status == 200 ? 409 : status, null, null);
            yield break;
        }
        var body = new JObject { ["characterId"] = role, ["characterEpoch"] = epoch,
            ["revision"] = revision, ["starInk"] = ink };
        yield return _connection.Request("PUT", "/v1/runtime/memory", body.ToString(Formatting.None),
            (code, response) =>
            {
                if (!Current()) return;
                if (code != 200 || !IsResponseForContext(role, epoch, response))
                {
                    completed?.Invoke(code == 200 ? 409 : code, null, null);
                    return;
                }
                var created = response["created"];
                completed?.Invoke(created == null ? 0 : 200, (string)created?["id"], (string)created?["receipt"]);
            });
    }

    internal IEnumerator Run()
    {
        while (true)
        {
            if (_arrivalAllowed != null && !_arrivalAllowed()) { ClearAddress(); yield break; }
            float deadline = _arrivalAllowed == null ? 0 : Time.realtimeSinceStartup + ArrivalLifetime;
            string reqCharacterId = _characterId;
            int reqEpoch = _characterEpoch;
            JObject remote = null;
            string revision = null;
            yield return _connection.Request("GET", "/v1/runtime/memory", null, (status, value) =>
            {
                if (_characterEpoch != reqEpoch ||
                    !string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
                    return;
                remote = ReadMemory(status, value, deadline: deadline);
                if (remote != null && value["revision"]?.Type == JTokenType.String)
                    revision = (string)value["revision"];
            });

            if (_arrivalAllowed == null && remote != null && revision != null &&
                _characterEpoch == reqEpoch &&
                string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
            {
                JObject sent = _capture();
                JObject merged = _written ? Merge(_baseline, sent, remote) : remote;
                if (_forgottenStars.Count != 0 || !JToken.DeepEquals(remote, merged))
                {
                    var payload = BuildPutPayload(reqCharacterId, reqEpoch, revision, merged);
                    var forgetting = _forgottenStars.ToArray();
                    if (forgetting.Length > 0) payload["forgetStars"] = new JArray(forgetting);
                    string request = payload.ToString(Formatting.None);
                    JObject saved = null;
                    yield return _connection.Request("PUT", "/v1/runtime/memory", request,
                        (status, value) =>
                        {
                            if (_characterEpoch != reqEpoch ||
                                !string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
                                return;
                            saved = ReadMemory(status, value);
                        });
                    if (saved != null &&
                        _characterEpoch == reqEpoch &&
                        string.Equals(_characterId, reqCharacterId, StringComparison.OrdinalIgnoreCase))
                    {
                        _forgottenStars.ExceptWith(forgetting);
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
        if (_arrivalAllowed != null) return false;
        if (_characterEpoch != requestEpoch ||
            !string.Equals(_characterId, requestCharacterId, StringComparison.OrdinalIgnoreCase))
            return false;
        JObject remote = ReadMemory(200, value, copy: true);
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
        // Compare remote rows with the exact accepted wire rows. JsonUtility adds
        // defaults to sparse entries, which otherwise resemble concurrent edits
        // and silently survive an explicit local removal.
        if (accepted["entries"] is JArray rows) _baseline["entries"] = rows.DeepClone();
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
            if (key == "entries" && result[key] is JArray output && remote[key] is JArray source)
            {
                // Preserve local order and removals. Only an unambiguous surviving ID
                // may inherit fields that Unity could not represent.
                var byId = UniqueRows(source);
                foreach (var pair in UniqueRows(output))
                    if (byId.TryGetValue(pair.Key, out var row))
                        PreserveWireFields(pair.Value, row);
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

    private static Dictionary<string, JObject> UniqueRows(JArray entries) =>
        entries.OfType<JObject>().Where(row => row["id"]?.Type == JTokenType.String &&
            !string.IsNullOrEmpty((string)row["id"]))
            .GroupBy(row => (string)row["id"]).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());

    private static void PreserveWireFields(JObject output, JObject source)
    {
        // Never consult a prior snapshot here. The current authority owns nested
        // metadata and the star payload. A missing row must stay missing.
        foreach (var property in source.Properties())
            if (output.Property(property.Name) == null || property.Name == "star")
                output[property.Name] = property.Value.DeepClone();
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
