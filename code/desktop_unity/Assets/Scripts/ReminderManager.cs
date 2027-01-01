using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using UnityEngine;

/// <summary>
/// 便签/提醒管理器 — 符玄的「卜算记事簿」
///
/// 功能：
/// - 增删改查提醒事项（本地 JSON 持久化）
/// - 每帧检查是否有到期提醒
/// - 到期时触发气泡 + Windows 系统通知
/// - 支持每日重复提醒
/// - 数据存于 DataPathConfig.DataRoot 下的 reminders.json
///
/// 对接 DeepSeek Function Calling：
///   set_reminder(text, remindAt)   → 新增提醒
///   query_reminders(status?)       → 查询提醒列表
///   mark_done(id)                  → 标记完成
///   delete_reminder(id)            → 删除提醒
/// </summary>
public class ReminderManager : MonoBehaviour
{
    internal FxServiceAuthority51 ServiceAuthority;

    [System.Serializable]
    public class Reminder
    {
        public string id;
        public string text;
        public string createdAt;       // ISO 8601
        public string remindAt;        // ISO 8601, 到期时间
        public bool done;
        public string recurring;       // null / "daily" / "weekday" / "weekly"
        public string source;          // "user" / "ai"
        public string priority;        // "low" / "normal" / "high"
        public ReminderAction action;  // P2: 到期要执行的动作（null = 纯提醒）
    }

    /// <summary>定时动作 — 提醒到期时自动执行（P2 定时动作框架）</summary>
    [System.Serializable]
    public class ReminderAction
    {
        public string type;      // "local_tool" | "openclaw_task"
        public string toolName;  // 兼容旧版 openclaw_task 未填写该字段的记录
        public string args;      // local_tool 时的参数 JSON
        public string task;      // openclaw_task 时的任务描述
        public string mode;      // openclaw_task 模式: "agent" / "browser"
        public string result;    // 最近一次执行结果摘要（供查询）
        public string lastRunAt; // 最近一次执行时间（ISO 8601）

        // 旧定时委托没有 toolName。始终按类型生成同一份送审和执行参数，
        // 不信任存档中与专用委托类型不符的别名或附加参数。
        public bool TryResolve(out string tool, out string arguments)
        {
            tool = null;
            arguments = null;
            if (type == "local_tool" && !string.IsNullOrWhiteSpace(toolName))
            {
                tool = toolName;
                arguments = args ?? "{}";
                return true;
            }
            if (type != "openclaw_task" || string.IsNullOrWhiteSpace(task)) return false;
            string runMode = string.IsNullOrEmpty(mode) ? "agent" : mode;
            if (runMode != "agent" && runMode != "browser") return false;
            tool = "openclaw_task";
            arguments = new Newtonsoft.Json.Linq.JObject
            {
                ["task"] = task, ["mode"] = runMode, ["timeout_seconds"] = 600,
                ["max_steps"] = 20, ["heartbeat_seconds"] = 60, ["max_idle_heartbeats"] = 5
            }.ToString(Newtonsoft.Json.Formatting.None);
            return true;
        }
    }

    [System.Serializable]
    public class ReminderList
    {
        public List<Reminder> reminders = new List<Reminder>();
    }

    // ——— 单例 ———
    private static ReminderManager _instance;
    public static ReminderManager Instance => _instance;

    [Header("提醒设置")]
    [Tooltip("到期提醒提前多少秒触发（0=准时）")]
    public float preTriggerSeconds = 0f;

    [Tooltip("提醒气泡显示时长（秒）")]
    public float bubbleDuration = 6f;

    [Tooltip("检查间隔（秒）")]
    public float checkInterval = 1f;

    [Header("Server酱³ 推送")]
    [Tooltip("Server酱³ SendKey（从环境变量 SERVERCHAN_SENDKEY 读取，无需在此填写）")]
    public string serverChanSendKey = "";

    /// <summary>从环境变量构建 Server酱³ 推送 URL</summary>
    private string ServerChanUrl
    {
        get
        {
            string sendKey = serverChanSendKey;
            if (string.IsNullOrEmpty(sendKey))
                sendKey = System.Environment.GetEnvironmentVariable("SERVERCHAN_SENDKEY") ?? "";
            if (string.IsNullOrEmpty(sendKey))
                return null;
            return $"https://sctapi.ft07.com/send/{sendKey}";
        }
    }

    // 组件引用
    private ChatBubble _bubble;

    // 数据
    private ReminderList _data = new ReminderList();
    private string _filePath;
    private float _checkTimer = 0f;

    // 纯提醒允许短暂写入故障或重启后的补发，不扩大任何工具的执行时窗。
    private const double PlainReminderGraceSeconds = 60;
    private bool _loadFailed;
    private bool _writeFailed;
    private bool _warnOnUpdate;
    private bool _startedInTestMode;
    private readonly Queue<(Reminder item, string text, int epoch)> _pendingBubbles =
        new Queue<(Reminder, string, int)>();

    // 公开事件
    public System.Action<Reminder> OnReminderDue;
    public System.Action<Reminder> OnReminderAdded;
    public System.Action<string> OnReminderDone;
    public System.Action<List<Reminder>> OnDataChanged;

    // ================================================================
    //  生命周期
    // ================================================================

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Debug.LogWarning("[ReminderManager] 检测到重复实例，销毁自身");
            Destroy(this);
            return;
        }
        _instance = this;
    }

    private void Start()
    {
        _startedInTestMode = ChatManager.IsTestMode;
        _filePath = Path.Combine(DataPathConfig.DataRoot, "reminders.json");
        _bubble = GetComponent<ChatBubble>();
        if (_bubble == null) _bubble = FindObjectOfType<ChatBubble>();

        Load();

        // 首次加载后刷新；后续变更统一由 NotifyDataChanged 刷新。
        UpdateTrayBadge();

        Debug.Log($"[ReminderManager] 已加载 {_data.reminders.Count} 条提醒，数据路径: {_filePath}");
    }

    /// <summary>更新托盘图标悬浮提示中的待办数量</summary>
    private void UpdateTrayBadge()
    {
        int pending = PendingCount;
        var tray = GetComponent<SystemTrayManager>();
        if (tray == null) tray = FindObjectOfType<SystemTrayManager>();
        if (tray != null)
        {
            string tip = pending > 0
                ? $"符玄桌面宠物 · {pending} 条待办提醒"
                : "符玄桌面宠物";
            tray.UpdateTooltip(tip);
        }
    }

    private void Update()
    {
        _checkTimer += Time.deltaTime;
        if (_checkTimer < checkInterval) return;
        _checkTimer = 0f;

        CheckDueReminders();
        if (_warnOnUpdate && _bubble != null)
        {
            _warnOnUpdate = false;
            _bubble.ShowMessage("卜算记事簿暂时无法保存，请检查提醒。", bubbleDuration, ChatBubble.MsgPriority.High);
        }
        if (_pendingBubbles.Count > 0) ShowNextReminderBubble(DateTime.Now);
    }

    private void OnApplicationQuit()
    {
        Save();
    }

    // ================================================================
    //  公开 CRUD
    // ================================================================

    // Both legacy panels show the same receipt and keep the draft on failure.
    internal bool TryAddFromPanel(string text, string time, out string message)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            message = "❌ 请输入内容";
            return false;
        }
        if (!TryResolveTime(time, out DateTime when, out message)) return false;
        bool added = AddReminder(text, when) != null;
        message = added ? $"✅ 已添加：{text}" : "❌ 记事簿保存失败，这次提醒没有设定";
        return added;
    }

    internal static bool TryResolveTime(string time, out DateTime when, out string error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(time))
            when = DateTime.Now.AddHours(1);
        else if (!DateTime.TryParse(time, out when))
            error = "❌ 请用 yyyy-MM-dd HH:mm 填写提醒时间";
        else if (when <= DateTime.Now)
            error = "❌ 这个时辰已经过去了，请重新确认提醒时间";
        return error == null;
    }

    /// <summary>新增一条提醒（可带到期动作）</summary>
    public Reminder AddReminder(string text, DateTime remindAt,
        string recurring = null, string priority = "normal", string source = "user",
        ReminderAction action = null)
    {
        var r = new Reminder
        {
            id = Guid.NewGuid().ToString("N"),
            text = text,
            createdAt = DateTime.Now.ToString("O"),
            remindAt = remindAt.ToString("O"),
            done = false,
            recurring = recurring,
            source = source,
            priority = priority,
            action = action
        };
        _data.reminders.Add(r);
        if (!Save())
        {
            _data.reminders.Remove(r);
            return null;
        }
        OnReminderAdded?.Invoke(r);
        NotifyDataChanged();
        string actionTag = action != null && !string.IsNullOrEmpty(action.type)
            ? $" [动作:{action.type}]" : "";
        Debug.Log($"[ReminderManager] 新增提醒: [{r.id}] {text} @ {remindAt:yyyy-MM-dd HH:mm}{actionTag}");
        return r;
    }

    /// <summary>标记提醒为已完成</summary>
    public bool MarkDone(string id)
    {
        var r = _data.reminders.Find(x => x.id == id);
        if (r == null || r.done) return false;
        r.done = true;
        if (!Save())
        {
            r.done = false;
            return false;
        }
        OnReminderDone?.Invoke(id);
        NotifyDataChanged();
        Debug.Log($"[ReminderManager] 标记完成: [{id}] {r.text}");
        return true;
    }

    /// <summary>删除提醒</summary>
    public bool DeleteReminder(string id)
    {
        return RemoveAndSave(r => r.id == id) > 0;
    }

    private int RemoveAndSave(Predicate<Reminder> match)
    {
        var before = new List<Reminder>(_data.reminders);
        int count = _data.reminders.RemoveAll(match);
        if (count == 0) return 0;
        if (!Save())
        {
            _data.reminders.Clear();
            _data.reminders.AddRange(before);
            return 0;
        }
        NotifyDataChanged();
        return count;
    }

    /// <summary>获取所有未完成的提醒（按时间升序）</summary>
    public List<Reminder> GetPendingReminders()
    {
        var list = _data.reminders.FindAll(r => !r.done);
        list.Sort((a, b) => string.Compare(a.remindAt, b.remindAt, StringComparison.Ordinal));
        return list;
    }

    /// <summary>获取所有提醒（含已完成的，按创建时间降序）</summary>
    public List<Reminder> GetAllReminders()
    {
        var list = new List<Reminder>(_data.reminders);
        list.Sort((a, b) => string.Compare(b.createdAt, a.createdAt, StringComparison.Ordinal));
        return list;
    }

    /// <summary>获取未完成提醒数量</summary>
    public int PendingCount => _data.reminders.FindAll(r => !r.done).Count;

    /// <summary>获取已完成的提醒（按完成时间降序）</summary>
    public List<Reminder> GetDoneReminders()
    {
        var list = _data.reminders.FindAll(r => r.done);
        list.Sort((a, b) => string.Compare(b.createdAt, a.createdAt, StringComparison.Ordinal));
        return list;
    }

    // ================================================================
    //  去重
    // ================================================================

    /// <summary>
    /// 检查是否有未完成提醒包含指定关键词（用于去重，避免服务器推送与用户手动设置重复）
    /// </summary>
    /// <param name="keyword">用于匹配的关键词，如课程名</param>
    /// <returns>存在匹配的未完成提醒返回 true</returns>
    public bool HasPendingReminderContaining(string keyword)
    {
        if (string.IsNullOrEmpty(keyword)) return false;
        return _data.reminders.Exists(r =>
            !r.done && r.text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    /// <summary>
    /// 删除所有包含指定关键词的未完成提醒（用于去重后替换）
    /// </summary>
    /// <param name="keyword">用于匹配的关键词</param>
    /// <returns>实际删除的条数</returns>
    public int DeletePendingRemindersContaining(string keyword)
    {
        if (string.IsNullOrEmpty(keyword)) return 0;
        return RemoveAndSave(r =>
            !r.done && r.text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    /// <summary>获取待办列表的格式化文本（供 AI 读取）</summary>
    public string GetPendingText()
    {
        if (_loadFailed) return "❌ 记事簿读取失败，无法确认待办事项";
        var pending = GetPendingReminders();
        if (pending.Count == 0) return "暂无待办事项";
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in _data.reminders)
        {
            string prefix = r.id.Substring(0, Math.Min(6, r.id.Length));
            if (!prefixes.Add(prefix)) ambiguous.Add(prefix);
        }
        var lines = new List<string>();
        foreach (var r in pending)
        {
            if (DateTime.TryParse(r.remindAt, out var dt))
            {
                string timeStr = dt.ToString("MM-dd HH:mm");
                string recurringTag = r.recurring == "daily" ? " [每日]" :
                                      r.recurring == "weekday" ? " [工作日]" :
                                      r.recurring == "weekly" ? " [每周]" : "";
                string actionTag = HasAction(r) ? " [⚡到时执行动作]" : "";
                string prefix = r.id.Substring(0, Math.Min(6, r.id.Length));
                string displayId = ambiguous.Contains(prefix) ? r.id : prefix;
                lines.Add($"  • [{displayId}] {timeStr} {r.text}{recurringTag}{actionTag}");
            }
        }
        return $"你共有 {pending.Count} 项待办：\n" + string.Join("\n", lines);
    }

    // ================================================================
    //  到期检查
    // ================================================================

    private void CheckDueReminders()
    {
        ProcessDueReminders(DateTime.Now, TriggerReminder);
    }

    // Commit the occurrence before notifying. A restart must never replay a sent reminder.
    private void ProcessDueReminders(DateTime now, Action<Reminder> deliver)
    {
        var missed = new List<Reminder>();
        foreach (var r in _data.reminders.FindAll(r => !r.done))
        {
            if (!DateTime.TryParse(r.remindAt, out var dt)) continue;
            double diff = (now - dt).TotalSeconds;
            if (diff < -preTriggerSeconds) continue;
            bool once = string.IsNullOrEmpty(r.recurring);
            double window = checkInterval + 1f;
            if (once && !HasAction(r)) window = Math.Max(window, PlainReminderGraceSeconds);

            // A previous callback in this same tick may already have cancelled the next item.
            if (r.done || !_data.reminders.Contains(r)) continue;
            if (diff <= window)
                CompleteReminderOccurrence(r, deliver);
            else if (once)
                missed.Add(r);
        }

        missed.RemoveAll(r => r.done || !_data.reminders.Contains(r));
        if (missed.Count == 0) return;
        foreach (var r in missed) r.done = true;
        if (!Save())
        {
            foreach (var r in missed) r.done = false;
            return;
        }
        foreach (var r in missed) OnReminderDone?.Invoke(r.id);
        NotifyDataChanged();
    }

    // ShowMessage silently drops lower priorities. Retry only the visual, never
    // the occurrence, OS/phone notification, tool invocation or OnReminderDue.
    private void ShowNextReminderBubble(DateTime now)
    {
        while (_pendingBubbles.Count > 0)
        {
            var next = _pendingBubbles.Peek();
            if (_bubble == null || !next.item.done || !_data.reminders.Contains(next.item)
                || next.epoch != CharacterPackLoader.Shared.CharacterEpoch
                || !DateTime.TryParse(next.item.remindAt, out var due)
                || (now - due).TotalSeconds > PlainReminderGraceSeconds)
            {
                _pendingBubbles.Dequeue();
                continue;
            }
            if (ToolConfirmManager.HasPending || _bubble.IsShowing) return;
            _pendingBubbles.Dequeue();
            _bubble.ShowMessage(next.text, bubbleDuration, ChatBubble.MsgPriority.Normal);
            return;
        }
    }

    private void TriggerReminder(Reminder r)
    {
        // 1. 角色头顶气泡
        string msg = FormatReminderMessage(r);
        if (_bubble != null)
        {
            if (r.done && string.IsNullOrEmpty(r.recurring) && !HasAction(r))
                _pendingBubbles.Enqueue((r, msg, CharacterPackLoader.Shared.CharacterEpoch));
            else
                _bubble.ShowMessage(msg, bubbleDuration, ChatBubble.MsgPriority.Normal);
        }

        // Isolated runs still exercise the in-process bubble. Neither a Windows
        // toast nor a phone push is confined to the test account or desktop.
        if (!_startedInTestMode && !ChatManager.IsTestMode)
        {
            ShowSystemNotification("符玄 · 卜算提醒", r.text);
            PushToServerChan("符玄 · 卜算提醒", r.text);
        }

        // 3.5 ★ P2 定时动作：有 action → 异步执行（危险工具需确认，见 ExecuteReminderAction）
        if (HasAction(r))
        {
            StartCoroutine(ExecuteReminderAction(r));
        }

        // 4. 触发事件
        OnReminderDue?.Invoke(r);
        Debug.Log($"[ReminderManager] 触发提醒: {r.text}");
    }

    private void CompleteReminderOccurrence(Reminder r, Action<Reminder> deliver)
    {
        string originalTime = r.remindAt;
        if (r.recurring == "daily")
        {
            r.remindAt = dtTomorrow(r.remindAt);
        }
        else if (r.recurring == "weekday")
        {
            // 跳到下一个工作日
            var next = DateTime.Now.AddDays(1);
            while (next.DayOfWeek == DayOfWeek.Saturday || next.DayOfWeek == DayOfWeek.Sunday)
                next = next.AddDays(1);
            r.remindAt = next.Date.Add(DateTime.Parse(r.remindAt).TimeOfDay).ToString("O");
        }
        else if (r.recurring == "weekly")
        {
            r.remindAt = DateTime.Parse(r.remindAt).AddDays(7).ToString("O");
        }
        else
        {
            r.done = true;
        }

        if (!Save())
        {
            r.remindAt = originalTime;
            r.done = false;
            return;
        }

        try
        {
            deliver(r);
        }
        finally
        {
            if (r.done) OnReminderDone?.Invoke(r.id);
            NotifyDataChanged();
        }
    }

    private string dtTomorrow(string remindAt)
    {
        if (DateTime.TryParse(remindAt, out var dt))
            return dt.AddDays(1).ToString("O");
        return remindAt;
    }

    /// <summary>根据优先级和来源生成角色风格的消息</summary>
    private string FormatReminderMessage(Reminder r)
    {
        string prefix = "";
        if (r.priority == "high") prefix = "⚠️ ";
        else if (r.priority == "low") prefix = "☕ ";

        string[] templates = new string[]
        {
            $"{prefix}本座算了一卦，你该「{r.text}」了！",
            $"{prefix}卜象显示——{r.text}，时辰已到。",
            $"{prefix}记得{r.text}哦，别让本座催第二次~",
        };

        if (r.recurring == "daily")
        {
            templates = new string[]
            {
                $"{prefix}每日提醒：{r.text}，该动身了~",
                $"{prefix}又到这个时辰了，{r.text}！",
            };
        }

        return templates[UnityEngine.Random.Range(0, templates.Length)];
    }

    // ================================================================
    //  P2 定时动作执行
    // ================================================================

    /// <summary>判断提醒是否带有效动作（兼容旧数据：action 为 null 或空对象时视为纯提醒）</summary>
    public static bool HasAction(Reminder r)
    {
        return r != null && r.action != null && !string.IsNullOrEmpty(r.action.type);
    }

    // 只执行刚刚送审的不可变参数。审批被抢占、换角或删除提醒后均不得续做。
    private IEnumerator ExecuteReminderAction(Reminder r)
    {
        var action = r.action;
        if (!action.TryResolve(out string tool, out string arguments))
        {
            FinishAction(r, "❌ 定时动作无效，未执行", false);
            yield break;
        }
        if (ServiceAuthority != null && !ServiceAuthority.SelectsReminder(tool))
        {
            FinishAction(r, "当前配置未启用这项定时动作，未执行。", false);
            yield break;
        }
        var owner = CompanionOwnership.Capture();
        if (tool == "openclaw_task" && ApiClient.ShouldBlockCloudPublic())
        {
            FinishAction(r, "⏭️ 当前模式不允许外包，未执行", false);
            yield break;
        }
        if (ToolRegistry.IsDangerous(tool))
        {
            bool confirmed = false;
            yield return StartCoroutine(ConfirmReminderAction(r, tool, arguments, ok => confirmed = ok));
            if (!owner.Current || !ReferenceEquals(action, r.action) || !_data.reminders.Contains(r)) yield break;
            if (!confirmed)
            {
                FinishAction(r, "⏭️ 定时动作未获确认，未执行", false);
                yield break;
            }
            // A selector can withdraw an action while the approval UI is open.
            if (ServiceAuthority != null && !ServiceAuthority.SelectsReminder(tool))
            {
                FinishAction(r, "定时动作权限已变更，未执行。", false);
                yield break;
            }
        }

        string result = null;
        yield return StartCoroutine(ExecuteLocalTool(tool, arguments, res => result = res));
        if (!owner.Current || !ReferenceEquals(action, r.action) || !_data.reminders.Contains(r)) yield break;
        FinishAction(r, result ?? "❌ 工具无返回结果", true);
    }

    private IEnumerator ConfirmReminderAction(Reminder r, string tool, string arguments, Action<bool> onResult)
    {
        string description = ToolRegistry.GetDangerDescription(tool);
        // 已有确认请求在排队（如用户聊天中正触发危险工具）→ 本次跳过，不抢占
        if (ToolConfirmManager.HasPending || BridgeRuntime.Instance?.ActiveTurn != null)
        {
            // 定时任务没有对话轮次，不得借用另一条消息的审批。
            Debug.LogWarning("[ReminderManager] 已有请求在处理，定时动作未执行");
            onResult(false);
            yield break;
        }

        bool confirmed = false;
        var confirmBubble = _bubble != null ? _bubble : FindObjectOfType<ChatBubble>();
        if (confirmBubble == null || !confirmBubble.isActiveAndEnabled)
        {
            onResult(false);
            yield break;
        }
        // Use the same immutable payload as execution. The reminder title alone
        // can differ from the actual request sent to the external assistant.
        string preview = r.action.type == "openclaw_task"
            ? $"{ToolHelpers.JsonRead(arguments, "mode")} · {ToolHelpers.JsonRead(arguments, "task")}"
            : r.text;
        preview = (preview ?? "").Replace('<', '＜').Replace('>', '＞').Replace('\r', ' ').Replace('\n', ' ');
        string prompt = $"⚠️ 定时动作「{tool}」{description}。\n「{preview}」\n点一下本座允许，按 ESC 拒绝。";
        confirmBubble.ShowMessage(prompt, 60f, ChatBubble.MsgPriority.High);
        if (confirmBubble.CurrentText != prompt)
        {
            onResult(false);
            yield break;
        }

        yield return ToolConfirmManager.WaitForDecision(tool, arguments, description,
            ok => confirmed = ok);

        Debug.Log($"[ReminderManager] 定时动作确认结果: {(confirmed ? "允许" : "拒绝")}");
        onResult(confirmed);
    }

    /// <summary>执行本地工具（同步/异步统一入口）</summary>
    private IEnumerator ExecuteLocalTool(string toolName, string argsJson, Action<string> onResult)
    {
        ToolRegistry.Initialize();
        if (ToolRegistry.IsAsync(toolName))
        {
            string result = null;
            yield return ToolRegistry.ExecuteAsync(toolName, argsJson ?? "{}", res => result = res);
            onResult(result ?? "❌ 工具无返回结果");
        }
        else if (ToolRegistry.HasTool(toolName))
        {
            onResult(ToolRegistry.Execute(toolName, argsJson ?? "{}"));
        }
        else
        {
            onResult($"❌ 不识此术：「{toolName}」");
        }
    }

    /// <summary>记录动作执行结果并通知用户</summary>
    private void FinishAction(Reminder r, string result, bool executed)
    {
        if (r.action == null) return;
        string previousResult = r.action.result;
        string previousRunAt = r.action.lastRunAt;
        r.action.result = result;
        r.action.lastRunAt = DateTime.Now.ToString("O");
        if (Save())
            NotifyDataChanged();
        else
        {
            r.action.result = previousResult;
            r.action.lastRunAt = previousRunAt;
        }

        string prefix = !executed || string.IsNullOrWhiteSpace(result) || result.StartsWith("❌") ? "⚠️" : "📌";
        if (_bubble != null)
        {
            _bubble.ShowMessage($"{prefix} 定时动作「{r.text}」结果：{Truncate(result, 60)}",
                bubbleDuration, ChatBubble.MsgPriority.Normal);
        }
        FxRuntime.Report("tools", executed ? "schedule-returned" : "schedule-not-run");
    }

    /// <summary>截断过长的结果文本（气泡展示用）</summary>
    private static string Truncate(string s, int maxLen)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return s.Length <= maxLen ? s : s.Substring(0, maxLen) + "…";
    }

    // ================================================================
    //  持久化
    // ================================================================

    private bool Save()
    {
        if (_loadFailed) return false;
        try
        {
            string json = JsonUtility.ToJson(_data, true);
            AtomicFileWriter.WriteAllText(_filePath, json, new System.Text.UTF8Encoding(false));
            _writeFailed = false;
            _warnOnUpdate = false;
            return true;
        }
        catch (Exception)
        {
            // Polling retries should not flood logs or cover the desktop in bubbles.
            if (!_writeFailed)
            {
                _writeFailed = true;
                Debug.LogWarning("[ReminderManager] 保存失败，未提交此次变更。");
                _warnOnUpdate = true;
            }
            return false;
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                string json = File.ReadAllText(_filePath);
                var loaded = JsonUtility.FromJson<ReminderList>(json);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                if (loaded?.reminders == null || loaded.reminders.Exists(r =>
                    r == null || string.IsNullOrEmpty(r.id) || !ids.Add(r.id)))
                    throw new InvalidDataException();
                _data = loaded;
            }
            _loadFailed = false;
        }
        catch (Exception)
        {
            _loadFailed = true;
            Debug.LogWarning("[ReminderManager] 加载失败，暂停写入以保护原记录。");
            return;
        }

        // 兜底清理：过期超过 1 天的一次性提醒（正常应触发即删，此逻辑防异常残留）
        try
        {
            int cleaned = _data.reminders.RemoveAll(r =>
                string.IsNullOrEmpty(r.recurring)
                && DateTime.TryParse(r.remindAt, out var dt)
                && (DateTime.Now - dt).TotalDays > 1);
            if (cleaned > 0)
                Debug.Log($"[ReminderManager] 加载时兜底清理了 {cleaned} 条过期一次性提醒");
        }
        catch
        {
            // 清理异常不影响主流程
        }
    }

    private void NotifyDataChanged()
    {
        UpdateTrayBadge();
        OnDataChanged?.Invoke(_data.reminders);
    }

    // ================================================================
    //  Server酱³ 手机推送
    // ================================================================

    /// <summary>通过 Server酱³ 向手机推送提醒</summary>
    private void PushToServerChan(string title, string message)
    {
        string url = ServerChanUrl;
        if (string.IsNullOrEmpty(url)) return;

        try
        {
            url = $"{url}?title={UriEscape(title)}&desp={UriEscape(message)}";
            var req = new System.Net.Http.HttpClient();
            req.Timeout = TimeSpan.FromSeconds(5);
            req.GetAsync(url).ContinueWith(t =>
            {
                if (t.IsFaulted)
                    Debug.LogWarning($"[ReminderManager] Server酱³ 推送失败: {t.Exception?.InnerException?.Message}");
                else if (t.IsCompletedSuccessfully)
                    Debug.Log($"[ReminderManager] Server酱³ 推送成功: {title}");
            });
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ReminderManager] Server酱³ 推送异常: {e.Message}");
        }
    }

    private static string UriEscape(string s) => System.Uri.EscapeDataString(s ?? "");

    // ================================================================
    //  系统通知
    // ================================================================

    private static void ShowSystemNotification(string title, string message)
    {
        try
        {
            // ★ 注入面修复：标题/消息不拼进脚本（原实现 \" 转义在 PowerShell 中无效，
            //   且内容可直接拼入 -Command 字符串形成注入），改为环境变量传递——
            //   脚本内只读 $env:，用户内容无论含什么字符都无法执行代码
            const string ENV_TITLE = "FX_NOTIF_TITLE";
            const string ENV_MSG = "FX_NOTIF_MSG";
            System.Environment.SetEnvironmentVariable(ENV_TITLE, title ?? "");
            System.Environment.SetEnvironmentVariable(ENV_MSG, message ?? "");

            string script =
                "[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] > $null\n" +
                "$template = [Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)\n" +
                "$textNodes = $template.GetElementsByTagName('text')\n" +
                "$textNodes.Item(0).AppendChild($template.CreateTextNode($env:" + ENV_TITLE + ")) > $null\n" +
                "$textNodes.Item(1).AppendChild($template.CreateTextNode($env:" + ENV_MSG + ")) > $null\n" +
                "$toast = [Windows.UI.Notifications.ToastNotification]::new($template)\n" +
                "[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('符玄').Show($toast)";

            // 脚本内不含双引号与用户内容 → 手工加双引号包裹参数是安全的
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell",
                "-NoProfile -Command \"" + script + "\"")
            { UseShellExecute = false, CreateNoWindow = true });
        }
        catch
        {
            // 系统通知不可用时（如 Windows 版本不支持），静默忽略
        }
    }
}
