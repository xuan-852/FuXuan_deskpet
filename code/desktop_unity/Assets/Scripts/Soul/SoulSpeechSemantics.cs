using System;
using System.Collections.Generic;

namespace FuXuanPet.Soul
{
    /// <summary>
    /// Compiles natural language / action-hint semantics into CONTINUOUS parameter
    /// distributions (mean + spread) and affective modulation. Never returns clip
    /// names, animation files, or fixed joint keyframes. Even unseen descriptions
    /// fall back to graded affect/punctuation features rather than lookup failures.
    /// </summary>
    public static class SoulSpeechSemantics
    {
        public sealed class TextProfile
        {
            public float Valence;      // -1..1
            public float Arousal;      // 0..1
            public float Warmth;       // 0..1
            public float Openness;     // -1..1
            public float Tension;      // 0..1
            public float Gesture;      // 0..1 desire to gesture
            public float HeadTilt;     // -1..1 bias (+ = head roll to her left)
            public float HeadNod;      // -1..1
            public float LeanForward;  // 0..1
            public float ReachMean, LiftMean, SpreadMean, PairMean, InclineMean, BendMean;
            public string ExpressionKey = "neutral";
        }

        private static readonly (string[] words, float val, float aro, float warm, float open, float ten)[] Lexicon =
        {
            (new[] { "开心", "高兴", "好耶", "哈哈", "笑", "好棒", "棒", "喜欢", "幸福", "愉悦", "happy", "glad", "yay" }, 0.55f, 0.35f, 0.25f, 0.35f, -0.2f),
            (new[] { "爱", "想你", "心疼", "温柔", "谢谢", "谢啦", "感谢", "陪", "乖", "可爱", "抱抱", "贴贴", "love", "thank" }, 0.35f, 0.1f, 0.5f, 0.3f, -0.2f),
            (new[] { "难过", "伤心", "委屈", "哭", "寂寞", "孤独", "失落", "难过", "遗憾", "抱歉", "对不起", "sad", "sorry" }, -0.5f, -0.15f, 0.1f, -0.35f, 0.1f),
            (new[] { "哼", "生气", "讨厌", "不理我", "坏蛋", "笨蛋", "才没有", "岂有此理", "过分", "angry", "hmph", "hmp" }, -0.3f, 0.4f, -0.1f, -0.25f, 0.4f),
            (new[] { "咦", "欸", "奇怪", "为什么", "好奇", "怎么", "不懂", "疑惑", "是什么", "really", "why", "wonder", "huh" }, 0.05f, 0.2f, 0.05f, 0.15f, 0.15f),
            (new[] { "哇", "天呐", "惊讶", "没想到", "竟然", "突然", "吓一跳", "wow", "whoa" }, 0.15f, 0.55f, 0.05f, 0.45f, 0.2f),
            (new[] { "困", "累", "疲惫", "乏", "休息", "打哈欠", "撑不住", "好累", "sleepy", "tired" }, -0.1f, -0.45f, 0f, -0.3f, -0.15f),
            (new[] { "看", "那边", "这里", "这", "来", "给你", "瞧", "发现", "窗", "星星", "月", "云", "光", "look", "there" }, 0.08f, 0.22f, 0.05f, 0.2f, 0f),
        };

        public static TextProfile Analyze(string text, string actionHint = null)
        {
            string t = (text ?? "") + " " + (actionHint ?? "");
            string low = t.ToLowerInvariant();
            var p = new TextProfile
            {
                Valence = 0f, Arousal = 0.28f, Warmth = 0.25f, Openness = 0f, Tension = 0.1f,
                Gesture = 0.35f, HeadTilt = 0f, HeadNod = 0f, LeanForward = 0.2f,
                ReachMean = 0.22f, LiftMean = 0.16f, SpreadMean = 0.12f, PairMean = 0.1f,
                InclineMean = 0.08f, BendMean = 0f, ExpressionKey = "neutral"
            };

            foreach (var entry in Lexicon)
            {
                foreach (string w in entry.words)
                {
                    int idx = 0;
                    int hits = 0;
                    while ((idx = low.IndexOf(w, idx, StringComparison.Ordinal)) >= 0)
                    {
                        hits++;
                        idx += Math.Max(1, w.Length);
                        if (hits >= 4) break;
                    }
                    if (hits == 0) continue;
                    float scale = Math.Min(1.6f, hits);
                    p.Valence += entry.val * scale;
                    p.Arousal += entry.aro * scale;
                    p.Warmth += entry.warm * scale;
                    p.Openness += entry.open * scale;
                    p.Tension += entry.ten * scale;
                }
            }

            // Rhetorical / punctuation cues work for arbitrary unseen sentences.
            int exclaim = CountAny(t, '！', '!');
            int question = CountAny(t, '？', '?');
            int ellipsis = t.Contains("……") || t.Contains("...") ? 1 : 0;
            p.Arousal += exclaim * 0.12f - ellipsis * 0.12f;
            p.Gesture += exclaim * 0.1f - ellipsis * 0.08f + question * 0.06f;
            p.HeadTilt += question * 0.28f;
            p.Tension += question * 0.05f;

            // Action-hint semantic features (continuous parameter attractors, not clips)
            ApplyHintFeatures(actionHint, p);
            // Also apply inline parenthetical hints if caller passed only raw text
            if (string.IsNullOrEmpty(actionHint))
            {
                foreach (string par in ExtractParens(text))
                    ApplyHintFeatures(par, p);
            }

            // Derive continuous body parameter attractor from affect + hints if not explicitly set by hint
            p.Valence = SoulMath.Clamp(p.Valence, -1f, 1f);
            p.Arousal = SoulMath.Clamp01(p.Arousal);
            p.Warmth = SoulMath.Clamp01(p.Warmth);
            p.Openness = SoulMath.Clamp(p.Openness, -1f, 1f);
            p.Tension = SoulMath.Clamp01(p.Tension);
            p.Gesture = SoulMath.Clamp01(p.Gesture);
            p.HeadTilt = SoulMath.Clamp(p.HeadTilt, -1f, 1f);
            p.LeanForward = SoulMath.Clamp(p.LeanForward, -0.5f, 1f);

            // Choose expression preset consistent with valence/arousal/warmth/tension
            if (p.Arousal < 0.24f && p.Valence < 0.05f) p.ExpressionKey = "sleepy";
            else if (p.Valence > 0.28f && p.Warmth > 0.45f && p.Arousal < 0.6f) p.ExpressionKey = "blush";
            else if (p.Valence > 0.22f) p.ExpressionKey = "happy";
            else if (p.Valence < -0.2f && p.Tension > 0.3f && p.Arousal > 0.35f) p.ExpressionKey = "angry";
            else if (p.Valence < -0.2f) p.ExpressionKey = "sad";
            else if (p.Arousal > 0.62f && p.Openness > 0.2f) p.ExpressionKey = "surprise";
            else if (p.Tension > 0.24f && p.HeadTilt > 0.1f) p.ExpressionKey = "confused";
            else p.ExpressionKey = "neutral";

            // Map affect to comfortable conversational body attractor if not overridden by hint
            if (!string.IsNullOrEmpty(actionHint) || p.ReachMean == 0.22f)
            {
                p.ReachMean = SoulMath.Clamp(0.12f + 0.26f * p.Gesture + 0.06f * p.Openness, 0.08f, 0.62f);
                p.LiftMean = SoulMath.Clamp(-0.08f + 0.45f * p.Openness + 0.15f * p.Arousal - 0.12f * p.Tension, -0.55f, 0.85f);
                p.SpreadMean = SoulMath.Clamp(0.06f + 0.28f * p.Openness, -0.35f, 0.55f);
                p.PairMean = SoulMath.Clamp(p.Warmth * 0.35f * p.Gesture, 0f, 0.5f);
                p.InclineMean = SoulMath.Clamp(p.LeanForward * 0.22f, 0f, 0.35f);
                p.BendMean = p.Valence < -0.25f || p.Arousal < 0.24f ? SoulMath.Clamp(-p.Valence * 0.16f, 0f, 0.22f) : 0f;
            }
            return p;
        }

        private static void ApplyHintFeatures(string hint, TextProfile p)
        {
            if (string.IsNullOrWhiteSpace(hint)) return;
            string h = hint.ToLowerInvariant();
            bool Has(params string[] ws)
            {
                foreach (string w in ws) if (h.Contains(w)) return true;
                return false;
            }
            if (Has("伸懒腰", "舒展", "stretch", "懒腰"))
            {
                p.ReachMean = 0.48f; p.LiftMean = 0.72f; p.SpreadMean = 0.52f; p.PairMean = 0.72f;
                p.InclineMean = 0.12f; p.BendMean = 0f; p.Openness = 0.85f; p.Gesture = 0.85f;
                p.HeadNod = -0.25f; p.ExpressionKey = "happy"; p.Arousal = Math.Max(p.Arousal, 0.45f);
            }
            else if (Has("挥", "招手", "打招呼", "wave", "hello", "hi"))
            {
                p.ReachMean = 0.52f; p.LiftMean = 0.62f; p.SpreadMean = 0.42f; p.PairMean = 0f;
                p.Openness = 0.7f; p.Gesture = 0.85f; p.ExpressionKey = "happy";
            }
            else if (Has("歪头", "侧头", "困惑", "confuse", "tilt"))
            {
                p.HeadTilt = 0.85f; p.LiftMean = 0.24f; p.ReachMean = 0.24f; p.Gesture = 0.35f;
                p.ExpressionKey = "confused";
            }
            else if (Has("点头", "嗯嗯", "nod", "同意"))
            {
                p.HeadNod = 0.8f; p.ReachMean = 0.18f; p.LiftMean = 0.12f; p.Gesture = 0.4f;
                p.Valence += 0.1f; if (p.ExpressionKey == "neutral") p.ExpressionKey = "happy";
            }
            else if (Has("害羞", "捧脸", "脸红", "捂脸", "blush", "shy", "遮"))
            {
                p.ReachMean = 0.46f; p.LiftMean = 0.46f; p.SpreadMean = -0.12f; p.PairMean = 0.58f;
                p.Openness = -0.4f; p.Tension = 0.25f; p.ExpressionKey = "blush"; p.Warmth = 0.7f;
            }
            else if (Has("比心", "爱心", "heart", "爱你"))
            {
                p.ReachMean = 0.38f; p.LiftMean = 0.42f; p.SpreadMean = -0.05f; p.PairMean = 0.75f;
                p.Openness = 0.4f; p.Warmth = 0.85f; p.ExpressionKey = "blush";
            }
            else if (Has("哭", "擦泪", "抹泪", "掩面", "cry"))
            {
                p.ReachMean = 0.42f; p.LiftMean = 0.45f; p.SpreadMean = -0.1f; p.PairMean = 0.35f;
                p.Valence = -0.6f; p.Openness = -0.4f; p.ExpressionKey = "sad";
            }
            else if (Has("靠近", "过来", "接近", "走近", "抱", "贴", "approach", "closer"))
            {
                p.LeanForward = 0.65f; p.Warmth = Math.Max(p.Warmth, 0.65f); p.Openness = 0.45f;
                p.ReachMean = 0.28f; p.LiftMean = 0.18f; p.ExpressionKey = "happy";
            }
            else if (Has("法阵", "施法", "法术", "magic", "star", "光"))
            {
                p.ReachMean = 0.56f; p.LiftMean = 0.48f; p.SpreadMean = 0.34f; p.PairMean = 0.25f;
                p.Openness = 0.6f; p.Gesture = 0.75f; p.Arousal = Math.Max(p.Arousal, 0.5f);
            }
            else if (Has("坐下", "休息", "歇", "蹲", "靠", "rest", "sit"))
            {
                p.BendMean = 0.28f; p.InclineMean = 0.2f; p.ReachMean = 0.24f; p.LiftMean = -0.12f;
                p.PairMean = 0.35f; p.Openness = -0.2f; p.Arousal = Math.Min(p.Arousal, 0.25f);
                p.ExpressionKey = "sleepy";
            }
            else if (Has("抱臂", "叉腰", "抱手", "fold", "arm"))
            {
                p.ReachMean = 0.3f; p.LiftMean = 0.1f; p.SpreadMean = -0.05f; p.PairMean = 0.7f;
                p.BendMean = 0.1f; p.Openness = -0.3f; p.Tension = 0.3f; p.ExpressionKey = "confused";
            }
            // Unrecognized hints still fall back to affect lexicon & generic continuous parameters.
        }

        private static IEnumerable<string> ExtractParens(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list;
            int i = 0;
            while (i < text.Length)
            {
                int s = text.IndexOf('（', i);
                if (s < 0) break;
                int e = text.IndexOf('）', s + 1);
                if (e < 0) break;
                list.Add(text.Substring(s + 1, e - s - 1));
                i = e + 1;
            }
            return list;
        }

        private static int CountAny(string s, char a, char b)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int c = 0;
            for (int i = 0; i < s.Length; i++) if (s[i] == a || s[i] == b) c++;
            return Math.Min(6, c);
        }

        // Sample a concrete continuous candidate from a semantic profile (fresh every call).
        public static SoulIntentOption SampleSpeechCandidate(TextProfile p, SoulDriveState drives, Random rng, string reasonTag)
        {
            Func<float, float, float> jitter = (mean, span) => mean + ((float)rng.NextDouble() * 2f - 1f) * span;
            float amp = (0.55f + 0.55f * drives.Energy) * (1f - 0.25f * drives.RestNeed);

            var body = new SoulBodyParam
            {
                Side = rng.NextDouble() < 0.5 ? 1 : -1,
                Reach = SoulMath.Clamp((0.20f + 0.72f * p.ReachMean) * amp + jitter(0, 0.05f), 0.28f, 0.92f),
                Lift = SoulMath.Clamp(p.LiftMean * amp + 0.28f + jitter(0, 0.10f), -0.05f, 0.95f),
                Spread = SoulMath.Clamp(p.SpreadMean + 0.06f + jitter(0, 0.1f), -0.45f, 0.75f),
                Pair = SoulMath.Clamp01(p.PairMean + jitter(0, 0.08f)),
                Offset = 0f,
                Depth = SoulMath.Clamp(jitter(0.05f, 0.15f), -0.4f, 0.45f),
                Bend = SoulMath.Clamp01(p.BendMean + jitter(0, 0.04f)),
                Incline = SoulMath.Clamp01(p.InclineMean + jitter(0, 0.04f)),
                Brace = 0f
            }.Sanitize();

            var aff = SoulAffectParam.Calm();
            aff.ExpressionKey = p.ExpressionKey;
            aff.HeadTiltRollDeg = p.HeadTilt * 7.5f + jitter(0, 2.2f);
            aff.HeadNodDeg = p.HeadNod * 5.5f + jitter(0, 1.5f);
            aff.LeanForwardDeg = p.LeanForward * 7f + jitter(0.5f, 1.5f);
            aff.LeanSideDeg = p.HeadTilt * 2.2f;
            aff.ChestTwistDeg = (body.Side * body.Reach) * 5.5f + jitter(0, 1.5f);
            aff.Openness = SoulMath.Clamp(p.Openness * amp, -1f, 1f);
            aff.GazeX = SoulMath.Clamp(p.HeadTilt * 0.25f + jitter(0, 0.1f), -0.8f, 0.8f);
            aff.GazeY = SoulMath.Clamp(p.HeadNod * 0.2f + jitter(0, 0.06f), -0.6f, 0.6f);
            aff.EffortTime = SoulMath.Clamp01(0.25f + p.Arousal * 0.55f + jitter(0, 0.08f));
            aff.EffortWeight = SoulMath.Clamp01(0.22f + p.Tension * 0.45f + p.Arousal * 0.2f);
            aff.EffortFlow = SoulMath.Clamp01(0.62f - p.Tension * 0.35f);

            return new SoulIntentOption
            {
                Family = SoulIntentFamily.SpeechEmbodied,
                Body = body,
                Affect = aff.Sanitize(),
                SuccessKind = SoulSuccessKind.SpeechBound,
                TargetWristProgress = 0.18f + 0.35f * p.Gesture,
                TargetStageDelta = 0f,
                ExpectedDuration = 6f,
                ReasonTag = reasonTag ?? "speech_semantics",
                FromLlmWish = false
            };
        }
    }
}
