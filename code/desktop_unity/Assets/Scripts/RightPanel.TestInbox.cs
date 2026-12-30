using System;
using UnityEngine;

public partial class RightPanel
{
    /// 测试收件箱：测试模式或纯云端质量基线模式启用。
    /// 外部测试脚本向 DataPathConfig.InboxFile 写入一行文字，
    /// 这里以 0.25s 间隔轮询，读到非空内容即处理，然后清空文件（保留文件避免反复触发）。
    /// 支持两种格式：
    ///   - 普通文本 → 作为用户消息调用 ChatManager.SendMessage 发送（走 LLM）
    ///   - @@emote:xxx → 测试表情注入，不走 LLM，直接左侧气泡 + 右上角表情徽章
    /// 发送后 HistoryCount +1 → Update 第 2 步自动 RebuildLog → 气泡直接可见。
    /// </summary>
    private void CheckTestInbox()
    {
        if (!ChatManager.IsTestMode && (DailyMotion.Enabled ||
            (!ChatConfig.UseCloudBaseline && !ChatConfig.UseOllamaMode))) return;
        if (Time.time < _nextInboxCheck) return;
        _nextInboxCheck = Time.time + 0.25f;

        string inboxPath = DataPathConfig.InboxFile;
        if (!System.IO.File.Exists(inboxPath)) return;

        string content;
        try { content = System.IO.File.ReadAllText(inboxPath).Trim(); }
        catch { return; }
        if (string.IsNullOrEmpty(content)) return;

        try { System.IO.File.WriteAllText(inboxPath, ""); }
        catch { return; }

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (content.StartsWith("@@courtyard:", StringComparison.Ordinal))
        {
            if (ChatManager.IsTestMode)
                FindObjectOfType<Model3DRenderer>()?.TestCourtyard(content.Substring(12));
            return;
        }
#endif

        // ★ AI 调试运行时输入：@@sim / @@input 只在 .test_mode 下模拟桌宠内部输入，
        //    不移动开发者真实鼠标；必须在普通聊天和 UI 命令前消费。
        // 收件箱允许测试脚本一次写入多条命令；按行消费，避免后一条命令
        // 粘到前一条参数后导致严格匹配（例如 idle-actions:off）失效。
        string[] inboxLines = content.Split(new[] { "\r\n", "\n", "\r" },
            StringSplitOptions.RemoveEmptyEntries);
        if (inboxLines.Length > 1)
        {
            bool handledSimulation = false;
            foreach (string line in inboxLines)
            {
                string trimmedLine = line.Trim();
                if (RuntimeInputSimulator.TryHandle(trimmedLine))
                    handledSimulation = true;
            }
            if (handledSimulation) return;
        }
        else if (RuntimeInputSimulator.TryHandle(content))
        {
            return;
        }

        // ★ 配对质量测试：@@case:chat_001 设置后续遥测的案例编号；@@case: 清除。
        if (content.StartsWith("@@case:"))
        {
            string caseId = content.Substring("@@case:".Length).Trim();
            QualityTelemetry.SetCaseId(caseId);
            Debug.Log($"[QualityTest] 当前案例: {(string.IsNullOrEmpty(QualityTelemetry.CurrentCaseId) ? "(none)" : QualityTelemetry.CurrentCaseId)}");
            return;
        }

        // ★ 质量动作案例：@@motion:动作描述 → 绕过自主决策随机性，直接执行指定动作。
        //    仅在本地/纯云端质量模式或 .test_mode 下启用；动作描述不写入质量日志。
        if (content.StartsWith("@@motion:"))
        {
            string description = content.Substring("@@motion:".Length).Trim();
            if (MotionAgent.Instance != null && !string.IsNullOrEmpty(description))
            {
                MotionAgent.Instance.RunQualityMotionCase(description);
                Debug.Log($"[QualityTest] 已注入动作案例: {QualityTelemetry.CurrentCaseId}");
            }
            else
            {
                Debug.LogWarning("[QualityTest] 动作案例失败：MotionAgent 未就绪或描述为空");
            }
            return;
        }

        // Test-only action injection: @@idle:1..9 bypasses the LLM so the
        // existing idle/hardcoded action implementations can be inspected.
        if (content.StartsWith("@@idle:"))
        {
            if (!ChatManager.IsTestMode) return;
            string rawId = content.Substring("@@idle:".Length).Trim();
            if (int.TryParse(rawId, out int actionId) && actionId >= 1 && actionId <= 9)
            {
                var renderer = GameObject.FindObjectOfType<Live2DRenderer>();
                if (renderer != null)
                {
                    renderer.ForceIdleAction(actionId);
                    Debug.Log($"[TestInbox] idle action triggered: #{actionId}");
                }
                else
                {
                    Debug.LogWarning("[TestInbox] @@idle could not find Live2DRenderer");
                }
            }
            else
            {
                Debug.LogWarning($"[TestInbox] invalid @@idle argument: {rawId} (expected 1-9)");
            }
            return;
        }

        // 三位一体切片测试命令：@@trinity:alone|return|idle:<sec>|clear-idle|status|shot:<name>
        if (content.StartsWith("@@trinity:", StringComparison.Ordinal))
        {
            if (!ChatManager.IsTestMode) return;
            string sub = content.Substring("@@trinity:".Length).Trim();
            var model = FindObjectOfType<Model3DRenderer>();
            if (model == null) return;
            if (sub == "alone") model.TriggerContinuumAloneForTest(18f);
            else if (sub == "return") model.ForceContinuumReturnForTest();
            else if (sub.StartsWith("idle:", StringComparison.Ordinal) &&
                float.TryParse(sub.Substring(5), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float idleSec))
                model.SetContinuumIdleOverrideForTest(Mathf.Max(0f, idleSec));
            else if (sub == "clear-idle") model.SetContinuumIdleOverrideForTest(null);
            else if (sub == "status") model.LogContinuumAndTaskStatusForTest();
            else if (sub.StartsWith("shot:", StringComparison.Ordinal))
            {
                string safe = sub.Substring(5).Replace("..", "_").Replace("\\", "_").Replace("/", "_").Trim();
                model.SaveContinuumCaptureForTest(safe);
            }
            return;
        }

        // Test-only model capture: save the actual Live2D render, excluding
        // the external window/background, for frame-by-frame action review.
        if (content.StartsWith("@@shot:"))
        {
            if (!ChatManager.IsTestMode) return;
            string rawName = content.Substring("@@shot:".Length).Trim();
            string safeName = rawName.Replace("..", "_").Replace("\\", "_").Replace("/", "_");
            if (string.IsNullOrEmpty(safeName)) safeName = "capture";
            var hybrid = GameObject.FindObjectOfType<HybridRenderer>();
            var renderer = GameObject.FindObjectOfType<Live2DRenderer>();
            byte[] png = hybrid != null
                ? hybrid.CaptureModelSnapshot()
                : renderer?.CaptureModelSnapshot();
            if (png == null || png.Length == 0)
            {
                Debug.LogWarning("[TestInbox] @@shot failed: empty model snapshot");
            }
            else
            {
                string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, safeName + ".png");
                System.IO.File.WriteAllBytes(path, png);
                Debug.Log($"[TestInbox] model snapshot saved: {path} ({png.Length} bytes)");
            }
            return;
        }

        if (content.StartsWith("@@onboarding:"))
        {
            HandleTestOnboardingCommand(content.Substring("@@onboarding:".Length).Trim());
            return;
        }

        if (content.StartsWith("@@privacy:activity:") && ChatManager.IsTestMode)
        {
            string setting = content.Substring("@@privacy:activity:".Length).Trim();
            if (setting == "on") SetActivityCategoryTracking(true);
            else if (setting == "off") SetActivityCategoryTracking(false);
            else if (setting != "status") Debug.LogWarning("[Privacy] unknown activity setting: " + setting);
            bool enabled = PetConfig.Instance != null
                && PetConfig.Instance.data.activityCategoryTrackingEnabled;
            Debug.Log("[Privacy] activity-category-tracking=" + (enabled ? "on" : "off"));
            return;
        }

        // ★ 测试视图切换：@@view:settings|reminders|report|onboarding|about|chat|list|back|close|open
        //   终端测试链路——无需模拟鼠标点击，写一行文件即可可靠切页（仅测试模式）。
        //   设置/便签/报告 = 页内子面板；chat = 聊天视图；list = 会话列表；back = 子面板返回。
        if (content.StartsWith("@@view:"))
        {
            string viewCmd = content.Substring("@@view:".Length).Trim();
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (viewCmd == "arrival-status")
            {
                if (DailyMotion.ArrivalReview && ChatManager.IsTestMode)
                {
                    Debug.Log(FormattableString.Invariant($"[Arrival] end {DateTime.UtcNow.Ticks} {Time.realtimeSinceStartupAsDouble:F6}"));
                    var memory = PetMemory.Instance;
                    bool matched = memory != null && memory.ArrivalMeetingReady &&
                        !string.IsNullOrWhiteSpace(memory.FirstMeetingName) &&
                        PreferencesManager.Instance != null &&
                        PreferencesManager.Instance.GetPreference("call_me") == memory.FirstMeetingName;
                    Debug.Log(matched ? "[WebChat] current role address ready" : "[WebChat] no matching address");
                }
                return;
            }
#endif
#if UNITY_EDITOR || FX_DAILY
            if (viewCmd == "webchat" || viewCmd == "welcome")
            {
                if (DailyMotion.Enabled && ChatManager.IsTestMode && Time.frameCount != _hotkeyFrame)
                {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
                    if (viewCmd == "welcome" && DailyMotion.ArrivalReview)
                        Debug.Log(FormattableString.Invariant($"[Arrival] start {DateTime.UtcNow.Ticks} {Time.realtimeSinceStartupAsDouble:F6}"));
#endif
                    _hotkeyFrame = Time.frameCount;
                    ToggleWebChat(true, viewCmd == "welcome");
                }
                return;
            }
            if (ChatManager.IsTestMode && viewCmd.StartsWith("field:", StringComparison.Ordinal))
            {
                if (int.TryParse(viewCmd.Substring(6), out int choice) && (uint)choice <= 3u)
                {
                    DailyMotion.SelectField(choice);
                    Debug.Log("[TestInbox] field selection " + choice);
                }
                return;
            }
            if (ChatManager.IsTestMode && viewCmd == "focus")
            {
                LifeReminder.Tray("open");
                return;
            }
#endif
            HandleTestViewCommand(viewCmd);
            return;
        }

        // ★ 测试审批注入：@@approval:命令文本 → 注入 OpenClaw 审批弹窗（仅测试模式）
        if (content.StartsWith("@@approval:"))
        {
            string cmd = content.Substring("@@approval:".Length).Trim();
            OpenClawBridge.InjectTestApproval(string.IsNullOrEmpty(cmd) ? "shutdown -s -t 0" : cmd);
            // 直接打开审批弹窗（测试链路不走轮询检测沿，确保弹窗立即可见）
            _approvalDialogOpen = true;
            _approvalShownAt = Time.time;
            _lastSeenApprovalId = OpenClawBridge.PendingApproval?.approvalId ?? "";
            Debug.Log($"[TestInbox] 已注入测试审批: {cmd} → 审批弹窗打开");
            return;
        }

        // ★ 测试退出命令：@@test:quit → 在测试专用输入收束后走托盘「退出」同一回调。
        //   （不直接 taskkill：必须验证 ExternalChatWindow.Shutdown + OnDestroy 清理链）
        if (content.StartsWith("@@test:quit"))
        {
            Debug.Log("[TestInbox] @@test:quit → 执行完整退出（等同托盘退出）");
            var pet = GameObject.FindObjectOfType<DesktopPet>();
            if (pet != null)
            {
                var hybrid = GameObject.FindObjectOfType<HybridRenderer>();
                if (hybrid != null)
                    hybrid.PrepareForTestExit();
                else
                {
                    var renderer = GameObject.FindObjectOfType<Live2DRenderer>();
                    if (renderer != null)
                        renderer.PrepareForTestExit();
                }
                // 先关外置窗口线程，再走托盘退出回调（OnDestroy 会释放互斥体 + Application.Quit）
                if (ExternalChatWindow.IsCreated) ExternalChatWindow.Shutdown();
                pet.QuitFromTestCommand();
            }
            else Debug.LogWarning("[TestInbox] @@test:quit 未找到 DesktopPet");
            return;
        }

        if (_chat == null) return;

        // ★ 测试表情注入：@@emote:happy → 不走 LLM，直接左侧气泡 + 徽章
        if (content.StartsWith("@@emote:"))
        {
            string emote = content.Substring("@@emote:".Length).Trim();
            if (!string.IsNullOrEmpty(emote))
            {
                _chat.InjectEmoteTest(emote);
                Debug.Log($"[TestInbox] 已注入表情: {emote}");
            }
            return;
        }

        _chat.SendMessage(content, null);
        Debug.Log($"[TestInbox] 已注入消息: {content}");
    }

    /// <summary>
    /// 终端测试链路：处理 @@view:xxx 命令（仅测试模式，由 inbox.txt 触发）。
    /// 命令一览：
    ///   settings/reminders/report → 打开对应页内子面板（OpenSubPanel）
    ///   chat → 切到聊天视图（EnterChat 语义，无会话时建默认会话）
    ///   list → 切回会话列表
    ///   back → 子面板 ◀ 返回来源视图
    ///   open/close → 打开/淡出关闭面板（等价热键 Toggle/Close）
    /// 设计目的：让外部测试脚本/CI 不依赖模拟鼠标点击坐标，即可可靠驱动 UI 状态。
    /// </summary>
    private void HandleTestViewCommand(string cmd)
    {
        Debug.Log($"[TestInbox] @@view 命令: {cmd}");
        switch (cmd)
        {
            case "settings": OpenSubPanel(BallPanel.PanelType.Settings); break;
            case "model":
            case "model-settings": OpenModelSettings(); break;
            case "model-check": BeginChatModelHealthCheck(); break;
            case "pet-home":
                if (_pet != null) _pet.ResetPetPosition();
                break;
            case "reminders": OpenSubPanel(BallPanel.PanelType.Reminders); break;
            case "report": OpenSubPanel(BallPanel.PanelType.Report); break;
            case "usage": OpenSubPanel(BallPanel.PanelType.Usage); break;
            case "memory": OpenSubPanel(BallPanel.PanelType.Memory); break;
            case "memory-review": RequestClearMemories(PetMemory.Instance); break;
            case "memory-cancel": ResetMemoryClear(); break;
            case "onboarding": OpenOnboarding(true); break;
            case "about": OpenAbout(); break;
            case "chat":
                if (_currentView != PanelView.Chat)
                {
                    if (_sessions == null || _sessions.Count == 0) { RefreshSessionList(); }
                    if (_sessions != null && _sessions.Count > 0) EnterChat(0);
                    else { _currentView = PanelView.Chat; ApplyViewSize(); }
                }
                break;
            case "list": BackToSessionList(); break;
            case "back": BackFromSubPanel(); break;
            case "open":
                if (!_isOpen) Toggle();
                break;
            case "close":
                if (_isOpen) Close();
                break;
            case "external":
                // 独立面板窗口（⧉ 等价命令）：先确保面板打开，保持当前视图（整面板外置）
                if (!_isOpen) Toggle();
                if (_currentView != PanelView.Chat && _currentView != PanelView.SessionList
                    && !IsSubPanelView(_currentView))
                {
                    if (_sessions == null || _sessions.Count == 0) RefreshSessionList();
                    if (_sessions != null && _sessions.Count > 0) EnterChat(0);
                    else { _currentView = PanelView.Chat; ApplyViewSize(); }
                }
                if (!_externalMode) EnableExternalMode();
                break;
            case "embed":
                // 退回内嵌聊天窗口
                if (_externalMode) DisableExternalMode();
                break;
            case "workarea-small":
                _hasTestWorkArea = true;
                _testWorkArea = new Rect(0f, 0f, Mathf.Min(640f, Screen.width), Mathf.Min(480f, Screen.height));
                _hasObservedWorkArea = false;
                ApplyViewSize();
                Debug.Log($"[TestInbox] 工作区模拟: {_testWorkArea}");
                break;
            case "workarea-reset":
                _hasTestWorkArea = false;
                _hasObservedWorkArea = false;
                ApplyViewSize();
                Debug.Log("[TestInbox] 工作区模拟已清除");
                break;
            default:
                // ★ 带参数命令（@@view:extclick:x,y[,dbl] / @@view:exthover:x,y）：前缀匹配
                if (cmd.StartsWith("extclick:"))
                {
                    // 外部点击注入（铁律4 终端链路）：模拟独立窗口点击命中表
                    string rest = cmd.Substring("extclick:".Length);
                    var parts = rest.Split(',');
                    float cx, cy; bool dbl = false;
                    if (parts.Length >= 2 && float.TryParse(parts[0].Trim(), out cx) && float.TryParse(parts[1].Trim(), out cy))
                    {
                        if (parts.Length >= 3) bool.TryParse(parts[2].Trim(), out dbl);
                        Debug.Log($"[TestInbox] 外部点击注入: 客户区({cx:F0},{cy:F0}) dbl={dbl}");
                        // ★ 2026-08-17 坐标基准修正：extclick 坐标 = 客户区坐标（与 HandleExternalInput/命中表同基准），
                        //   直接传，不做 ±44 转换（此前 +44 与 HandleExternalInput 内 -44 抵消，属巧合正确）
                        HandleExternalInput(cx, cy, dbl);
                    }
                    else Debug.LogWarning($"[TestInbox] extclick 参数格式错误: {rest}（应为 x,y[,dbl]）");
                    break;
                }
                if (cmd.StartsWith("exthover:"))
                {
                    // 外置 RT 悬停注入：只改变 hover 坐标，不触发点击，供视觉验收和自动化回归使用。
                    string rest = cmd.Substring("exthover:".Length);
                    var parts = rest.Split(',');
                    float hx, hy;
                    if (parts.Length >= 2 && float.TryParse(parts[0].Trim(), out hx) && float.TryParse(parts[1].Trim(), out hy))
                    {
                        _externalMousePos = new Vector2(hx, hy);
                        _testExternalMouseOverride = true;
                        GUI.changed = true;
                        Debug.Log($"[TestInbox] 外置悬停注入: 客户区({hx:F0},{hy:F0})");
                    }
                    else Debug.LogWarning($"[TestInbox] exthover 参数格式错误: {rest}（应为 x,y）");
                    break;
                }
                Debug.LogWarning($"[TestInbox] 未知 @@view 命令: {cmd}（支持 settings/reminders/report/usage/chat/list/back/open/close/external/embed/extclick/exthover）");
                break;
        }
    }

}
