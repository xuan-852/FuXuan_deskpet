using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace FuXuanPet.Soul
{
    /// <summary>
    /// Optional local-LLM inner monologue wish proposer. Runs strictly on background
    /// threads (never blocks System 1 body loop), never declares action success,
    /// and NEVER sends tool definitions or tool_choice (L1/L2 zero tool authority).
    /// Proposals enter SoulBrain's planner competition and can be declined.
    /// </summary>
    public sealed class SoulInnerVoice : IDisposable
    {
        private static readonly HttpClient Client = new HttpClient(
            new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        { Timeout = Timeout.InfiniteTimeSpan };

        private readonly string _model;
        private readonly string _url;
        private Task<string> _pending;
        private string _pendingRawRequest;
        private long _pendingEpoch;
        private double _pendingStartSec;
        private double _nextAllowedSec = 16.0;
        private readonly Random _rng = new Random(2718);

        public int TotalRequests { get; private set; }
        public int TotalStaleDiscarded { get; private set; }
        public int TotalParseFailures { get; private set; }
        public int TotalSubmitted { get; private set; }
        public string LastStatus { get; private set; } = "idle";

        public SoulInnerVoice(string model = null, string endpoint = null)
        {
            _model = string.IsNullOrWhiteSpace(model)
                ? (Environment.GetEnvironmentVariable("FU_XUAN_SOUL_LLM_MODEL") ?? "qwen2.5:3b")
                : model;
            _url = string.IsNullOrWhiteSpace(endpoint) ? "http://127.0.0.1:11434/v1/chat/completions" : endpoint;
        }

        // Pure function building request JSON — unit-testable assertion: zero tool-permission keys.
        public string BuildRequestJson(string promptContext)
        {
            var root = new JObject
            {
                ["model"] = _model,
                ["temperature"] = 0.85f,
                ["max_tokens"] = 140,
                ["stream"] = false
            };
            // Tool definitions and tool choice fields are never constructed in this request.
            var arr = new JArray
            {
                new JObject
                {
                    ["role"] = "system",
                    ["content"] = "你是桌面角色符玄的内心念头生成器。根据她真实的身体经历账本与当前心情，提出一个符合她桌面身体能力的内心小愿望。" +
                                  "只输出一行JSON，不要markdown，不要工具调用，不要声称已经做成任何事：" +
                                  "{\"wish\":\"一句第一人称小愿望\",\"kind\":\"express|reach|rest|approach|watch\",\"reach\":0到1的小数," +
                                  "\"lift\":-1到1的小数,\"valence\":-1到1的小数,\"arousal\":0到1的小数}。" +
                                  "只可提她身体在桌面上能做到的事（如伸手探查光标附近、伸懒腰舒展、歪头打量、轻轻挥手、双手比心意、揉揉袖子安抚自己、安静坐下陪你、转头看向某处、打瞌睡休息），禁止提喝水、倒水、吃东西、拿不存在的实物等。数值reach表示手臂伸出幅度(休息/安静时取0.05到0.2，伸展/挥手取0.3到0.7)，lift表示抬起高度(负值偏下正值偏上)。保持分寸：用户专注或累了时允许安静陪伴。每次愿望具体措辞与动作倾向可以不同。"
                },
                new JObject { ["role"] = "user", ["content"] = promptContext }
            };
            root["messages"] = arr;
            return root.ToString(Newtonsoft.Json.Formatting.None);
        }

        public void Tick(double nowSec, long currentEpoch, string promptContext, bool userFlow, SoulBrain brain, Action<string> logLine)
        {
            if (_pending != null)
            {
                if (_pending.IsCompleted)
                {
                    Task<string> done = _pending;
                    string rawReq = _pendingRawRequest;
                    double dur = nowSec - _pendingStartSec;
                    long reqEpoch = _pendingEpoch;
                    _pending = null;
                    _pendingRawRequest = null;
                    _nextAllowedSec = nowSec + 42.0 + _rng.NextDouble() * 28.0;

                    string rawOut = null;
                    string err = null;
                    try
                    {
                        if (done.Status == TaskStatus.RanToCompletion) rawOut = done.Result;
                        else err = done.Exception != null ? done.Exception.GetBaseException().Message : done.Status.ToString();
                    }
                    catch (Exception ex) { err = ex.Message; }

                    if (reqEpoch != currentEpoch)
                    {
                        TotalStaleDiscarded++;
                        LastStatus = "stale_epoch_discarded";
                        logLine?.Invoke(FormatAudit("stale_discarded", rawReq, rawOut, err, reqEpoch, dur, null));
                        return;
                    }
                    if (err != null || string.IsNullOrWhiteSpace(rawOut))
                    {
                        TotalParseFailures++;
                        LastStatus = "llm_error";
                        logLine?.Invoke(FormatAudit("llm_error", rawReq, rawOut, err ?? "empty", reqEpoch, dur, null));
                        return;
                    }

                    try
                    {
                        int a = rawOut.IndexOf('{');
                        int b = rawOut.LastIndexOf('}');
                        if (a < 0 || b <= a) throw new FormatException("no json object in model output");
                        JObject jo = JObject.Parse(rawOut.Substring(a, b - a + 1));
                        string wishText = ((string)jo["wish"]) ?? "";
                        string kind = ((string)jo["kind"]) ?? "express";
                        float reach = ClampF(jo["reach"], 0.25f, 0f, 1f);
                        float lift = ClampF(jo["lift"], 0.2f, -1f, 1f);
                        float val = ClampF(jo["valence"], 0.1f, -1f, 1f);
                        float aro = ClampF(jo["arousal"], 0.4f, 0f, 1f);

                        SoulIntentFamily fam;
                        SoulSuccessKind sk = SoulSuccessKind.HoldAttitude;
                        switch (kind)
                        {
                            case "reach": fam = SoulIntentFamily.InvestigateReach; sk = SoulSuccessKind.WristReach; break;
                            case "rest": fam = SoulIntentFamily.RestSettle; break;
                            case "approach": fam = SoulIntentFamily.ApproachUser; break;
                            case "watch": fam = SoulIntentFamily.AttendStimulus; break;
                            default: fam = SoulIntentFamily.ExpressAffect; break;
                        }
                        var sem = SoulSpeechSemantics.Analyze(wishText, null);
                        // Semantic word attractor grounds raw 3B numeric guesses (e.g. model saying reach=0.8 for closing eyes)
                        float semReach = sem.ReachMean;
                        float mixReach = fam == SoulIntentFamily.RestSettle
                            ? (float)(0.65 * Math.Min(0.2, semReach * 0.5) + 0.35 * Math.Min(0.2, reach))
                            : (float)(0.65 * semReach + 0.35 * reach);
                        float mixLift = (float)(0.65 * sem.LiftMean + 0.35 * lift);
                        SoulBodyParam body = new SoulBodyParam
                        {
                            Side = 1,
                            Reach = mixReach, Lift = mixLift,
                            Spread = 0.15f + sem.SpreadMean * 0.3f,
                            Pair = fam == SoulIntentFamily.RestSettle ? 0.22f : sem.PairMean * 0.6f,
                            Incline = fam == SoulIntentFamily.RestSettle ? 0.2f : 0.1f,
                            Bend = fam == SoulIntentFamily.RestSettle ? 0.2f : sem.BendMean * 0.5f,
                            Depth = 0.1f
                        }.Sanitize();
                        var aff = SoulAffectParam.Calm();
                        aff.Openness = SoulMath.Clamp(val * 0.6f, -1f, 1f);
                        aff.ExpressionKey = val > 0.25f ? "happy" : (val < -0.25f ? "sad" : (aro > 0.6f ? "surprise" : "neutral"));
                        aff.EffortTime = SoulMath.Clamp01(aro * 0.7f);
                        string wishId = brain.SubmitWish(body, aff, fam, wishText, 28.0, reqEpoch, sk);
                        TotalSubmitted++;
                        LastStatus = "submitted:" + wishId;
                        logLine?.Invoke(FormatAudit("submitted", rawReq, rawOut, null, reqEpoch, dur, wishId + " (进入规划器竞争，未保证执行)"));
                    }
                    catch (Exception ex)
                    {
                        TotalParseFailures++;
                        LastStatus = "parse_failed";
                        logLine?.Invoke(FormatAudit("parse_failed", rawReq, rawOut, ex.Message, reqEpoch, dur, null));
                    }
                    return;
                }
                // If background task is taking very long, leave it (HttpClient CancellationToken timeout handles it).
                return;
            }

            if (userFlow || nowSec < _nextAllowedSec || brain == null) return;
            string reqJson = BuildRequestJson(promptContext);
            _pendingRawRequest = reqJson;
            _pendingEpoch = currentEpoch;
            _pendingStartSec = nowSec;
            _nextAllowedSec = nowSec + 60.0; // prevent immediate resubmit while pending
            TotalRequests++;
            LastStatus = "requesting";
            _pending = SendAsyncSafe(reqJson);
        }

        private static float ClampF(JToken t, float def, float lo, float hi)
        {
            float v = def;
            try { if (t != null) v = (float)t; } catch { v = def; }
            return Math.Max(lo, Math.Min(hi, v));
        }

        private async Task<string> SendAsyncSafe(string reqJson)
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(18)))
            {
                using (var content = new StringContent(reqJson, Encoding.UTF8, "application/json"))
                using (var resp = await Client.PostAsync(_url, content, cts.Token).ConfigureAwait(false))
                {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new Exception("HTTP " + (int)resp.StatusCode + ": " + (body.Length > 160 ? body.Substring(0, 160) : body));
                    return body;
                }
            }
        }

        private static string FormatAudit(string stage, string req, string res, string err, long epoch, double dur, string extra)
        {
            var jo = new JObject
            {
                ["utc"] = DateTime.UtcNow.ToString("o"),
                ["stage"] = stage,
                ["epoch"] = epoch,
                ["duration_s"] = Math.Round(dur, 3),
                ["request"] = req,
                ["raw_response"] = res,
                ["error"] = err,
                ["note"] = extra
            };
            return jo.ToString(Newtonsoft.Json.Formatting.None);
        }

        public void Dispose()
        {
            // Background HttpClient handles cancellation by token; nothing blocking here.
        }
    }
}
