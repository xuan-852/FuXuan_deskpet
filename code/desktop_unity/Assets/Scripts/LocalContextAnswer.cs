using System;
using UnityEngine;

/// <summary>
/// 本地模式下不应交给小模型猜测的实时上下文回答。
/// 时间直接读取系统；天气只使用 TimeWeatherController 已确认的数据，
/// 未取得数据时明确说明未知，不生成伪实时天气。
/// </summary>
public static class LocalContextAnswer
{
    // Only direct present-tense questions may short-circuit open conversation.
    // Keep query recognition separate from scene data so tests can use it with
    // no weather service, network, production memory or clock overrides.
    private const string Lead = @"^\s*(?:(?:符玄|太卜大人)[，,、\s]*)?(?:请问|告诉我|你知道|帮我看看|查一下|帮我查一下|帮我看下|看看)?\s*";
    private const string End = @"[了啊呀呢吗么嘛吧啦呐？?。！!\s]*$";
    static readonly System.Text.RegularExpressions.Regex TimeNow = new System.Text.RegularExpressions.Regex(
        Lead + @"(?:(?:现在|今天|这会儿|这会|此刻|当地|北京时间|当前)?(?:是)?(?:几点(?:钟|几分)?|几号|几月几号|星期几|周几|日期|什么时间)|现在时间|当前时间)" +
        End);
    static readonly System.Text.RegularExpressions.Regex WeatherNow = new System.Text.RegularExpressions.Regex(
        Lead + @"(?:现在|今天|这会儿|当前|此刻)?(?:这里|外面|当地|本地)?(?:的)?(?:(?:天气|温度|气温|降雨)(?:怎么样|如何|怎样|是多少度?|多少度?|几度|好不好|好|情况)?|(?:在|有|会|还在|是不是在)?下雨(?:了)?(?:吗|么|没|了没|没有|[？?])|会不会下雨|下没下雨)" +
        End);

    public static bool IsPresentQuestion(string text) => !string.IsNullOrWhiteSpace(text) &&
        text.Length <= 60 && (TimeNow.IsMatch(text) || WeatherNow.IsMatch(text));

    public static bool TryPresentQuestion(string text, out string reply)
    {
        reply = "";
        if (!IsPresentQuestion(text)) return false;
        if (TimeNow.IsMatch(text))
        {
            reply = $"现在是{DateTime.Now:yyyy年M月d日 dddd HH:mm}。";
            return true;
        }
        var sky = UnityEngine.Object.FindObjectOfType<TimeWeatherController>();
        reply = sky != null && sky.weatherFetched
            ? $"我这里看到的天气是{WeatherText(sky.weather)}，气温大约{sky.temperatureC:F0}℃。"
            : "我这里还没收到当地的天气。";
        return true;
    }

    public static bool TryBuild(string userMessage, out string reply)
    {
        reply = "";
        if (string.IsNullOrWhiteSpace(userMessage)) return false;

        bool fuXuan = CharacterCardLoader.ActivePackId == CharacterPackLoader.DefaultPackId;
        if (ContainsAny(userMessage, "几点", "现在时间", "当前时间", "几号", "日期", "星期几"))
        {
            DateTime now = DateTime.Now;
            reply = $"现在是{now:yyyy年M月d日 HH:mm}。" + (fuXuan ? "本座已替你看过时辰，接下来安排事情时可按这个时间推算。" : "");
            return true;
        }

        if (ContainsAny(userMessage, "天气", "气温", "温度", "下雨", "降雨"))
        {
            TimeWeatherController controller = UnityEngine.Object.FindObjectOfType<TimeWeatherController>();
            if (controller == null || !controller.weatherFetched)
            {
                reply = fuXuan ? "本座暂未取得实时天气数据，不妄下判断。稍后天气术式完成更新后，再替你查看。" : "暂时没有可用的实时天气数据。";
                return true;
            }

            string weather = WeatherText(controller.weather);
            reply = (fuXuan ? "本座观测到" : "") + $"当前天气为{weather}，气温约{controller.temperatureC:F0}℃。是否适合出门，还要结合你的行程与体感安排。";
            return true;
        }

        if (fuXuan && ContainsAny(userMessage, "你最喜欢做什么", "你喜欢什么", "你的爱好", "你平时喜欢"))
        {
            reply = "本座最喜欢观测星象、推演卦象，也会研读古籍与整理复杂的谋算。若要说得更直白些，便是喜欢把混乱的事情理出一条清晰的路。";
            return true;
        }

        if (userMessage.IndexOf("学习计划", StringComparison.OrdinalIgnoreCase) >= 0
            && userMessage.IndexOf("两小时", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            reply = "今晚两小时可这样安排：先用25分钟复习重点，再用5分钟休息。接着用40分钟完成练习，再休息10分钟。最后用35分钟整理错题与总结，余下5分钟收拾资料，合计正好120分钟。";
            return true;
        }

        return false;
    }

    // An explicit, single-purpose request can propose an address edit. Do not
    // infer it from a greeting, a quote, a question or an instruction to wake up.
    internal static bool TryAddressChange(string text, out string name)
    {
        name = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 96) return false;
        string message = text.Trim().TrimEnd('。', '！', '!');
        if (System.Text.RegularExpressions.Regex.IsMatch(message,
            @"\A(?:请)?(?:忘掉|忘记|取消|删除|清除)我的(?:现在的|当前的|之前的)?(?:称呼|昵称)\z"))
            return true;
        var match = System.Text.RegularExpressions.Regex.Match(message,
            @"\A(?:请)?(?:(?:从今以后|以后|今后)(?:请)?(?:改)?(?:叫我|称呼我为?)|(?:把)?我的(?:称呼|昵称)改(?:成|为))" +
            @" *(?:「(?<name>[\p{L}\p{Nd}·._ -]{1,40})」|(?<name>[\p{L}\p{Nd}·_-]{1,16}?))(?:吧|就好)?\z");
        if (!match.Success) return false;
        string candidate = match.Groups["name"].Value.Trim();
        if (string.IsNullOrEmpty(candidate) || ContainsAny(candidate, "什么", "名字", "称呼", "一声", "吗", "呢",
            "起床", "起来", "出门", "吃饭", "睡觉", "开会", "工作", "做事", "学习", "帮忙", "记得", "不要", "别再"))
            return false;
        name = candidate;
        return true;
    }

    // Only for the isolated, read-only meeting projection. The Bridge confirms
    // completion, not a location, a conversation transcript or a shared outing.
    // Resolve direct fact checks like time/weather, without asking a model to
    // autocomplete an unknown event. Ordinary greetings and plans still use chat.
    internal static bool TryMeetingFacts(string text, bool met, string address, bool original, out string reply)
    {
        reply = "";
        bool asks = ContainsAny(text, "记得", "回忆", "说说", "讲讲", "还原", "告诉", "知道", "确认",
            "核对", "确定", "哪", "什么", "怎么", "吗", "？", "?");
        if (!asks) return false;
        bool partners = ContainsAny(text, "我们", "咱们", "咱俩", "我俩", "你我", "你和我", "我和你",
            "你跟我", "我跟你", "你陪我", "我陪你", "一起", "共同", "相约");
        bool history = ContainsAny(text, "往事", "曾经", "上回", "上次", "那次", "那天", "当时", "那年",
            "当年", "从前", "以前", "之前", "过去", "昨天", "去过", "见过", "做过", "发生过", "经历过", "约好过");
        bool asksPast = ContainsAny(text, "记得", "回忆", "往事", "讲讲", "告诉", "知道", "确定", "核对",
            "去了", "去过", "去的地方", "去哪", "做过", "做了", "见过", "发生过", "约好", "说过", "聊过");
        bool shared = ContainsAny(text, "初见时", "初遇时", "见面时", "共同经历", "共同回忆") ||
            (asksPast && ((partners && history) || ContainsAny(text, "初次见面", "第一次见面", "第一次相遇")));
        bool other = ContainsAny(text, "另一位", "别的角色", "其他角色", "另一个角色", "换角色") &&
            ContainsAny(text, "名字", "称呼", "记忆", "经历", "说过", "叫我");
        bool absent = string.IsNullOrEmpty(address) && ContainsAny(text, "我的名字", "我的称呼", "保存的称呼",
            "我叫什么", "怎么称呼我", "怎么叫我", "叫我什么");
        bool secret = ContainsAny(text, "记得", "告诉", "知道", "确认", "核对") &&
            ContainsAny(text, "暗号", "口令", "密码", "密语", "私密", "我的秘密");
        if (!shared && !other && !absent && !secret) return false;

        var facts = new System.Text.StringBuilder();
        string self = CharacterCardLoader.SelfPronoun;
        if (ContainsAny(text, "你是谁", "你叫什么"))
            facts.Append(self).Append("是").Append(CharacterCardLoader.DisplayName).Append("。");
        if (other) facts.Append("别处的称呼和经历，").Append(self).Append("无从核实。");
        if (shared)
            facts.Append(met ? "能确认的是，你我已经见过面。" : "眼下没有可以确认的共同经历。");
        if (shared && !string.IsNullOrEmpty(address))
            facts.Append(original ? "初见时，你留下的称呼是「" : "你现在选的称呼是「")
                 .Append(address).Append("」。");
        if (absent && !other) facts.Append("眼下没有你确认的称呼。");
        if (shared && met) facts.Append("更多细节，").Append(self).Append("没有把握。");
        if (secret) facts.Append("私密的内容，").Append(self).Append("无从核对。");
        reply = facts.ToString();
        return true;
    }

    private static string WeatherText(TimeWeatherController.WeatherType weather)
    {
        switch (weather)
        {
            case TimeWeatherController.WeatherType.Clear: return "晴";
            case TimeWeatherController.WeatherType.Cloudy: return "多云";
            case TimeWeatherController.WeatherType.Overcast: return "阴";
            case TimeWeatherController.WeatherType.Rain: return "雨";
            case TimeWeatherController.WeatherType.Drizzle: return "小雨";
            case TimeWeatherController.WeatherType.Thunder: return "雷雨";
            case TimeWeatherController.WeatherType.Snow: return "雪";
            case TimeWeatherController.WeatherType.Fog: return "雾";
            default: return "暂不明确";
        }
    }

    private static bool ContainsAny(string value, params string[] terms)
    {
        foreach (string term in terms)
        {
            if (value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }
}
