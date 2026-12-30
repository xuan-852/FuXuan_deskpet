using NUnit.Framework;
using Newtonsoft.Json.Linq;

public class LocalToolRouterTests
{
    [Test]
    public void ParsePlanAcceptsMarkdownWrappedCallJson()
    {
        LocalToolPlan plan = LocalToolRouter.ParsePlan(
            "```json\n{\"action\":\"call\",\"tool\":\"open_app\",\"arguments\":{\"app\":\"notepad\"},\"reason\":\"打开记事本\"}\n```");

        Assert.IsTrue(plan.Success);
        Assert.IsTrue(plan.ShouldExecute);
        Assert.AreEqual("open_app", plan.ToolName);
        StringAssert.Contains("notepad", plan.ArgumentsJson);
    }

    [Test]
    public void ParsePlanAcceptsNoToolDecision()
    {
        LocalToolPlan plan = LocalToolRouter.ParsePlan(
            "{\"action\":\"none\",\"tool\":\"\",\"arguments\":{},\"reason\":\"普通聊天\"}");

        Assert.IsTrue(plan.Success);
        Assert.IsFalse(plan.ShouldExecute);
        Assert.AreEqual("", plan.ToolName);
    }

    [Test]
    public void IntentAllowlistRejectsToolsOutsideCurrentRoute()
    {
        Assert.IsTrue(LocalToolRouter.IsAllowed("open_app", "command"));
        Assert.IsTrue(LocalToolRouter.IsAllowed("open_folder", "knowledge"));
        Assert.IsTrue(LocalToolRouter.IsAllowed("file_open", "knowledge"));
        Assert.IsTrue(LocalToolRouter.IsAllowed("generate_ppt", "knowledge"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("file_delete", "command"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("file_delete", "chat"));
    }

    [Test]
    public void ActionKeywordCanRecoverFromClassifierMiss()
    {
        Assert.IsTrue(LocalToolRouter.ShouldAttempt("chat", "请帮我打开记事本"));
        Assert.IsFalse(LocalToolRouter.ShouldAttempt("chat", "今天感觉有点累"));
    }

    [Test]
    public void CompactCatalogKeepsNamesAndArgumentsOnly()
    {
        string source = "[{\"type\":\"function\",\"function\":{\"name\":\"open_app\",\"description\":\"打开应用\",\"parameters\":{\"type\":\"object\",\"properties\":{\"app\":{\"type\":\"string\"}}}}}]";
        string compact = LocalToolRouter.BuildCompactCatalog(source);

        StringAssert.Contains("open_app", compact);
        StringAssert.Contains("properties", compact);
        StringAssert.DoesNotContain("function", compact);
    }

    [Test]
    public void MalformedNoArgumentPlanCanRecoverSafeTool()
    {
        LocalToolPlan plan = LocalToolRouter.ParsePlan(
            "{\"action\":\"call\",\"tool\":\"get_system_info\",\"arguments\":{\"reason\" \"系统状态\"}}" );

        Assert.IsTrue(plan.Success);
        Assert.IsTrue(plan.ShouldExecute);
        Assert.AreEqual("get_system_info", plan.ToolName);
        Assert.AreEqual("{}", plan.ArgumentsJson);
    }

    [Test]
    public void KeywordFallbackBuildsCommonLocalTasks()
    {
        LocalToolPlan plan;

        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("", "请查看当前系统信息", out plan));
        Assert.AreEqual("get_system_info", plan.ToolName);

        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("", "请搜索项目里的 README.md 文件", out plan));
        Assert.AreEqual("search_files", plan.ToolName);
        StringAssert.Contains("README.md", plan.ArgumentsJson);

        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("", "请把“本地工具测试”复制到剪贴板", out plan));
        Assert.AreEqual("set_clipboard", plan.ToolName);
        StringAssert.Contains("本地工具测试", plan.ArgumentsJson);

        Assert.IsTrue(LocalToolRouter.IsAllowed("generate_xlsx", "operation"));
    }

    [Test]
    public void KeywordFallbackResolvesProjectAndKnownFolderSearchRoots()
    {
        LocalToolPlan plan;
        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("", "请搜索项目里的 README.md 文件", out plan));
        JObject projectArgs = JObject.Parse(plan.ArgumentsJson);
        string projectRoot = projectArgs["root"]?.ToString();
        Assert.IsTrue(System.IO.Directory.Exists(projectRoot), "项目搜索应携带现有项目根目录");
        // A Git worktree can have any directory name. It must point at THIS checkout.
        string expectedRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(
            UnityEngine.Application.dataPath, "..", "..", ".."));
        Assert.AreEqual(expectedRoot, System.IO.Path.GetFullPath(projectRoot));

        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("", "请搜索桌面里的 README.md 文件", out plan));
        JObject desktopArgs = JObject.Parse(plan.ArgumentsJson);
        Assert.AreEqual(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop),
            desktopArgs["root"]?.ToString());
    }

    [Test]
    public void StrictIntentToolsUseRouterAsSingleSource()
    {
        Assert.IsTrue(LocalToolRouter.TryGetStrictIntentTools("knowledge", out string[] tools));
        CollectionAssert.Contains(tools, "open_folder");
        CollectionAssert.Contains(tools, "search_files");

        Assert.IsTrue(LocalToolRouter.TryGetStrictIntentTools("chat", out string[] chatTools));
        Assert.IsEmpty(chatTools);
        Assert.IsFalse(LocalToolRouter.TryGetStrictIntentTools("unknown", out _));
    }

    [Test]
    public void BodyIntentOnlyExposesCertifiedSkillRequestAndStop()
    {
        Assert.IsTrue(LocalToolRouter.TryGetStrictIntentTools("body", out string[] tools));
        CollectionAssert.AreEquivalent(new[] { "request_body_skill", "stop_action" }, tools);
        Assert.IsTrue(LocalToolRouter.IsAllowed("request_body_skill", "body"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("request_body_skill", "operation"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("request_body_skill", "chat"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("file_delete", "body"));
        Assert.IsTrue(LocalToolRouter.ShouldAttempt("body", "请你摇摇头"));
    }

    [Test]
    public void KeywordFallbackRecognizesScheduleQueries()
    {
        LocalToolPlan plan;

        Assert.IsTrue(LocalToolRouter.ShouldAttempt("chat", "查看今天的课表"));
        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("", "查看今天的课表", out plan));
        Assert.AreEqual("query_schedule", plan.ToolName);
        Assert.AreEqual("{}", plan.ArgumentsJson);

        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("", "查看第 12 周课程安排", out plan));
        Assert.AreEqual("query_schedule", plan.ToolName);
        StringAssert.Contains("\"week\":12", plan.ArgumentsJson);
        Assert.IsTrue(LocalToolRouter.IsAllowed("query_schedule", "knowledge"));
    }

    [Test]
    public void ScheduleOpenRequestUsesDashboardUrl()
    {
        LocalToolPlan plan;

        Assert.IsTrue(LocalToolRouter.ShouldAttempt("chat", "请打开课表网页"));
        Assert.IsTrue(LocalToolRouter.TryBuildScheduleOpenPlan("请打开课表网页", out plan));
        Assert.AreEqual("open_url", plan.ToolName);
        StringAssert.Contains(LocalToolRouter.ScheduleDashboardUrl, plan.ArgumentsJson);
        Assert.IsTrue(LocalToolRouter.IsAllowed("open_url", "knowledge"));

        Assert.IsFalse(LocalToolRouter.TryBuildScheduleOpenPlan("我今天有什么课", out plan));
    }

    [Test]
    public void EveryRegisteredToolHasANaturalLanguageRoute()
    {
        ToolRegistry.Initialize();
        JObject[] tools = JArray.Parse(ToolRegistry.GetToolsJson())
            .ToObject<JObject[]>();
        var unrouted = new System.Collections.Generic.List<string>();

        foreach (JObject item in tools)
        {
            string name = item["function"]?["name"]?.ToString();
            // 危险工具走审批而非本地自动路由，不要求出现在自然语言白名单中。
            if (ToolRegistry.IsDangerous(name)) continue;
            bool routed = LocalToolRouter.IsAllowed(name, "command")
                || LocalToolRouter.IsAllowed(name, "knowledge")
                || LocalToolRouter.IsAllowed(name, "operation")
                || LocalToolRouter.IsAllowed(name, "body");
            if (!routed) unrouted.Add(name);
        }

        Assert.IsEmpty(unrouted,
            "以下已注册工具没有进入任何自然语言意图目录: "
            + string.Join(", ", unrouted));
    }

    [Test]
    public void NaturalLanguageKeywordsCoverPreferencesTemplatesAndMotionReview()
    {
        Assert.IsTrue(LocalToolRouter.ShouldAttempt("chat", "请记住我喜欢无糖咖啡"));
        Assert.IsTrue(LocalToolRouter.ShouldAttempt("chat", "请记住这个任务模板"));
        Assert.IsTrue(LocalToolRouter.ShouldAttempt("chat", "请复盘并验证这个动作"));
        Assert.IsTrue(LocalToolRouter.IsAllowed("set_preference", "operation"));
        Assert.IsTrue(LocalToolRouter.IsAllowed("save_task_template", "operation"));
        Assert.IsTrue(LocalToolRouter.IsAllowed("run_verification", "operation"));
    }

    [Test]
    public void DocumentPlanUsesOriginalUserRequestAndSafeCompiler()
    {
        const string original = "帮我写一份中文 PDF：8 页，包含摘要、目录、三章正文和参考文献，排版正式。";
        string hardened;
        string error;
        bool ok = LocalToolRouter.TryHardenPlanArguments(
            "compile_latex", original,
            "{\"description\":\"模型缩写后的需求\",\"compiler\":\"xelatex\",\"title\":\"报告\"}",
            out hardened, out error);

        Assert.IsTrue(ok, error);
        JObject args = JObject.Parse(hardened);
        Assert.AreEqual(original, args["description"]?.ToString());
        Assert.AreEqual("xelatex", args["compiler"]?.ToString());
    }

    [Test]
    public void DocumentPlanRejectsUnsafeCompilerAndOversizedRequest()
    {
        string hardened;
        string error;
        Assert.IsFalse(LocalToolRouter.TryHardenPlanArguments(
            "compile_latex", "生成 PDF", "{\"compiler\":\"cmd.exe\"}",
            out hardened, out error));
        Assert.IsTrue(error.Contains("编译器"));

        Assert.IsFalse(LocalToolRouter.TryHardenPlanArguments(
            "compile_latex", new string('a', LocalToolRouter.MaxForwardedTaskChars + 1), "{}",
            out hardened, out error));
        Assert.IsTrue(error.Contains("过长"));
    }

    [Test]
    public void PdfNaturalLanguageFallbackKeepsFullRequest()
    {
        const string message = "请帮我写一份 PDF 报告，主题是本地模型安全，包含摘要、目录和参考文献。";
        LocalToolPlan plan;
        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("knowledge", message, out plan));
        Assert.AreEqual("compile_latex", plan.ToolName);
        StringAssert.Contains(message, plan.ArgumentsJson);
    }

    [Test]
    public void ComplexTasksUseQualityPlannerAndSimpleQueriesStayLightweight()
    {
        Assert.IsTrue(LocalToolRouter.ShouldUseQualityPlanner(
            "请写一份包含摘要、目录、参考文献和正式排版的 PDF 报告"));
        Assert.IsTrue(LocalToolRouter.ShouldUseQualityPlanner(
            "请让 OpenClaw 登录网站，完成多步骤调研并汇总结果"));
        Assert.IsFalse(LocalToolRouter.ShouldUseQualityPlanner("请查看当前系统信息"));
        Assert.IsFalse(LocalToolRouter.ShouldUseQualityPlanner("今天天气怎么样"));
    }
    [Test]
    public void 确定性身体请求识别与误路由防护()
    {
        Assert.IsTrue(LocalToolRouter.IsExplicitBodyRequest("摇摇头给我看"));
        Assert.IsTrue(LocalToolRouter.IsExplicitBodyRequest("笑一个"));
        Assert.IsTrue(LocalToolRouter.IsExplicitBodyRequest("帮我放松一下"));
        Assert.IsFalse(LocalToolRouter.IsExplicitBodyRequest("搜索摇头的原理"));
        Assert.IsFalse(LocalToolRouter.IsExplicitBodyRequest("今天天气怎么样"));
    }

    [Test]
    public void 身体请求确定性映射到已认证技能()
    {
        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("body", "摇摇头给我看", out LocalToolPlan shake));
        Assert.AreEqual("request_body_skill", shake.ToolName);
        StringAssert.Contains("external_Hiyori_Hiyori_m02", shake.ArgumentsJson);
        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("body", "笑一个", out LocalToolPlan smile));
        StringAssert.Contains("external_Haru_haru_g_m10", smile.ArgumentsJson);
    }

    [Test]
    public void 点头请求暴露后确定性路由到认证技能()
    {
        Assert.IsTrue(LocalToolRouter.IsExplicitBodyRequest("点点头给我看"));
        Assert.IsTrue(LocalToolRouter.IsExplicitBodyRequest("同意一下"));
        Assert.IsTrue(LocalToolRouter.IsExplicitBodyRequest("nod"));
        // 2026-09-27：v2 曲线通过真实可见窗口人工评审后向 AI 开放（truth 文档记录证据）。
        Assert.IsTrue(CertifiedMotionLibrary.IsLlmExposed("acknowledge_nod"));
        Assert.IsTrue(EmbodiedRuntimeAdmission.IsSkillAdmissible("acknowledge_nod"));
        Assert.IsTrue(LocalToolRouter.TryResolveCertifiedBodySkill("点点头给我看", out string resolved));
        Assert.AreEqual("acknowledge_nod", resolved);
        Assert.IsTrue(LocalToolRouter.TryBuildKeywordPlan("body", "点点头给我看", out LocalToolPlan plan));
        Assert.AreEqual("request_body_skill", plan.ToolName);
        StringAssert.Contains("acknowledge_nod", plan.ArgumentsJson);
        Assert.IsTrue(LocalToolRouter.TryHardenPlanArguments(
            "request_body_skill", "点点头给我看", "{\"skill_id\":\"acknowledge_nod\"}",
            out string hardened, out _));
        StringAssert.Contains("acknowledge_nod", hardened);
    }

    [Test]
    public void 身体技能参数加固拒绝未暴露技能并可用确定性匹配修复()
    {
        Assert.IsFalse(LocalToolRouter.TryHardenPlanArguments("request_body_skill", "随便动一下",
            "{\"skill_id\":\"not_certified\"}", out _, out string rejectReason));
        StringAssert.Contains("未认证或未向 AI 开放", rejectReason);
        Assert.IsTrue(LocalToolRouter.TryHardenPlanArguments("request_body_skill", "摇摇头给我看",
            "{\"skill_id\":\"not_certified\"}", out string repaired, out _));
        StringAssert.Contains("external_Hiyori_Hiyori_m02", repaired);
        Assert.IsFalse(LocalToolRouter.TryHardenPlanArguments("request_body_skill", "跟我聊聊天气",
            "{}", out _, out string missingSkill));
        StringAssert.Contains("无法从请求中确定认证技能", missingSkill);
    }
}
