using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using FuXuanPet.Core.Perception;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

// The desktop process still owns the immediate gaze, pose and physics response.
// This component transfers only versioned intent and the latest consented snapshot.
public sealed class BridgeRuntime : MonoBehaviour
{
    private const float OnlineTimeout = 2f;
    private const float PollInterval = .18f;
    private OpenClawBridge.Phase2Connection _connection;
    private ChatManager _chat;
    private readonly Queue<string> _controls = new Queue<string>();
    private readonly string _workerId = Guid.NewGuid().ToString("N");
    private string _instanceId;
    private long _epoch = -1;
    private string _turnId, _lastSentReply, _pendingSnapshot;
    private DateTime _lastSnapshotStamp;
    private bool _reportedPrivacy, _grab;
    private float _onlineUntil;
    private bool _startedTurn;
    public static BridgeRuntime Instance { get; private set; }
    internal bool Online => Time.realtimeSinceStartup < _onlineUntil;
    internal string ActiveTurn => _turnId;
    internal long Epoch => _epoch;
    internal OpenClawBridge.Phase2Connection Connection => _connection;
    internal void SendApprovalDecision(string id, bool allow)
    {
        string body = new JObject { ["allow"] = allow }.ToString(Formatting.None);
        StartCoroutine(_connection.Request("POST", "/v1/approvals/" + id, body,
            (code, response) => { if (code == 200 && response?["approval"] is JObject approval)
                ToolConfirmManager.ApplyBridgeDecision(approval); }));
    }

    internal void RegisterApproval(string tool, string description, Action<string> callback)
    {
        string body = new JObject { ["turnId"] = _turnId, ["epoch"] = _epoch, ["tool"] = tool,
            ["description"] = description }.ToString(Formatting.None);
        StartCoroutine(_connection.Request("POST", "/v1/runtime/approval", body,
            (code, response) => callback(code == 201 ? response?["approval"]?.Value<string>("id") : null)));
    }

    internal static void Attach(ChatManager chat)
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (Instance != null || !OpenClawBridge.TryGetPhase2Connection(out var connection)) return;
        var runtime = chat.gameObject.AddComponent<BridgeRuntime>();
        Instance = runtime;
        runtime._chat = chat;
        runtime._connection = connection;
        runtime.StartCoroutine(runtime.Sync());
#endif
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    internal void Control(string reason)
    {
        if (reason == "privacy_revoked")
        {
            _pendingSnapshot = null;
            _reportedPrivacy = true;
        }
        if (reason != "grab_released") InterruptTurn();
        if (reason != "grab_released" && reason != "recall")
            FindObjectOfType<Model3DRenderer>()?.ApplyBridgeInterruption(reason);
        _controls.Enqueue(reason);
    }

    internal void ObserveGrab(bool grab)
    {
        if (_grab == grab) return;
        _grab = grab;
        Control(grab ? "grab" : "grab_released");
    }

    internal void Offer(WorldStateSnapshot snapshot, bool authorized)
    {
        if (!authorized || snapshot == null || snapshot.TimestampUtc <= _lastSnapshotStamp) return;
        _lastSnapshotStamp = snapshot.TimestampUtc;
        if (snapshot.PrivacyProtected)
        {
            if (!_reportedPrivacy) Control("privacy_revoked");
            return;
        }
        _reportedPrivacy = false;
        _pendingSnapshot = snapshot.WithoutFocusSummary().Serialize();
    }

    private void InterruptTurn()
    {
        if (_turnId != null) ForgetTurn();
        if (_chat.IsWaiting) _chat.CancelCurrentRequest();
    }

    private void ForgetTurn()
    {
        _turnId = null;
        _lastSentReply = null;
        _startedTurn = false;
    }

    private bool ApplyControl(JObject value)
    {
        string instance = value.Value<string>("instanceId");
        JObject control = value["control"] as JObject;
        if (string.IsNullOrEmpty(instance) || control?.Value<long?>("epoch") == null) return false;
        long epoch = control.Value<long>("epoch");
        // Reject stale heartbeats before they can revert the active character.
        if (_instanceId == instance && epoch < _epoch) return false;

        string bridgeCharId = value.Value<string>("activeCharacterId");
        int bridgeCharEpoch = value.Value<int?>("characterEpoch") ?? 0;
        bool charSwitched = false;
        if (!string.IsNullOrWhiteSpace(bridgeCharId))
        {
            var loader = CharacterPackLoader.Shared;
            bool charMismatch = !string.Equals(loader.ActivePackId, bridgeCharId, StringComparison.OrdinalIgnoreCase);
            bool epochAhead = bridgeCharEpoch > loader.CharacterEpoch;
            if (charMismatch || epochAhead)
            {
                InterruptTurn();
                ToolConfirmManager.CancelPending();
                loader.SyncFromBridge(bridgeCharId, bridgeCharEpoch);
                // ChatManager handles the loader event once, including same-role epoch changes.
                FindObjectOfType<Model3DRenderer>()?.ApplyCharacterAdaptation(loader.ActiveEntry, loader.CharacterEpoch);
                charSwitched = true;
            }
        }

        if (_instanceId == instance && epoch <= _epoch && !charSwitched) return epoch == _epoch;

        long previous = _epoch;
        _epoch = epoch;
        _instanceId = instance;
        if (previous < 0) return true;
        InterruptTurn();

        string reason = control.Value<string>("reason");
        if (reason == "character_switch" || (control.Value<string>("origin") != "unity" || reason == "user_message"))
        {
            var renderer = FindObjectOfType<Model3DRenderer>();
            if (reason != "character_switch" || !charSwitched)
                renderer?.ApplyBridgeInterruption(reason);
        }
        return true;
    }

    internal void SubmitUserMessage(string text, Action onUpdate)
    {
        if (!Online)
        {
            _chat.SendMessage(text, onUpdate);
            return;
        }
        StartCoroutine(Submit(text, onUpdate));
    }

    private IEnumerator Submit(string text, Action onUpdate)
    {
        var body = new JObject { ["origin"] = "unity", ["text"] = text };
        yield return _connection.Request("POST", "/v1/session", body.ToString(Formatting.None), (status, value) =>
        {
            if (status >= 200 && status < 300) return;
            // A transport failure can mean the server accepted the message before
            // its response was lost. Retrying locally would execute the turn twice.
            _chat.ReportBridgeSendFailure(status == 409 ? "符玄正忙，请松手后再发。" :
                "发送未确认，请检查本地桥接。");
            onUpdate?.Invoke();
        });
    }

    private IEnumerator Sync()
    {
        while (enabled)
        {
            if (_controls.Count > 0)
            {
                var body = new JObject { ["reason"] = _controls.Peek(), ["origin"] = "unity" };
                int status = 0;
                yield return _connection.Request("POST", "/v1/control", body.ToString(Formatting.None),
                    (code, value) => { status = code; if (code == 200) ApplyControl(value); });
                if (status != 0) _controls.Dequeue();
                // While the service is offline, only the privacy and grab state are
                // worth retrying. A queued recall must not cancel a later fresh turn.
                else if (_controls.Peek() != "privacy_revoked") _controls.Dequeue();
                if (_controls.Count > 0)
                {
                    yield return new WaitForSecondsRealtime(PollInterval);
                    continue;
                }
            }

            string snapshot = _pendingSnapshot;
            if (snapshot != null)
            {
                _pendingSnapshot = null;
                yield return _connection.Request("PUT", "/v1/world-state", snapshot,
                    (code, value) => { if (code == 200) ApplyControl(value); });
            }

            string heartbeat = new JObject { ["grabActive"] = _grab, ["workerId"] = _workerId }.ToString(Formatting.None);
            JObject state = null;
            yield return _connection.Request("POST", "/v1/runtime", heartbeat,
                (code, value) => { if (code == 200) state = value; });
            if (state != null)
            {
                if (state["taskWorld"] is JObject taskWorldJson)
                {
                    var renderer = FindObjectOfType<Model3DRenderer>();
                    if (renderer != null)
                        renderer.ApplyTaskWorldSignal(FuXuanPet.Core.Continuum.TaskWorldSignal.FromJson(taskWorldJson));
                }
            }
            if (state != null && ApplyControl(state))
            {
                _onlineUntil = Time.realtimeSinceStartup + OnlineTimeout;
                JObject turn = state["turn"] as JObject;
                string id = turn?.Value<string>("id");
                if (id != _turnId)
                {
                    InterruptTurn();
                    _turnId = id;
                    if (id != null)
                    {
                        _chat.SendMessage(turn.Value<string>("text"), null);
                        _startedTurn = _chat.IsWaiting;
                    }
                }

                // Read the same epoch and decision the OpenClaw/Unity gate used.
                if (state["approvals"] is JArray approvals)
                    foreach (JObject approval in approvals) ToolConfirmManager.ApplyBridgeDecision(approval);

                if (_turnId != null)
                {
                    string reply = _chat.LastReply ?? "";
                    if (reply.Length > 24000) reply = reply.Substring(0, 24000);
                    bool finished = !_chat.IsWaiting;
                    if (finished || reply != _lastSentReply)
                    {
                        var replyBody = new JObject
                        {
                            ["id"] = _turnId, ["epoch"] = _epoch, ["reply"] = reply, ["workerId"] = _workerId,
                            ["sensitive"] = _chat.ActiveReplyContainsPrivateData,
                            ["status"] = !finished ? "running" : _startedTurn && reply.Length > 0 ? "completed" : "error"
                        };
                        yield return _connection.Request("POST", "/v1/runtime/reply", replyBody.ToString(Formatting.None),
                            (code, value) =>
                            {
                                if (code == 200) { _lastSentReply = reply; if (finished) ForgetTurn(); }
                                if (code == 409) InterruptTurn();
                            });
                    }
                }
            }
            else if (!Online && _turnId != null) InterruptTurn();

            yield return new WaitForSecondsRealtime(PollInterval);
        }
    }
}
