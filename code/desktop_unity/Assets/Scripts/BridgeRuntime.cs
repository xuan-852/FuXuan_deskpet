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
public class BridgeRuntime : MonoBehaviour
{
    private const float OnlineTimeout = 2f;
    protected virtual float PollSeconds => .18f;
    private float PollInterval
    {
        get
        {
            float delay = PollSeconds;
            return float.IsNaN(delay) ? .18f : Mathf.Clamp(delay, .12f, .3f);
        }
    }
    private OpenClawBridge.Phase2Connection _connection;
    private ChatManager _chat;
    private readonly Queue<string> _controls = new Queue<string>();
    private readonly string _workerId = Guid.NewGuid().ToString("N");
    private string _instanceId;
    private long _epoch = -1;
    // Invalidates local callbacks immediately, even before the bridge replies to Control().
    private long _controlRevision;
    internal long ControlRevision => _controlRevision;
    private string _turnId, _lastSentReply, _pendingSnapshot;
    private DateTime _lastSnapshotStamp;
    private bool _reportedPrivacy, _grab;
    private float _onlineUntil;
    private bool _startedTurn;
    private bool _receiptSupported;
    private ReminderManager.Reminder _savedReminder;
    private string _savedApproval;
    private float _savedUntil;

    internal void OfferSavedReminder(string approvalId, ReminderManager.Reminder saved)
    {
        if (!_receiptSupported || _turnId == null || !Online || string.IsNullOrEmpty(approvalId) ||
            saved == null || saved.done || ReminderManager.HasAction(saved)) return;
        _savedApproval = approvalId;
        _savedReminder = saved;
        _savedUntil = Time.realtimeSinceStartup + 4f;
    }

    private string CurrentSavedApproval()
    {
        if (_savedReminder == null) return null;
        if (_receiptSupported && Online && Time.realtimeSinceStartup < _savedUntil && !_savedReminder.done &&
            ReminderManager.Instance != null && ReminderManager.Instance.GetPendingReminders().Contains(_savedReminder))
            return _savedApproval;
        _savedReminder = null;
        return null;
    }

    public static BridgeRuntime Instance { get; private set; }
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    // This only observes the private arrival run. No endpoint, grant or model
    // output is allowed to initiate a standalone memory read.
    private bool WatchingStar => DailyMotion.ArrivalReview && ChatManager.IsTestMode &&
        Environment.GetEnvironmentVariable("FX_STAR_NAME") == "1";
    internal bool OfferStar(LocalRoleplayPromptBuilder.MeetingTurn meeting, string address, string question) =>
        WatchingStar && Online && _turnId != null && _chat.IsWaiting &&
        _chat.ConversationActor?.OfferStar(_turnId, meeting, address, question) == true;
#endif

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

    private void ClearSavedReminder()
    {
        if (_savedReminder == null) return;
        _savedReminder = null;
        var renderer = _chat.ConversationActor;
        if (renderer != null && renderer.CurrentTaskWorldState == "recorded")
            renderer.ApplyTaskWorldSignal(FuXuanPet.Core.Continuum.TaskWorldSignal.Idle);
    }

    internal void RegisterApproval(string tool, string description, Action<string> callback)
    {
        ClearSavedReminder();
        string body = new JObject { ["turnId"] = _turnId, ["epoch"] = _epoch, ["tool"] = tool,
            ["description"] = description }.ToString(Formatting.None);
        StartCoroutine(_connection.Request("POST", "/v1/runtime/approval", body,
            (code, response) => callback(code == 201 ? response?["approval"]?.Value<string>("id") : null)));
    }

    internal static void Attach(ChatManager chat, Type implementation)
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (Instance != null)
        {
            if (Instance._chat != chat || Instance.GetType() != implementation)
                throw new InvalidOperationException("Bridge already attached to another owner or implementation");
            return;
        }
        if (!OpenClawBridge.TryGetPhase2Connection(out var connection))
        {
            FxRuntime.Report("bridge-transport", "unavailable");
            return;
        }
        var runtime = FxUnity.Install<BridgeRuntime>(chat.gameObject, implementation, false);
        Instance = runtime;
        runtime._chat = chat;
        runtime._connection = connection;
        runtime.StartCoroutine(runtime.Sync());
        FxRuntime.Report("bridge-transport", "installed");
#endif
    }

    protected void OnDestroy()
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
        if (reason != "grab_released")
        {
            _controlRevision++;
            InterruptTurn();
        }
        if (reason != "grab_released" && reason != "recall")
            _chat.ConversationActor?.ApplyBridgeInterruption(reason);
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
        ClearSavedReminder();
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
                _chat.ConversationActor?.ApplyCharacterAdaptation(loader.ActiveEntry, loader.CharacterEpoch);
                charSwitched = true;
            }
        }

        if (_instanceId == instance && epoch <= _epoch && !charSwitched) return epoch == _epoch;

        long previous = _epoch;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        bool nextControl = _instanceId == instance && epoch == previous + 1;
#endif
        _controlRevision++;
        _epoch = epoch;
        _instanceId = instance;
        if (previous < 0) return true;
        InterruptTurn();

        string reason = control.Value<string>("reason");
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (WatchingStar) _chat.ConversationActor?.StarControl(nextControl && !charSwitched &&
            reason == "user_message" && control.Value<string>("origin") == "webview");
#endif
        if (reason == "character_switch" || (control.Value<string>("origin") != "unity" || reason == "user_message"))
        {
            var renderer = _chat.ConversationActor;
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

            var pulse = new JObject { ["grabActive"] = _grab, ["workerId"] = _workerId };
            string saved = CurrentSavedApproval();
            if (saved != null) pulse["savedReminderApproval"] = saved;
            string heartbeat = pulse.ToString(Formatting.None);
            JObject state = null;
            yield return _connection.Request("POST", "/v1/runtime", heartbeat,
                (code, value) => { if (code == 200) state = value; });
            if (state == null)
            {
                _receiptSupported = false;
                FxRuntime.Report("bridge", "offline");
                ClearSavedReminder();
            }
            if (state != null && ApplyControl(state))
            {
                _receiptSupported = state.Value<bool?>("supportsSavedReminder") == true;
                FxRuntime.Report("bridge", _receiptSupported ? "synced" : "synced-no-reminder-receipt");
                if (state["taskWorld"] is JObject taskWorldJson)
                {
                    var signal = FuXuanPet.Core.Continuum.TaskWorldSignal.FromJson(taskWorldJson);
                    // A delete, stop or character switch may have arrived during this heartbeat.
                    if (signal.state == "recorded" && (saved == null || signal.approvalId != saved ||
                        signal.origin != "native" || !signal.success || signal.failed || signal.stale ||
                        signal.taskId != null || CurrentSavedApproval() != saved))
                        signal = FuXuanPet.Core.Continuum.TaskWorldSignal.Idle;
                    var renderer = _chat.ConversationActor;
                    if (renderer != null) renderer.ApplyTaskWorldSignal(signal);
                }

                _onlineUntil = Time.realtimeSinceStartup + OnlineTimeout;
                JObject turn = state["turn"] as JObject;
                string id = turn?.Value<string>("id");
                if (id != _turnId)
                {
                    InterruptTurn();
                    _turnId = id;
                    if (id != null)
                    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
                        if (WatchingStar) _chat.ConversationActor?.StarTurn(id,
                            turn.Value<string>("origin") == "webview" && turn.Value<long?>("epoch") == _epoch
                                ? turn.Value<string>("text") : null, turn.Value<long?>("createdAt") ?? 0);
#endif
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
                                if (code == 200)
                                {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
                                    if (WatchingStar && finished && _startedTurn && _turnId == id && _chat.History.Count > 0)
                                        _chat.ConversationActor?.StarAccepted(id,
                                            _chat.History[_chat.History.Count - 1], reply);
#endif
                                    _lastSentReply = reply;
                                    if (finished) ForgetTurn();
                                }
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

/// <summary>Ownership at dispatch time. Only the original character and controller can consume a late result.</summary>
internal readonly struct CompanionOwnership
{
    private readonly string _character;
    private readonly int _characterEpoch;
    private readonly BridgeRuntime _bridge;
    private readonly long _revision;

    private CompanionOwnership(CharacterPackLoader loader, BridgeRuntime bridge)
    {
        _character = loader.ActivePackId;
        _characterEpoch = loader.CharacterEpoch;
        _bridge = bridge;
        _revision = bridge != null ? bridge.ControlRevision : 0;
    }

    internal static CompanionOwnership Capture() =>
        new CompanionOwnership(CharacterPackLoader.Shared, BridgeRuntime.Instance);

    internal bool Current
    {
        get
        {
            var loader = CharacterPackLoader.Shared;
            var runtime = BridgeRuntime.Instance;
            return loader.CharacterEpoch == _characterEpoch &&
                string.Equals(loader.ActivePackId, _character, StringComparison.OrdinalIgnoreCase) &&
                ReferenceEquals(_bridge, runtime) &&
                (ReferenceEquals(runtime, null) || runtime != null && runtime.ControlRevision == _revision);
        }
    }

    internal bool CanWrite(PetMemory memory) =>
        Current && memory != null && ReferenceEquals(PetMemory.Instance, memory) &&
        memory.IsWritebackCurrent(_character, _characterEpoch);
}
