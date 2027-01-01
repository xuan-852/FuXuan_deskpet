using System;
using Section = FxServicePolicies.Section;

/// <summary>
/// ChatManager 的上下文构建层。
/// 组装记忆、人格、知识库及工具能力说明；不注入被动桌面内容。
/// </summary>
public partial class ChatManager
{
    internal FxServiceAuthority51 ServiceAuthority;
    internal FxServicePolicies.ContextFilter ContextFilter = FxServicePolicies.Include;

    // Evaluate before retrieval. An excluded section cannot change access counts
    // or make a background lookup while preparing the prompt.
    private bool UsesContext(Section section)
    {
        if (ServiceAuthority != null)
            return ServiceAuthority.AllowsContext(section, LocalLLMClient.BaseUrl);
        try { return ContextFilter(section); }
        catch (Exception)
        {
            FxRuntime.Report("chat-context", "failed");
            return false;
        }
    }

    /// <summary>构建最终 SystemPrompt（相关记忆 + 能力说明）</summary>
    private string BuildSystemPrompt()
    {
        string userQueryForCard = "";
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            if (_history[i].role == "user")
            {
                userQueryForCard = _history[i].content ?? "";
                break;
            }
        }

        string prompt;
        if (string.Equals(CharacterCardLoader.ActivePackId, CharacterPackLoader.DefaultPackId, StringComparison.OrdinalIgnoreCase))
        {
            prompt = _systemPromptTemplate ?? _defaultFuXuanSystemPrompt;
        }
        else
        {
            var sb = new System.Text.StringBuilder(1024);
            sb.AppendLine(CharacterCardLoader.CorePrompt);
            sb.AppendLine();
            sb.AppendLine(CharacterCardLoader.BuildLocalOutputContract());
            string examples = CharacterCardLoader.BuildExamples(userQueryForCard);
            if (!string.IsNullOrEmpty(examples))
            {
                sb.AppendLine();
                sb.AppendLine(examples);
            }
            string lore = CharacterCardLoader.BuildTriggeredLore(userQueryForCard, UsesContext(Section.Summary) ? _historySummary : "");
            if (!string.IsNullOrEmpty(lore))
            {
                sb.AppendLine();
                sb.AppendLine(lore);
            }
            if (!string.IsNullOrWhiteSpace(CharacterCardLoader.PostHistoryPrompt))
            {
                sb.AppendLine();
                sb.AppendLine(CharacterCardLoader.PostHistoryPrompt);
            }
            prompt = sb.ToString();
        }

        // 记忆治理：当前用户问题已在 BuildRequestBody 前写入历史，作为检索 query。
        // 这样长期记忆按问题相关性选择，而不是每轮固定注入同一批 Top-N。
        string memoryQuery = "";
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            if (_history[i].role == "user")
            {
                memoryQuery = _history[i].content ?? "";
                break;
            }
        }

        // 注入长期记忆
        if (UsesContext(Section.Memory) && ConversationMemory != null)
        {
            string memories = PromptContextBudget.TrimSection(
                ConversationMemory.GetFormattedMemories(memoryQuery), PromptContextBudget.MemoryChars, "长期记忆");
            if (!string.IsNullOrEmpty(memories))
                prompt += "\n" + memories;
        }

        // ★ 注入人格特质与关系
        if (UsesContext(Section.Personality) && ConversationPersonality != null)
        {
            string personality = PromptContextBudget.TrimSection(
                ConversationPersonality.FormatForPrompt(), PromptContextBudget.PersonalityChars, "人格关系");
            if (!string.IsNullOrEmpty(personality))
                prompt += "\n" + personality;
        }

        // ★ P4.2: 注入主人偏好摘要（心之所向）
        if (UsesContext(Section.Preferences) && ConversationPreferences != null)
        {
            string preferences = PromptContextBudget.TrimSection(
                ConversationPreferences.FormatForPrompt(), PromptContextBudget.PreferenceChars, "主人偏好");
            if (!string.IsNullOrEmpty(preferences))
                prompt += "\n" + preferences;
        }

        // ★ 注入知识库上下文（藏书阁检索结果缓存）
        if (UsesContext(Section.Knowledge) && ConversationKnowledge != null && !string.IsNullOrEmpty(_cachedKnowledgeContext))
        {
            prompt += "\n" + PromptContextBudget.TrimSection(
                _cachedKnowledgeContext, PromptContextBudget.KnowledgeChars, "知识库");
        }

        // 被动桌面内容不进入对话。活动类别仅供用户明确开启后的本地模式判断。

        // ★ 注入身体参数知识（让 AI 了解如何控制自己的 Live2D 身体）
        prompt += PromptContextBudget.TrimSection(
            InjectParameterKnowledge(), PromptContextBudget.ParameterKnowledgeChars, "身体参数知识");

        // ★ 注入闭环演武能力（让 AI 知道演武后可自评自省）
        prompt += InjectClosedLoopCapability();

        // ★ T7: 注入多步并行施法能力（Speculative Multi-Action — 减少 LLM 往返）
        prompt += InjectMultiActionCapability();

        // ★ 注入演武心经经验（过往最佳动作参数参考）
        if (UsesContext(Section.Motion) && ConversationMotionMemory != null)
        {
            string motionMemories = PromptContextBudget.TrimSection(
                ConversationMotionMemory.GetFormattedMemories(), PromptContextBudget.MotionMemoryChars, "演武心经");
            if (!string.IsNullOrEmpty(motionMemories))
                prompt += "\n" + motionMemories;
        }

        // 任务轨迹只用于本机检索。授权当前任务不代表允许向模型提供历史委托。

        // ★ P5.3: 注入太卜阵法图·任务模板清单（openclaw_task 的 template 参数可省 token）
        if (UsesContext(Section.Templates) && ConversationTemplates != null)
        {
            string templates = PromptContextBudget.TrimSection(
                ConversationTemplates.FormatForPrompt(), PromptContextBudget.TemplateChars, "任务模板");
            if (!string.IsNullOrEmpty(templates))
                prompt += templates;
        }

        // ★ 当前时刻追加到末尾（保持静态前缀不变 → 命中 DeepSeek 上下文缓存）
        prompt += "\n\n【当前时刻】" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") +
                  "（主人电脑的本地时间。用法阵术式填入时辰时，务必以此刻为准推算。）";

#if UNITY_EDITOR || FX_DAILY
        var m3Soul = ConversationActor;
        if (ServiceAuthority == null && m3Soul != null && m3Soul.SoulBridgeEnabled)
            prompt += "\n" + m3Soul.SoulPromptContextBlock();
#endif
        return prompt;
    }
}
