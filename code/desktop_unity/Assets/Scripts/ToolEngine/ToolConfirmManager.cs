using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// 工具确认管理器 — 危险工具（删文件/关机/锁屏等）执行前的用户确认协调器
///
/// 流程：
/// 1. ChatManager 执行危险工具前调用 Request()，弹确认气泡
/// 2. 用户点击桌宠 → AutoChat.HandleClick 检测 HasPending → Resolve(true)
///    用户按 ESC → DesktopPet 检测 HasPending → Resolve(false)
/// 3. Resolve 触发回调，ChatManager 的等待协程恢复
/// 4. 超时（默认 60s）→ 自动拒绝，防止协程永久挂起
/// </summary>
public static class ToolConfirmManager
{
    /// <summary>待确认的工具名（null 表示无待确认）</summary>
    public static string PendingTool { get; private set; } = null;

    /// <summary>待确认工具的原始参数 JSON</summary>
    public static string PendingArgs { get; private set; } = null;

    /// <summary>待确认操作的描述（显示给用户）</summary>
    public static string PendingDescription { get; private set; } = null;

    /// <summary>是否有待确认的操作</summary>
    public static bool HasPending => PendingTool != null;

    /// <summary>解析回调（传 true=允许，false=拒绝），Resolve 后自动清空</summary>
    public static event Action<bool> OnResolved;
    private static int _requestGeneration;
    private static bool _bridgeOwned;
    private static string _bridgeApprovalId;
    private static bool? _decisionDuringRegistration;

    /// <summary>发起一次确认请求（同一时刻只允许一个待确认）</summary>
    public static void Request(string toolName, string argsJson, string description, Action<bool> onResolved) =>
        RequestWithRegistration(toolName, argsJson, description, onResolved, null);

    private static void RequestWithRegistration(string toolName, string argsJson, string description,
        Action<bool> onResolved, Action<string> registered)
    {
        if (HasPending)
        {
            // 已有待确认操作 → 直接拒绝新请求（防覆盖）
            onResolved?.Invoke(false);
            return;
        }
        PendingTool = toolName;
        PendingArgs = argsJson;
        PendingDescription = description;
        if (onResolved != null)
            OnResolved += onResolved;
        var runtime = BridgeRuntime.Instance;
        if (runtime == null || runtime.ActiveTurn == null) return;
        _bridgeOwned = true;
        int generation = ++_requestGeneration;
        runtime.RegisterApproval(toolName, ToolRegistry.GetDangerDescription(toolName), id =>
        {
            if (generation != _requestGeneration || !HasPending) return;
            if (id == null) { Finish(false); return; }
            _bridgeApprovalId = id;
            registered?.Invoke(id);
            if (_decisionDuringRegistration.HasValue) Resolve(_decisionDuringRegistration.Value);
        });
    }

    /// <summary>Shared approval wait; presentation remains with the caller.</summary>
    public static IEnumerator WaitForDecision(string toolName, string argsJson, string description,
        Action<bool> onResolved, float timeoutSeconds = 60f) =>
        WaitForTurnDecision(toolName, argsJson, description, onResolved, null, timeoutSeconds);

    internal static IEnumerator WaitForTurnDecision(string toolName, string argsJson, string description,
        Action<bool> onResolved, Action<string> onBridgeApproved, float timeoutSeconds = 60f)
    {
        bool confirmed = false;
        bool resolved = false;
        // Empty names cannot represent a pending request in the existing protocol.
        if (string.IsNullOrEmpty(toolName))
        {
            onResolved?.Invoke(false);
            yield break;
        }
        // Keep the ID in this coroutine. A global "last approval" could bind another call.
        string approvalId = null;
        RequestWithRegistration(toolName, argsJson, description, ok => { confirmed = ok; resolved = true; },
            id => approvalId = id);
        try
        {
            float deadline = Time.time + timeoutSeconds;
            while (!resolved)
            {
                if (Time.time >= deadline)
                {
                    CancelPending();
                    break;
                }
                yield return null;
            }
        }
        finally
        {
            // A busy request resolves synchronously; a completed wait must never
            // clear a subsequent request. Only an unresolved owner is cancelled.
            if (!resolved) CancelPending();
        }
        if (confirmed && approvalId != null) onBridgeApproved?.Invoke(approvalId);
        onResolved?.Invoke(confirmed);
    }

    /// <summary>
    /// 解析当前待确认操作
    /// </summary>
    /// <param name="confirmed">true=用户允许，false=用户拒绝/超时</param>
    public static void Resolve(bool confirmed)
    {
        if (!HasPending) return;
        if (!_bridgeOwned) { Finish(confirmed); return; }
        if (_bridgeApprovalId == null) _decisionDuringRegistration = confirmed;
        else BridgeRuntime.Instance?.SendApprovalDecision(_bridgeApprovalId, confirmed);
    }

    internal static void ApplyBridgeDecision(JObject approval)
    {
        if (!_bridgeOwned || _bridgeApprovalId == null || approval.Value<string>("id") != _bridgeApprovalId) return;
        string status = approval.Value<string>("status");
        if (status != "pending") Finish(status == "allowed");
    }

    internal static void CancelPending()
    {
        if (_bridgeApprovalId != null) BridgeRuntime.Instance?.SendApprovalDecision(_bridgeApprovalId, false);
        Finish(false);
    }

    private static void Finish(bool confirmed)
    {
        if (!HasPending) return;
        if (!_bridgeOwned && !ChatManager.IsTestMode && ToolRegistry.IsDangerous(PendingTool))
        {
            try
            {
                Directory.CreateDirectory(DataPathConfig.DataRoot);
                var row = new JObject { ["at"] = DateTime.UtcNow.ToString("O"),
                    ["id"] = Guid.NewGuid().ToString("N"), ["tool"] = PendingTool,
                    ["outcome"] = confirmed ? "allowed" : "denied", ["origin"] = "unity-offline" };
                File.AppendAllText(Path.Combine(DataPathConfig.DataRoot, "phase2-approval-audit.jsonl"),
                    row.ToString(Newtonsoft.Json.Formatting.None) + "\n");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                confirmed = false;
                Debug.LogWarning("[ToolConfirmManager] 审计未写入，审批已拒绝。");
            }
        }
        ++_requestGeneration;
        _bridgeOwned = false;
        _bridgeApprovalId = null;
        _decisionDuringRegistration = null;
        PendingTool = null;
        PendingArgs = null;
        PendingDescription = null;

        // 广播一次后清空，避免重复触发
        var handler = OnResolved;
        OnResolved = null;
        handler?.Invoke(confirmed);
    }
}
