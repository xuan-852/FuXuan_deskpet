using System;
using System.Globalization;
using UnityEngine;

/// <summary>
/// 测试模式运行时输入模拟器。
///
/// 命令从 DataPathConfig.InboxFile 进入，由 RightPanel 轮询调用。
/// 这里只模拟桌宠自身的输入语义，不调用 OS 鼠标 API，因此不会移动开发者真实鼠标。
/// </summary>
public static class RuntimeInputSimulator
{
    private const string SIM_PREFIX = "@@sim:";
    private const string INPUT_PREFIX = "@@input:";
    // Test-mode-only lease used to exercise the legacy/generated-motion conflict
    // without exposing a parameter-writing or production control surface.
    private static Live2DInputLease _testGeneratedMotionLease;

    /// <summary>
    /// 处理 @@sim / @@input 命令。返回 true 表示该文本已被识别，不能继续进入聊天。
    /// 所有模拟命令都要求 .test_mode，避免生产 inbox 被当成调试遥控入口。
    /// </summary>
    public static bool TryHandle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string body;
        if (raw.StartsWith(SIM_PREFIX, StringComparison.OrdinalIgnoreCase))
            body = raw.Substring(SIM_PREFIX.Length).Trim();
        else if (raw.StartsWith(INPUT_PREFIX, StringComparison.OrdinalIgnoreCase))
            body = raw.Substring(INPUT_PREFIX.Length).Trim();
        else
            return false;

        if (!ChatManager.IsTestMode)
        {
            Debug.LogWarning("[TestInbox] 模拟输入已忽略：仅测试模式允许 @@sim/@@input");
            return true;
        }

        // 节日主题是像素符玄/UI 的本地状态，不依赖 DragHandler；必须在查找拖拽组件前处理。
        if (body.StartsWith("holiday:", StringComparison.OrdinalIgnoreCase))
        {
            string theme = body.Substring("holiday:".Length).Trim();
            string result;
            bool ok = HolidayThemeRuntime.TrySetTheme(theme, out result);
            if (ok) Debug.Log("[TestInbox] " + result);
            else Debug.LogWarning("[TestInbox] " + result);
            return true;
        }

        if (body.Equals("holidays", StringComparison.OrdinalIgnoreCase))
        {
            string result;
            HolidayThemeRuntime.TrySetTheme("list", out result);
            Debug.Log("[TestInbox] " + result);
            return true;
        }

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

        if (body.Equals("model-snapshot", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            byte[] png = renderer != null ? renderer.CaptureModelSnapshot() : null;
            if (png == null || png.Length == 0)
            {
                Debug.LogWarning("[TestInbox] model snapshot failed: 叠加相机或 RT 不可用");
                return true;
            }

            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "model_rt_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            System.IO.File.WriteAllBytes(path, png);
            Debug.Log("[TestInbox] model snapshot saved: " + path + " (" + png.Length + " bytes)");
            return true;
        }

        if (body.Equals("model-measurement-snapshot", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            byte[] png = renderer != null ? renderer.CaptureModelSnapshot(cropToModelArea: false) : null;
            if (png == null || png.Length == 0)
            {
                Debug.LogWarning("[TestInbox] measurement snapshot failed: 叠加相机或 RT 不可用");
                return true;
            }

            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "model_measurement_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            System.IO.File.WriteAllBytes(path, png);
            Debug.Log("[TestInbox] measurement snapshot saved: " + path + " (" + png.Length + " bytes)");
            return true;
        }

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

        if (body.Equals("screen-snapshot", StringComparison.OrdinalIgnoreCase))
        {
            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "screen_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log("[TestInbox] screen snapshot queued: " + path);
            return true;
        }

        if (body.Equals("star-arm-state", StringComparison.OrdinalIgnoreCase))
        {
            Live2DRenderer renderer = UnityEngine.Object.FindObjectOfType<Live2DRenderer>();
            if (renderer == null) Debug.LogWarning("[StarArmState] renderer unavailable");
            else Debug.Log("[StarArmState] " + renderer.GetDebugStarSpinArmState());
            return true;
        }

        if (body.Equals("desktop-state", StringComparison.OrdinalIgnoreCase))
        {
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] desktop-state failed: 未找到 DesktopPet");
                return true;
            }

            DesktopBodySnapshot snapshot = pet.DesktopBodySnapshot;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[DesktopState] version={0} mode={1} x={2} y={3} velocity=({4},{5}) onGround={6} dragging={7} paused={8} actionLocked={9} groundTask={10}",
                snapshot.Version, snapshot.Mode, snapshot.X, snapshot.Y,
                snapshot.VelocityX, snapshot.VelocityY, snapshot.OnGround,
                snapshot.IsDragging, snapshot.IsPaused,
                snapshot.IsActionMovementLocked, snapshot.GroundTask));
            return true;
        }

        if (body.Equals("pause", StringComparison.OrdinalIgnoreCase)
            || body.StartsWith("pause:", StringComparison.OrdinalIgnoreCase))
        {
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] pause failed: 未找到 DesktopPet");
                return true;
            }

            float duration = 0f;
            if (body.Length > "pause".Length)
            {
                string rawDuration = body.Substring("pause:".Length).Trim();
                if (!float.TryParse(rawDuration, NumberStyles.Float, CultureInfo.InvariantCulture, out duration)
                    || duration < 0f)
                {
                    WarnFormat("pause", rawDuration, "非负秒数");
                    return true;
                }
            }

            pet.Pause(duration);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[TestInbox] pause accepted: duration={0:0.###} paused={1}", duration, pet.isPaused));
            return true;
        }

        if (body.Equals("resume", StringComparison.OrdinalIgnoreCase))
        {
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] resume failed: 未找到 DesktopPet");
                return true;
            }

            pet.Resume();
            Debug.Log("[TestInbox] resume accepted: paused=" + pet.isPaused);
            return true;
        }

        DragHandler drag = UnityEngine.Object.FindObjectOfType<DragHandler>();
        if (drag == null)
        {
            Debug.LogWarning("[TestInbox] 模拟输入失败：未找到 DragHandler");
            return true;
        }

        if (body.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            Debug.Log("[TestInbox] 模拟输入状态: " + drag.GetDebugState());
            return true;
        }

        if (body.StartsWith("renderer:", StringComparison.OrdinalIgnoreCase))
        {
            string mode = body.Substring("renderer:".Length).Trim().ToLowerInvariant();
            HybridRenderer hybrid = UnityEngine.Object.FindObjectOfType<HybridRenderer>();
            if (hybrid == null)
            {
                Debug.LogWarning("[TestInbox] renderer 切换失败：未找到 HybridRenderer");
                return true;
            }
            if (mode == "3d" || mode == "model3d")
            {
                bool ok = hybrid.SwitchMode(true);
                Debug.Log($"[TestInbox] 渲染模式切换 → 3D (ok={ok})");
            }
            else if (mode == "live2d" || mode == "2d")
            {
                bool ok = hybrid.SwitchMode(false);
                Debug.Log($"[TestInbox] 渲染模式切换 → Live2D (ok={ok})");
            }
            else
            {
                WarnFormat("renderer", mode, "3d 或 live2d");
            }
            return true;
        }

        if (body.StartsWith("3dexp:", StringComparison.OrdinalIgnoreCase))
        {
            string exp = body.Substring("3dexp:".Length).Trim();
            HybridRenderer hybrid = UnityEngine.Object.FindObjectOfType<HybridRenderer>();
            if (hybrid != null)
            {
                hybrid.PlayExpression(exp);
                hybrid.PulseSpeaking(1.2f);
                Debug.Log($"[TestInbox] 3D 表情切换 → {exp}");
            }
            return true;
        }

        if (body.StartsWith("3dprofile:", StringComparison.OrdinalIgnoreCase))
        {
            string sub = body.Substring("3dprofile:".Length).Trim().ToLowerInvariant();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d == null)
            {
                Debug.LogWarning("[TestInbox] 3dprofile 失败：未找到 Model3DRenderer");
                return true;
            }
            if (sub == "reload")
                m3d.ReloadVisualProfile();
            else
                Debug.Log("[TestInbox] " + m3d.GetVisualProfileSummary());
            return true;
        }

        if (body.StartsWith("3dact:", StringComparison.OrdinalIgnoreCase))
        {
            string arg = body.Substring("3dact:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d == null)
            {
                Debug.LogWarning("[TestInbox] 3dact 失败：未找到 Model3DRenderer");
                return true;
            }
            if (arg.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                m3d.StopAction();
                Debug.Log("[TestInbox] 3D 动作已停止");
            }
            else if (arg.Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log("[TestInbox] 3D 可用动作: " + string.Join(", ", m3d.GetAvailableActions()));
            }
            else if (arg.Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log("[TestInbox] " + m3d.GetActionDebugStatus());
            }
            else
            {
                bool ok = m3d.PlayAction(arg);
                Debug.Log($"[TestInbox] 3D 动作触发 → {arg} (ok={ok})");
            }
            return true;
        }

        if (body.StartsWith("3drecord:", StringComparison.OrdinalIgnoreCase))
        {
            string spec = body.Substring("3drecord:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d == null)
            {
                Debug.LogWarning("[TestInbox] 3drecord 失败：未找到 Model3DRenderer");
                return true;
            }
            string[] parts = spec.Split(',');
            string prefix = parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]) ? parts[0].Trim() : "burst";
            float dur = 7.0f;
            int fps = 24;
            if (parts.Length >= 2) float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
            if (parts.Length >= 3) int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out fps);
            m3d.StartSnapshotBurst(prefix, dur, fps);
            Debug.Log($"[TestInbox] 3D 连拍录制已启动 → prefix={prefix}, dur={dur:F1}s, fps={fps}");
            return true;
        }

        if (body.StartsWith("3dspeak:", StringComparison.OrdinalIgnoreCase))
        {
            string text = body.Substring("3dspeak:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d != null)
            {
                m3d.SpeakText(text);
                Debug.Log($"[TestInbox] 3D 口型同步 → len={text.Length}");
            }
            return true;
        }

        if (body.StartsWith("v1:", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = false;
            if (renderer != null)
            {
                if (body == "v1:position") accepted = renderer.PositionV1Review();
                else if (body == "v1:edge:left" || body == "v1:edge:right")
                    accepted = renderer.WalkV1ReviewEdge(body.EndsWith(":right", StringComparison.Ordinal));
                else if (body == "v1:lift" && renderer.TryGetV1LiftReview(out Vector2 start, out Vector2 end))
                    accepted = UnityEngine.Object.FindObjectOfType<DragHandler>()?.SimulateDrag(start, end, 58) ?? false;
            }
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.StartsWith("m3:", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            string[] args = body.Split(':');
            if (renderer == null || args.Length != 3) return true;
            bool right = args[2].Equals("right", StringComparison.OrdinalIgnoreCase);
            if (args[1] == "pick")
            {
                if (renderer.TryFindStageReviewPoint(args[2] == "exposed", out Vector2Int point))
                    Debug.Log($"[M3] probe {args[2]}={point.x},{point.y}");
                return true;
            }
            bool accepted = args[1] == "ready" ? renderer.PrepareStageReview(right) :
                args[1] == "walk" && renderer.StartStageReviewTravel(right);
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.Equals("m2:dialogue", StringComparison.OrdinalIgnoreCase) ||
            body.Equals("m2:dialogue:cancel", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = renderer != null;
            if (accepted && body.EndsWith(":cancel", StringComparison.OrdinalIgnoreCase))
                renderer.InterruptDialogue("explicit cancel");
            else
                accepted = accepted && renderer.PrepareDialogueGoldenScene();
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.Equals("m2:golden", StringComparison.OrdinalIgnoreCase))
        {
            var renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool accepted = renderer != null && renderer.PrepareScreenGoldenScene();
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.StartsWith("m1:microlife:", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            string spec = body.Substring("m1:microlife:".Length).ToLowerInvariant();
            bool accepted = renderer != null && (spec == "gaze" ? renderer.SetMicroLifeInspectionGaze(true) :
                spec == "clear" ? renderer.SetMicroLifeInspectionGaze(false) :
                spec == "end" ? renderer.EndMicroLifeInspection() :
                int.TryParse(spec, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed) &&
                renderer.StartMicroLifeInspection(seed));
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.StartsWith("m1:locomotion:", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer m12Renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            string command = body.Substring("m1:locomotion:".Length).ToLowerInvariant();
            bool accepted = m12Renderer != null &&
                (command == "full" ? m12Renderer.StartM12Locomotion(true) :
                 command == "desktop" ? m12Renderer.StartM12Locomotion(false) :
                 command == "end" ? m12Renderer.FinishM12Locomotion() :
                 (command == "stop" || command == "call") && m12Renderer.StopM12Locomotion());
            Debug.Log($"[TestInbox] {body} accepted={accepted}");
            return true;
        }

        if (body.Equals("m1:landing", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer m1Renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool started = m1Renderer != null && m1Renderer.StartM1LandingProbe();
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }

        if (body.Equals("m0:mouse:normal", StringComparison.OrdinalIgnoreCase) ||
            body.Equals("m0:mouse:limit", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            DragHandler m0Drag = UnityEngine.Object.FindObjectOfType<DragHandler>();
            bool started = renderer != null && m0Drag != null &&
                renderer.TryGetM0MouseReplay(body.EndsWith(":limit", StringComparison.OrdinalIgnoreCase), out Vector2 start, out Vector2 end) &&
                m0Drag.SimulateDrag(start, end, 54);
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }
        if (body.StartsWith("m0:grab:", StringComparison.OrdinalIgnoreCase))
        {
            string scenario = body.Substring("m0:grab:".Length).Trim();
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool started = renderer != null && renderer.StartM0GrabProbe(scenario);
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }

        if (body.Equals("m0:attention:control", StringComparison.OrdinalIgnoreCase) ||
            body.Equals("m0:attention:interrupt", StringComparison.OrdinalIgnoreCase))
        {
            Model3DRenderer renderer = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            bool started = renderer != null &&
                renderer.StartM0AttentionProbe(body.EndsWith(":interrupt", StringComparison.OrdinalIgnoreCase));
            Debug.Log($"[TestInbox] {body} started={started}");
            return true;
        }

        if (body.StartsWith("3dgaze:", StringComparison.OrdinalIgnoreCase))
        {
            string spec = body.Substring("3dgaze:".Length).Trim();
            Model3DRenderer m3d = UnityEngine.Object.FindObjectOfType<Model3DRenderer>();
            if (m3d != null)
            {
                if (spec.Equals("clear", StringComparison.OrdinalIgnoreCase) || spec.Equals("reset", StringComparison.OrdinalIgnoreCase))
                {
                    m3d.SetEyeTarget(null, null);
                    Debug.Log("[TestInbox] 3D 视线目标已重置");
                }
                else
                {
                    string[] parts = spec.Split(',');
                    if (parts.Length == 2 &&
                        float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float gx) &&
                        float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float gy))
                    {
                        m3d.SetEyeTarget(gx, gy);
                        Debug.Log($"[TestInbox] 3D 视线目标 → ({gx:F2}, {gy:F2})");
                    }
                    else
                    {
                        WarnFormat("3dgaze", spec, "x,y 或 clear");
                    }
                }
            }
            return true;
        }

        if (body.StartsWith("walk:", StringComparison.OrdinalIgnoreCase))
        {
            string direction = body.Substring("walk:".Length).Trim();
            DesktopPet pet = UnityEngine.Object.FindObjectOfType<DesktopPet>();
            if (pet == null)
            {
                Debug.LogWarning("[TestInbox] 强制走路失败：未找到 DesktopPet");
                return true;
            }

            if (direction.Equals("left", StringComparison.OrdinalIgnoreCase))
            {
                pet.StartGroundTask(DesktopPet.GroundTask.MoveLeftTime);
                Debug.Log("[TestInbox] 已强制开始向左走");
            }
            else if (direction.Equals("right", StringComparison.OrdinalIgnoreCase))
            {
                pet.StartGroundTask(DesktopPet.GroundTask.MoveRightTime);
                Debug.Log("[TestInbox] 已强制开始向右走");
            }
            else if (direction.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                pet.ForceStop();
                Debug.Log("[TestInbox] 已强制停止走路");
            }
            else
            {
                WarnFormat("walk", direction, "left、right 或 stop");
            }
            return true;
        }

        if (body.StartsWith("screenshot", StringComparison.OrdinalIgnoreCase))
        {
            string suffix = body.Length > "screenshot".Length
                ? body.Substring("screenshot".Length).TrimStart(':', ' ', '\t')
                : "drag";
            string safeName = SanitizeScreenshotName(suffix);
            string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "test_screenshots");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir,
                $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            RightPanel panel = UnityEngine.Object.FindObjectOfType<RightPanel>();
            if (panel == null)
            {
                Debug.LogWarning("[TestInbox] screenshot failed: 未找到 RightPanel");
                return true;
            }
            if (panel.RequestTestScreenshot(path))
                Debug.Log("[TestInbox] screenshot queued/requested: " + path);
            else
                Debug.LogWarning("[TestInbox] screenshot failed: Unity 面板尚未准备好");
            return true;
        }

        if (body.Equals("reset", StringComparison.OrdinalIgnoreCase)
            || body.Equals("release", StringComparison.OrdinalIgnoreCase))
        {
            drag.ResetInputSimulation();
            return true;
        }

        if (body.StartsWith("click:", StringComparison.OrdinalIgnoreCase))
        {
            string value = body.Substring("click:".Length).Trim();
            Vector2 point;
            if (!TryResolvePoint(value, drag, out point))
            {
                WarnFormat("click", value, "x,y 或 center");
                return true;
            }
            drag.SimulateClick(point);
            return true;
        }

        if (body.StartsWith("drag:", StringComparison.OrdinalIgnoreCase))
        {
            string value = body.Substring("drag:".Length).Trim();
            Vector2 start;
            Vector2 end;
            int steps;
            if (TryParseOffsetDrag(value, drag, out start, out end, out steps)
                || TryParseAbsoluteDrag(value, drag, out start, out end, out steps))
            {
                drag.SimulateDrag(start, end, steps);
            }
            else
            {
                WarnFormat("drag", value, "x1,y1->x2,y2[,steps] 或 offset:dx,dy[,steps]");
            }
            return true;
        }

        Debug.LogWarning("[TestInbox] 未知模拟输入: " + body
            + "（支持 status/walk:left|right|stop/reset/release/holiday:list/holiday:status/holiday:cn_new_year/holiday:lantern_festival/holiday:dragon_boat/holiday:qixi/holiday:mid_autumn/holiday:off/holiday:auto/click:x,y/click:center/drag:x1,y1->x2,y2[,steps]/drag:offset:dx,dy[,steps]）");
        return true;
    }

    private static bool TryParseOffsetDrag(string value, DragHandler drag,
        out Vector2 start, out Vector2 end, out int steps)
    {
        start = Vector2.zero;
        end = Vector2.zero;
        steps = 12;
        if (!value.StartsWith("offset:", StringComparison.OrdinalIgnoreCase)) return false;

        string[] parts = value.Substring("offset:".Length).Split(',');
        float dx;
        float dy;
        if (parts.Length < 2 || !TryFloat(parts[0], out dx) || !TryFloat(parts[1], out dy)) return false;
        if (parts.Length >= 3 && !int.TryParse(parts[2].Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out steps)) return false;

        Rect rect = drag.GetDebugPetRect();
        start = rect.center;
        end = start + new Vector2(dx, dy);
        return true;
    }

    private static bool TryParseAbsoluteDrag(string value, DragHandler drag,
        out Vector2 start, out Vector2 end, out int steps)
    {
        start = Vector2.zero;
        end = Vector2.zero;
        steps = 12;
        string[] ends = value.Split(new[] { "->" }, StringSplitOptions.None);
        if (ends.Length != 2) return false;
        if (!TryResolvePoint(ends[0].Trim(), drag, out start)) return false;

        string[] endParts = ends[1].Split(',');
        if (endParts.Length < 2) return false;
        float x;
        float y;
        if (!TryFloat(endParts[0], out x) || !TryFloat(endParts[1], out y)) return false;
        if (endParts.Length >= 3 && !int.TryParse(endParts[2].Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out steps)) return false;
        end = new Vector2(x, y);
        return true;
    }

    private static bool TryResolvePoint(string value, DragHandler drag, out Vector2 point)
    {
        point = Vector2.zero;
        if (value.Equals("center", StringComparison.OrdinalIgnoreCase))
        {
            point = drag.GetDebugPetRect().center;
            return true;
        }

        string[] parts = value.Split(',');
        float x;
        float y;
        if (parts.Length != 2 || !TryFloat(parts[0], out x) || !TryFloat(parts[1], out y)) return false;
        point = new Vector2(x, y);
        return true;
    }

    private static bool TryFloat(string raw, out float value)
    {
        return float.TryParse(raw.Trim(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out value);
    }

    private static string SanitizeScreenshotName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "drag";
        var chars = raw.Trim().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_')
                chars[i] = '_';
        }
        string result = new string(chars).Trim('_');
        return string.IsNullOrEmpty(result) ? "drag" : result;
    }

    private static void WarnFormat(string command, string value, string expected)
    {
        Debug.LogWarning($"[TestInbox] {command} 参数格式错误: {value}（应为 {expected}）");
    }
}
