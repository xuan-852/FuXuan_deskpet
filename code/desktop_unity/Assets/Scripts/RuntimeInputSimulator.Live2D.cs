using System;
using System.Globalization;
using UnityEngine;

public static partial class RuntimeInputSimulator
{
    // Test-mode-only lease used to exercise the legacy/generated-motion conflict
    // without exposing a parameter-writing or production control surface.
    private static Live2DInputLease _testGeneratedMotionLease;

    private static bool TryHandleLifeSnapshots(string body)
    {
        if (body.Equals("life-timeline", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null)
            {
                Debug.LogWarning("[LifeTimeline] snapshot unavailable: Live2DRenderer missing");
                return true;
            }
            LifeTimelineEntry[] entries = renderer.LifeTimeline;
            Debug.Log("[LifeTimeline] snapshot count=" + entries.Length + " version=" + renderer.LifeStateSnapshot.Version);
            foreach (LifeTimelineEntry entry in entries)
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[LifeTimeline] seq={0} type={1} source={2} correlation={3} state={4} reason={5} hash={6} version={7}",
                    entry.Sequence, entry.EventType, entry.Source, entry.CorrelationId ?? "none",
                    entry.State, entry.Reason ?? "none", entry.SummaryHash, entry.LifeVersion));
            return true;
        }

        if (body.Equals("behavior-state", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            BehaviorCoordinatorSnapshot snapshot = renderer != null
                ? renderer.BehaviorCoordinator?.Snapshot
                : null;
            if (snapshot == null)
            {
                Debug.LogWarning("[BehaviorState] snapshot unavailable: BehaviorCoordinator missing");
                return true;
            }

            Debug.Log("[BehaviorState] snapshot count=" + snapshot.Executions.Count);
            foreach (BehaviorExecution execution in snapshot.Executions)
            {
                if (execution == null || execution.Intent == null || execution.Handle == null) continue;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[BehaviorState] intent={0} execution={1} correlation={2} status={3} request={4} requestExecution={5}",
                    execution.Intent.IntentId,
                    execution.Handle.ExecutionId,
                    execution.Intent.CorrelationId,
                    execution.Status,
                    execution.Handle.RequestId,
                    execution.Handle.Request == null ? "none" : execution.Handle.Request.BehaviorExecutionId ?? "none"));
            }
            return true;
        }

        if (body.Equals("life-state", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null)
            {
                Debug.LogWarning("[LifeState] snapshot unavailable: Live2DRenderer missing");
                return true;
            }
            LifeStateSnapshot snapshot = renderer.LifeStateSnapshot;
            BodyStateSnapshot bodySnapshot = renderer.BodyStateSnapshot;
            ExecutionMonitorSnapshot execution = renderer.ExecutionMonitorSnapshot;
            LifeSignalMetadata attention = snapshot.AttentionMetadata;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[LifeState] snapshot version={0} presence={1} activity={2} attentionTarget={3} attentionSource={4} attentionConfidence={5:0.###} attentionReason={6} action={7} current={8} events={9} bodyVersion={10} health={11} observations={12} faults={13} ready={14} progressing={15}",
                snapshot.Version, snapshot.Presence, snapshot.Activity,
                snapshot.AttentionTarget ?? "none",
                attention == null ? "none" : attention.Source,
                attention == null ? 0f : attention.Confidence,
                attention == null ? "none" : attention.Reason,
                snapshot.ActionStatus,
                snapshot.CurrentAction ?? "none", snapshot.RecentEventCount,
                bodySnapshot == null ? 0 : bodySnapshot.Version, execution.Health,
                execution.ObservationCount, execution.FaultCount, execution.RendererReady,
                execution.Progressing));
            return true;
        }

        return false;
    }

    private static bool TryHandleLive2DActions(string body)
    {
        if (body.Equals("idle-actions:off", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null) Debug.LogWarning("[TestInbox] idle-actions failed: 未找到 Live2DRenderer");
            else renderer.SetIdleActionSchedulingEnabled(false);
            return true;
        }

        if (body.StartsWith("idle-action:", StringComparison.OrdinalIgnoreCase))
        {
            string rawId = body.Substring("idle-action:".Length).Trim();
            if (!int.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int actionId) || actionId < 1 || actionId > 9)
            {
                Debug.LogWarning("[TestInbox] idle-action failed: id must be 1..9");
                return true;
            }
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null) Debug.LogWarning("[TestInbox] idle-action failed: 未找到 Live2DRenderer");
            else
            {
                renderer.ForceIdleAction(actionId);
                Debug.Log("[TestInbox] idle-action requested: " + actionId);
            }
            return true;
        }

        if (body.Equals("gesture:param94:cancel", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.CancelTestParam94Gesture())
                Debug.Log("[CandidateTest] cancel-command-accepted");
            else
                Debug.LogWarning("[CandidateTest] cancel-command-ignored");
            return true;
        }

        if (body.Equals("gesture:param94", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.StartTestParam94Gesture()) Debug.Log("[TestInbox] Param94 候选手势已开始");
            else Debug.LogWarning("[TestInbox] Param94 候选手势无法启动：渲染器缺失或已有动作占用");
            return true;
        }

        if (body.Equals("gesture:wave-matrix:cancel", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.CancelTestWaveMatrix())
                Debug.Log("[WaveMatrixTest] cancel-command-accepted");
            else
                Debug.LogWarning("[WaveMatrixTest] cancel-command-ignored");
            return true;
        }

        if (body.Equals("gesture:wave-matrix:cycle", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.StartTestWaveMatrixCycle())
                Debug.Log("[WaveMatrixTest] cycle-command-accepted");
            else
                Debug.LogWarning("[WaveMatrixTest] cycle-start-rejected");
            return true;
        }

        if (body.StartsWith("gesture:wave-matrix:", StringComparison.OrdinalIgnoreCase))
        {
            string preset = body.Substring("gesture:wave-matrix:".Length).Trim();
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.StartTestWaveMatrix(preset))
                Debug.Log("[WaveMatrixTest] started: " + preset);
            else
                Debug.LogWarning("[WaveMatrixTest] start-rejected: " + preset);
            return true;
        }

        if (body.Equals("gesture:wave-candidate:cancel", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.CancelTestWaveCandidate()) Debug.Log("[WaveCandidateTest] cancel-command-accepted");
            else Debug.LogWarning("[WaveCandidateTest] cancel-command-ignored");
            return true;
        }

        if (body.Equals("gesture:wave-candidate", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.StartTestWaveCandidate()) Debug.Log("[WaveCandidateTest] started");
            else Debug.LogWarning("[WaveCandidateTest] start-rejected");
            return true;
        }

        if (body.Equals("gesture:torso-z", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.StartTestTorsoZGesture()) Debug.Log("[TorsoCandidateTest] started");
            else Debug.LogWarning("[TorsoCandidateTest] start-rejected");
            return true;
        }

        if (body.Equals("gesture:torso-z:cancel", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.CancelTestTorsoZGesture()) Debug.Log("[TorsoCandidateTest] cancel-command-accepted");
            else Debug.LogWarning("[TorsoCandidateTest] cancel-command-ignored");
            return true;
        }

        if (body.Equals("stop-body-skill", StringComparison.OrdinalIgnoreCase))
        {
            string result = ToolRegistry.Execute("stop_action", "{}");
            Debug.Log("[TestInbox] stop-body-skill result: " + result);
            return true;
        }

        if (body.Equals("expire-body-skill", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            Debug.Log("[TestInbox] expire-body-skill result: "
                + (renderer != null && renderer.TestExpireCertifiedMotion()));
            return true;
        }

        if (body.Equals("disable-enable-renderer", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null) Debug.LogWarning("[TestInbox] disable-enable-renderer: renderer missing");
            else
            {
                renderer.enabled = false;
                renderer.enabled = true;
                Debug.Log("[TestInbox] disable-enable-renderer result: true");
            }
            return true;
        }

        if (body.Equals("destroy-body-model", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            Debug.Log("[TestInbox] destroy-body-model result: "
                + (renderer != null && renderer.TestDestroyCertifiedModel()));
            return true;
        }

        if (body.Equals("body-model-ready", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            Debug.Log("[TestInbox] body-model-ready result: "
                + (renderer != null && renderer.TestModelReady()));
            return true;
        }

        if (body.StartsWith("request-body-skill:", StringComparison.OrdinalIgnoreCase))
        {
            string skillId = body.Substring("request-body-skill:".Length).Trim();
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null)
            {
                Debug.LogWarning("[TestInbox] request-body-skill failed: 未找到 Live2DRenderer");
                return true;
            }

            // request_body_skill 是异步工具（2026-09-27 行走抢占修复起 IsAsync=true）；
            // 同步 Execute 只查同步字典，会误报"不识此术"。经协程走异步路径。
            string toolArgs = "{\"skill_id\":\"" + skillId.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
            renderer.StartCoroutine(ToolRegistry.ExecuteAsync(
                "request_body_skill",
                toolArgs,
                result => Debug.Log("[TestInbox] request-body-skill result: " + result)));
            return true;
        }

        if (body.Equals("skill:acknowledge", StringComparison.OrdinalIgnoreCase)
            || body.Equals("skill:nod", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null)
            {
                Debug.LogWarning("[TestInbox] skill:acknowledge failed: 未找到 Live2DRenderer");
                return true;
            }
            string result = renderer.PlayCertifiedMotion(
                "acknowledge_nod", "test-skill", "test-acknowledge-nod", true);
            Debug.Log("[TestInbox] skill:acknowledge result: " + result);
            return true;
        }

        if (body.StartsWith("certified-motion:", StringComparison.OrdinalIgnoreCase))
        {
            string skillId = body.Substring("certified-motion:".Length).Trim();
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null) Debug.LogWarning("[TestInbox] certified-motion failed: 未找到 Live2DRenderer");
            else Debug.Log("[TestInbox] certified-motion result: " + renderer.PlayCertifiedMotion(skillId));
            return true;
        }

        if (body.StartsWith("airborne-zero-velocity:", StringComparison.OrdinalIgnoreCase))
        {
            string skillId = body.Substring("airborne-zero-velocity:".Length).Trim();
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (pet == null || renderer == null)
            {
                Debug.LogWarning("[TestInbox] airborne-zero-velocity failed: DesktopPet or Live2DRenderer missing");
                return true;
            }

            pet.SetAirborneZeroVelocityForTest();
            Debug.Log("[TestInbox] airborne-zero-velocity injected: velocity=(0,0) onGround=false");
            Debug.Log("[TestInbox] airborne-zero-velocity result: " + renderer.PlayCertifiedMotion(
                skillId, "test-airborne", "test-airborne-zero-velocity", true));
            return true;
        }

        if (body.StartsWith("expression:", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            string expression = body.Substring("expression:".Length).Trim();
            if (renderer == null)
                Debug.LogWarning("[TestInbox] expression failed: Live2DRenderer unavailable");
            else if (expression.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                renderer.StopAllActionsAndExpressions(0f);
                Debug.Log("[TestInbox] expression stop requested");
            }
            else
            {
                bool accepted = renderer.TryPlayExpression(expression, 0f);
                Debug.Log("[TestInbox] expression " + (accepted ? "accepted: " : "rejected: ") + expression);
            }
            return true;
        }

        if (body.Equals("generated:handoff", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && renderer.TryBeginGeneratedMotion("runtime-generated-handoff-test", out Live2DInputLease lease))
            {
                try
                {
                    renderer.StopAllActionsAndExpressions(0f);
                    Debug.Log("[TestInbox] generated-motion handoff accepted");
                }
                finally
                {
                    renderer.EndGeneratedMotion(lease, "runtime-generated-handoff-test-release");
                }
            }
            else
            {
                Debug.Log("[TestInbox] generated-motion handoff rejected");
            }
            return true;
        }

        if (body.Equals("lease:generated:begin", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && !_testGeneratedMotionLease.IsValid
                && renderer.TryBeginGeneratedMotion("runtime-input-conflict-test", out _testGeneratedMotionLease))
            {
                Debug.Log("[TestInbox] generated-motion lease accepted");
            }
            else
            {
                Debug.Log("[TestInbox] generated-motion lease rejected");
            }
            return true;
        }

        if (body.Equals("lease:generated:release", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer != null && _testGeneratedMotionLease.IsValid)
            {
                renderer.EndGeneratedMotion(_testGeneratedMotionLease, "runtime-input-conflict-test-release");
                Debug.Log("[TestInbox] generated-motion lease released");
            }
            else
            {
                Debug.LogWarning("[TestInbox] generated-motion lease release ignored");
            }
            _testGeneratedMotionLease = default;
            return true;
        }

        if (body.Equals("legacy:stretch", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null)
                Debug.LogWarning("[TestInbox] legacy action failed: Live2DRenderer unavailable");
            else
            {
                renderer.PlayAction("stretch");
                Debug.Log("[TestInbox] legacy action requested: stretch");
            }
            return true;
        }

        return false;
    }

    private static bool TryHandleStarArmState(string body)
    {
        if (body.Equals("star-arm-state", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null) Debug.LogWarning("[StarArmState] renderer unavailable");
            else Debug.Log("[StarArmState] " + renderer.GetDebugStarSpinArmState());
            return true;
        }

        return false;
    }

}
