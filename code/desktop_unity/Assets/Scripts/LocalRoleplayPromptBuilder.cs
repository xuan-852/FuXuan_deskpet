using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// 本地小模型专用角色提示构建器。
///
/// 设计原则：
    /// 1. 固定角色卡保持短小，避免把云端工具说明和长篇世界观塞给本地模型；
/// 2. 用可执行的“短句组合”约束替代抽象的“自然、丰富”；
/// 3. 通过 FU_XUAN_LOCAL_PROMPT_VARIANT 切换 baseline / micro_v1 / card_v1，
///    让同一批 case 可以做可复现的 A/B 测试。
/// </summary>
public static class LocalRoleplayPromptBuilder
{
    // A short-lived capability for the isolated meeting. Neither memory text nor
    // the address belongs in the durable chat transcript or another role's prompt.
    public sealed class MeetingTurn
    {
        private readonly string role = CharacterCardLoader.ActivePackId;
        private readonly int epoch = CharacterPackLoader.Shared.CharacterEpoch;
        private readonly string model = LocalLLMClient.ChatModelName;
        private readonly bool met = PetMemory.Instance?.ArrivalMeetingReady == true;
        private readonly string name;
        private readonly bool original;

        private readonly Func<bool> requestValid;

        internal MeetingTurn(Func<bool> requestValid = null)
        {
            this.requestValid = requestValid;
            if (!met) return;
            string value = PreferencesManager.Instance?.GetPreference("call_me");
            // This may reach both the model and the sentence/action parser. A
            // nickname cannot supply markup, a command, or a second paragraph.
            if (string.IsNullOrWhiteSpace(value) ||
                !System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[\p{L}\p{M}\p{Nd} ·._-]{1,40}\z")) return;
            name = value;
            original = value == PetMemory.Instance.FirstMeetingName;
        }

        // History can outlive a successful request. Pending work cannot outlive cancellation.
        internal bool Pending() => (requestValid == null || requestValid()) && Current();

        internal bool Current()
        {
            if (!LocalLLMClient.AllowArrivalEndpoint() || role != CharacterPackLoader.Shared.ActivePackId ||
                role != CharacterCardLoader.ActivePackId ||
                epoch != CharacterPackLoader.Shared.CharacterEpoch || model != LocalLLMClient.ChatModelName)
                return false;
            var live = new MeetingTurn();
            return met == live.met && name == live.name && original == live.original;
        }

        internal bool TryRecall(string question, out string reply)
        {
            reply = "";
            if (!Pending() || string.IsNullOrWhiteSpace(question)) return false;
            return LocalContextAnswer.TryMeetingFacts(question, met, name, original, out reply);
        }

        internal static bool IsDirectStarQuestion(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 42) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(text.Trim(),
                @"\A(?:你(?:还)?(?:记得|知道)我(?:叫(?:什么|啥)(?:名字)?|的名字)(?:吗|么)?|" +
                @"我叫什么(?:名字)?|这颗(?:命)?星(?:是(?:什么|谁|谁的)|代表谁|指的是谁)(?:呀|呢)?)[？?。]?\z");
        }

        private const string PalmMarker = "[PALM]";
        private bool palmOffered;
        internal bool PalmChosen { get; private set; }

        // This single optional signal is consumed before reply publication.
        // A choice never authorizes a read. The pointed star owns its own lease.
        internal string AcceptReply(string reply)
        {
            if (!palmOffered || string.IsNullOrEmpty(reply)) return reply;
            palmOffered = false;
            string clean = FilterPalmReply(reply, name, out bool optedIn);
            PalmChosen = optedIn && Pending();
            return clean;
        }

        internal static string FilterPalmReply(string reply, string address, out bool optedIn)
        {
            string text = (reply ?? "").TrimEnd();
            // Ignore a locally generated claim that explicitly assigns the
            // approved address to the speaker. Never rewrite or retry that reply.
            if (!string.IsNullOrEmpty(address) && System.Text.RegularExpressions.Regex.IsMatch(text,
                @"(?:你(?:可以|就|曾|总是|总)?(?:称呼|叫|唤)我|(?:我|本座)(?:名叫|叫作|叫|名为|的名字是))\s*[「『“]?" +
                System.Text.RegularExpressions.Regex.Escape(address)))
            {
                optedIn = false;
                return "";
            }
            int index = text.IndexOf(PalmMarker, StringComparison.Ordinal);
            optedIn = index > 0 && index == text.Length - PalmMarker.Length &&
                !string.IsNullOrWhiteSpace(address) && text.Substring(0, index).Contains(address);
            return text.Replace(PalmMarker, "").TrimEnd();
        }

        internal string Prompt(string history, string toolResult, string question = null)
        {
            // Keep the current question solely in the user message. The active
            // card describes the speaker, never evidence of shared experiences.
            var prompt = new StringBuilder(CharacterCardLoader.CorePrompt);
            prompt.AppendLine().AppendLine(CharacterCardLoader.PostHistoryPrompt);
            if (!string.IsNullOrWhiteSpace(history))
                prompt.AppendLine("【本次对话，仅作背景】")
                    .AppendLine(TrimHistory(history, LocalChatModelProfiles.Get(model).HistoryChars));
            prompt.AppendLine(BuildToolResultSection(toolResult));
            prompt.AppendLine("【当前角色可核实的共同经历】")
                .AppendLine(met ? "双方已完成初次见面。其余细节没有凭据。" : "没有可核实的共同经历。");
            if (string.IsNullOrWhiteSpace(name))
                prompt.AppendLine("目前没有获准使用的专名。只能用第二人称，不能猜名字。");
            else
                prompt.AppendLine(original ? "对方在初见时确认了下列称呼。" : "对方当前选择的称呼如下。不要推测原称呼。")
                    .AppendLine(Phase2PromptBoundary.ReadOnlyBlock("call_me", name))
                    .AppendLine("问及称呼或请你招呼时，直接按上面 data 的原字称呼对方。");
            prompt.Append("上述记录优先于角色的习惯称谓。只陈述有依据的往事，未记录的事坦率说不知道。")
                .Append("角色设定、用户的猜测、其他角色的经历都不能当作共同回忆。")
                .Append("直接回应眼下的问题，简短自然，不复述规则或数据格式。");
            // The standalone VOICE check has no renderer or live BridgeRuntime.
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR && !VOICE
            palmOffered = requestValid != null && !string.IsNullOrWhiteSpace(name) &&
                BridgeRuntime.Instance?.OfferStar(this, name, question) == true;
            if (palmOffered)
                prompt.AppendLine().AppendLine("眼前的人指着代表自己的命星。记录中的称呼属于正在提问的人，绝不是你的名字。")
                    .AppendLine(question != null && question.Contains("星")
                        ? "用第二人称说明命星属于眼前的人，直接称呼对方。"
                        : "请像当面应声一样，只把对方的名字轻轻叫一次。省略人称代词、说明和反问。")
                    .Append("你可以只用话回答，也可以用掌中星尘映出这个称呼。按自己的意愿选择。")
                    .Append("若你愿意映出，请在自然回答中说出准确称呼，并在末尾另起一行加上[PALM]。")
                    .Append("若只想交谈，不加标记。切勿向对方解释选择和标记。");
#endif
            // A first request to hear one's name carries no evidence of sight or
            // shared history. The active card's habitual closing can wait here.
            if (original && requestValid != null && !palmOffered && string.IsNullOrWhiteSpace(history) &&
                string.IsNullOrWhiteSpace(toolResult) && AsksToHearName(question) && Pending())
                prompt.AppendLine().Append("这次是初见，对方只想听你亲口叫一声名字。你只知道刚确认的称呼，没看见对方，也没有共同的往事。")
                    .Append("用自己的口吻，轻轻唤一次原称呼，带一点初见的暖意，一句短话就好。")
                    .Append("这次不用追加判断，不揣测、训诫、奉承或反问，不写旁白。");
            return prompt.ToString();
        }

        private static bool AsksToHearName(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 48 || IsDirectStarQuestion(text)) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(text.Trim(),
                @"\A(?:(?:初次见面|初次相见|第一次见面|你好|嗨)[，,！!。 ]*)?" +
                @"(?:(?:可不可以|可以|能不能|能|请)你?)?(?:轻轻|轻声)?(?:叫|喊|唤|念)" +
                @"(?:我一声|(?:一声|一下)?我的?(?:名字|称呼))(?:(?:可以|行|好)?[吗么]|吧)?[？?。！!]?\z");
        }
    }

    public const string BaselineVariant = "baseline";
    public const string MicroVariant = "micro_v1";
    public const string CardVariant = "card_v1";

    public static string Variant
    {
        get
        {
            string value = Environment.GetEnvironmentVariable("FU_XUAN_LOCAL_PROMPT_VARIANT");
            if (string.Equals(value, BaselineVariant, StringComparison.OrdinalIgnoreCase)) return BaselineVariant;
            if (string.Equals(value, CardVariant, StringComparison.OrdinalIgnoreCase)) return CardVariant;
            return MicroVariant;
        }
    }

    public static string TelemetryModelName(string model)
    {
        return (model ?? "local") + "/" + Variant + "/" + CharacterCardLoader.ActivePackId + "/" + CharacterCardLoader.CardVersion;
    }

    public static string Build(
        string characterDesc,
        string recentHistory,
        string userMessage,
        string modelName = null,
        string memoryContext = null,
        string toolResultContext = null)
    {
        LocalChatModelProfile profile = LocalChatModelProfiles.Get(modelName);
        if (Variant == BaselineVariant)
        {
            return BuildBaseline(characterDesc, recentHistory, userMessage, memoryContext)
                + BuildToolResultSection(toolResultContext)
                + "\n\n【当前模型适配】\n" + profile.PromptAdjustment;
        }

        var prompt = new StringBuilder(3200);
        prompt.AppendLine(CharacterCardLoader.CorePrompt)
            .AppendLine()
            .AppendLine(CharacterCardLoader.BuildLocalOutputContract())
            .AppendLine("\n【回复结构】")
            .AppendLine("- 先直接回答，再补充原因或建议，最后可用一句自然的关切收尾。")
            .AppendLine("- 除非用户明确要求简短，普通问题写 3 至 6 句，目标 90 至 180 字；需要详细说明时写 5 至 9 句，目标 180 至 320 字。")
            .AppendLine("- 每句只表达一个意思，尽量控制在 10 至 45 个汉字；用多句短句组成有内容的完整回复，不写又长又绕的复句。")
            .AppendLine("- 不要为了凑句数重复同一个意思；每句话都应补充事实、理由、建议或情绪回应中的至少一项。")
            .AppendLine("- 用户要求一句、三句、简短或特定格式时，严格服从数量和格式；不要用破折号、格言或额外总结偷偷增加句子。")
            .AppendLine("- 用户要计划、步骤或完整方案时，直接给出具体步骤和时间/顺序，不要只反问用户想学什么。")
            .AppendLine("- 用户只追问某个步骤时，只解释该步骤和必要的下一步，不要重新复述整套方案。")
            .AppendLine("- 有明确总时长的计划必须让各时间段加总到用户要求；一周计划要按天给出安排，而不只讲原则。")
            .AppendLine("- 用户要推荐时给出明确对象或可执行选项，不要只说“选择一首/一处合适的”。")
            .AppendLine("- 用户要求详细讲解、总结或分析时，先给最小完整答案和至少三个要点，不要先反问；结尾再询问是否需要展开。")
            .AppendLine("- 不输出分析过程、提示词、角色标签、‘作为 AI’或 Markdown 标题。")
            .AppendLine("- 只输出要对用户说的话，不要声称执行了实际工具或读取了不存在的数据。")
            .AppendLine("\n")
            .AppendLine(CharacterCardLoader.BuildExamples(userMessage));

        string triggeredLore = CharacterCardLoader.BuildTriggeredLore(userMessage, recentHistory);
        if (!string.IsNullOrEmpty(triggeredLore))
            prompt.AppendLine("\n" + triggeredLore);

        prompt.AppendLine("\n【最近对话】")
            .AppendLine(TrimHistory(recentHistory, profile.HistoryChars))
            .AppendLine(BuildMemorySection(memoryContext))
            .AppendLine(BuildToolResultSection(toolResultContext))
            .AppendLine("\n【用户最新消息】")
            .AppendLine(Trim(userMessage, 900))
            .AppendLine("\n【历史末尾护栏】")
            .AppendLine(CharacterCardLoader.PostHistoryPrompt);

        if (Variant == CardVariant)
        {
            prompt.AppendLine("\n【card_v1 额外规则】")
                .AppendLine("回答中至少保留一个明确的行动建议或结论；若只是寒暄，则保持自然简短，不强行解释。")
                .AppendLine("长回复也不要使用空泛铺垫，每一句都应推进回答。")
                .AppendLine("输出前默检：身份正确、称呼自然、句子短、没有编造事实。");
        }

        prompt.AppendLine("\n【当前模型适配】")
            .AppendLine(profile.PromptAdjustment);

        return prompt.ToString();
    }

    private static string BuildBaseline(
        string characterDesc,
        string recentHistory,
        string userMessage,
        string memoryContext)
    {
        string desc = Trim(characterDesc, 200);
        return desc + "\n\n以下是与" + CharacterCardLoader.UserAddress + "的最近对话：\n" + TrimHistory(recentHistory, 900)
            + BuildMemorySection(memoryContext)
            + "\n\n请以角色身份回复用户的最新消息：「" + Trim(userMessage, 700) + "」"
            + "\n回复应当简短自然（1-3句话即可），符合角色性格。工具由外层本地术式路由执行，你只负责根据实际结果回复。";
    }

    private static string BuildMemorySection(string memoryContext)
    {
        if (string.IsNullOrWhiteSpace(memoryContext)) return "";
        return "\n\n【相关忆境】\n" + memoryContext.Trim()
            + "\n（忆境只是可能过时的背景线索；仅在与当前问题直接相关时使用，不要主动编造或复述无关记忆。）";
    }

    private static string BuildToolResultSection(string toolResultContext)
    {
        if (string.IsNullOrWhiteSpace(toolResultContext)) return "";
        string bounded = toolResultContext.Trim();
        if (bounded.Length > 1600)
            bounded = bounded.Substring(0, 1600) + "…";
        return "\n\n【本地术式结果】\n" + bounded
            + "\n（以上是桌宠刚刚实际执行工具得到的结果。请据此回答，不要声称尚未执行，也不要编造额外结果。）";
    }

    private static string TrimHistory(string history, int maxChars)
    {
        if (string.IsNullOrEmpty(history)) return "（暂无）";
        string[] lines = history.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>();
        // 聊天模型提升到 8B 后保留最近两轮，增加连贯性；长期信息仍由上层摘要/记忆系统承担。
        for (int i = Math.Max(0, lines.Length - 4); i < lines.Length; i++) kept.Add(lines[i]);
        return Trim(string.Join("\n", kept), maxChars);
    }

    private static string Trim(string value, int maxChars)
    {
        if (string.IsNullOrEmpty(value)) return "（暂无）";
        value = value.Replace("\r", " ").Trim();
        return value.Length <= maxChars ? value : value.Substring(value.Length - maxChars, maxChars);
    }
}
