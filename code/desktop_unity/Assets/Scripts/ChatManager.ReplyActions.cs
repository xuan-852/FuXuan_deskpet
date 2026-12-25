using System.Text.RegularExpressions;
using UnityEngine;

public partial class ChatManager
{
    // ==================================================================
    //  ★ 内嵌动作标记解析 — 「言出法随」
    // ==================================================================

    /// <summary>
    /// 清洗 AI 回复文本用于 UI 显示：剥离 markdown 语法与残留的
    /// 内嵌表情/动作标记（纯文本清理，不执行任何 Live2D 动作）。
    /// 供气泡、聊天面板（RightPanel）等所有显示层统一调用。
    ///
    /// 处理内容：
    ///   1) markdown 语法：**粗体**、*斜体*、`行内代码`、```代码块```、
    ///      # 标题、- 列表、数字列表、&gt; 引用、下划线、删除线
    ///   2) 内嵌标记残留：【表情:xxx】【动作:xxx】（自然描述）
    /// </summary>
    public static string CleanDisplayText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        string result = text;

        // 0) 颜文字兜底清理（所有调用路径都无颜文字残留）
        result = StripKaomojiText(result);

        // 1) 剥离内嵌标记（与 StripAndExecuteActions 的正则一致，但不执行动作）
        result = Regex.Replace(result, @"【表情[:：]([^】]+)】", "");
        result = Regex.Replace(result, @"【动作[:：]([^】]+)】", "");
        result = Regex.Replace(result, @"（([^）]+)）", "");

        // 2) 剥离 markdown 语法
        // 2.1 代码块 ```...```（整块移除，多行）
        result = Regex.Replace(result, @"```[\s\S]*?```", "");
        // 2.2 行内代码 `code`
        result = Regex.Replace(result, @"`([^`]+)`", "$1");
        // 2.3 粗体/斜体/删除线/下划线（**x**、__x__、~~x~~、*x*、_x_）
        result = Regex.Replace(result, @"\*\*([^*]+)\*\*", "$1");
        result = Regex.Replace(result, @"__([^_]+)__", "$1");
        result = Regex.Replace(result, @"~~([^~]+)~~", "$1");
        result = Regex.Replace(result, @"\*([^*]+)\*", "$1");
        result = Regex.Replace(result, @"_([^_]+)_", "$1");
        // 2.4 行首标题 #、##、###…
        result = Regex.Replace(result, @"(?m)^\s*#{1,6}\s*", "");
        // 2.5 行首列表符号 -、*、+、数字.（转 - 号可能和列表冲突，先处理无序列表）
        result = Regex.Replace(result, @"(?m)^\s*[-*+]\s+", "");
        result = Regex.Replace(result, @"(?m)^\s*\d+[\.、]\s*", "");
        // 2.6 行首引用 >
        result = Regex.Replace(result, @"(?m)^\s*&gt;\s*", "");
        result = Regex.Replace(result, @"(?m)^\s*>\s*", "");

        // 3) 收尾清理：合并多余空白行、去掉首尾空白
        result = Regex.Replace(result, @"[ \t]{2,}", " ");
        result = Regex.Replace(result, @"\n{3,}", "\n\n");
        return result.Trim();
    }

    /// <summary>
    /// 剥离 AI 回复中的内嵌动作/表情标记，同步执行对应的 Live2D 动作。
    /// 这样 AI 可以在话语中自然夹带动作，气泡只显示纯净对话。
    ///
    /// 支持的标记格式：
    ///   【表情:开心】    → PlayExpression("happy")
    ///   【动作:伸懒腰】   → PlayAction("stretch")
    ///   （自然动作描述）  → 尝试匹配已知动作/表情，未知则忽略
    /// </summary>
    private void PlayExpressionUnified(string expName, bool pulseMouth = false)
    {
        var hybrid = FindObjectOfType<HybridRenderer>();
        if (hybrid != null)
        {
            hybrid.PlayExpression(expName);
            if (pulseMouth) hybrid.PulseSpeaking(1.5f);
            return;
        }
        var renderer = FindObjectOfType<Live2DRenderer>();
        if (renderer != null)
            renderer.PlayExpression(expName);
    }

    private string StripAndExecuteActions(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var hybrid = FindObjectOfType<HybridRenderer>();
        var renderer = FindObjectOfType<Live2DRenderer>();
        if (hybrid == null && renderer == null) return CleanDisplayText(text); // 无渲染器：仅做纯文本清理

        string result = text;

        // 0) 颜文字兜底：模型未守规输出颜文字 → 翻译为表情动作并从文本移除
        result = StripKaomoji(result);

        // 1) 【表情:xxx】— 精确表情标记
        result = Regex.Replace(result, @"【表情[:：]([^】]+)】", match =>
        {
            string expName = match.Groups[1].Value.Trim();
            string mapped = MapExpName(expName);
            PlayExpressionUnified(mapped, pulseMouth: true);
            OnExpressionTag?.Invoke(mapped); // ★ 广播表情，供 UI 显示符号徽章
            Debug.Log($"[ChatManager] 🎭 言出法随·表情: {expName} → {mapped}");
            return ""; // 从文本中移除
        });

        // 2) 【动作:xxx】— 精确动作标记
        result = Regex.Replace(result, @"【动作[:：]([^】]+)】", match =>
        {
            string actName = match.Groups[1].Value.Trim();
            string mapped = MapActionName(actName);
            Debug.Log($"[ChatManager] 🛡 已阻止未认证动作标记: {actName} → {mapped}");
#if UNITY_EDITOR || FX_DAILY
            var m3Soul = FindObjectOfType<Model3DRenderer>();
            if (m3Soul != null && m3Soul.SoulBridgeEnabled) m3Soul.NotifySoulActionHint(actName);
#endif
            return "";
        });

        // 3) （自然描述）— 自动匹配已知表情/动作名
        result = Regex.Replace(result, @"（([^）]+)）", match =>
        {
            string desc = match.Groups[1].Value.Trim();
            string mapped = TryMatchKnown(desc);
            if (mapped != null)
            {
                if (mapped.StartsWith("exp:"))
                {
                    PlayExpressionUnified(mapped.Substring(4), pulseMouth: true);
                    OnExpressionTag?.Invoke(mapped.Substring(4)); // ★ 广播表情
                    Debug.Log($"[ChatManager] 🎭 言出法随·自然表情: {desc} → {mapped}");
                }
                else
                {
                    Debug.Log($"[ChatManager] 🛡 已阻止未认证自然动作: {desc} → {mapped}");
#if UNITY_EDITOR || FX_DAILY
                    var m3Soul = FindObjectOfType<Model3DRenderer>();
                    if (m3Soul != null && m3Soul.SoulBridgeEnabled) m3Soul.NotifySoulActionHint(desc);
#endif
                }
            }
            return ""; // 无论如何都从文本中移除
        });

        // ★ 最终统一清洗：剥离 markdown 语法（**粗体**、`代码`、# 标题等）
        string cleaned = CleanDisplayText(result);
        if (hybrid != null && hybrid.IsUsing3D && !string.IsNullOrWhiteSpace(cleaned))
            hybrid.SpeakText(cleaned);
        return cleaned;
    }

    /// <summary>中文/模糊表情名 → 标准英文名</summary>
    private static string MapExpName(string cn)
    {
        switch (cn)
        {
            case "开心": case "高兴": case "微笑": case "笑": return "happy";
            case "伤心": case "悲伤": case "难过": case "哭": return "sad";
            case "生气": case "愤怒": case "怒": return "angry";
            case "惊讶": case "吃惊": case "震惊": case "吓": return "surprise";
            case "困": case "困倦": case "疲劳": case "累": return "sleepy";
            case "害羞": case "羞涩": case "脸红": return "blush";
            case "困惑": case "疑惑": case "迷茫": case "不解": return "confused";
            case "爱": case "爱心": case "喜欢": case "心动": return "love";
            case "哭腔": case "泪目": case "含泪": return "tear";
            case "平静": case "无表情": case "默认": return "neutral";
            default: return cn; // 原样传给 PlayExpression
        }
    }

    /// <summary>中文/模糊动作名 → 标准英文名</summary>
    private static string MapActionName(string cn)
    {
        switch (cn)
        {
            case "伸懒腰": case "舒展": case "懒腰": return "stretch";
            case "哭": case "捂脸哭": case "掩面": return "cry";
            case "困惑": case "歪头": case "歪头困惑": return "confuse";
            case "比心": case "爱心": case "心": return "heart_eyes";
            case "数钱": case "财迷": case "算账": return "money";
            case "捧脸": case "捧脸羞": case "害羞捧脸": return "blush";
            case "法阵": case "画阵": case "绘制法阵": case "施法": return "magic_circle";
            default: return cn;
        }
    }

    /// <summary>从文本中移除所有颜文字（纯清理，不触发表情；供 CleanDisplayText 兜底）</summary>
    private static string StripKaomojiText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string result = text;
        foreach (var (patterns, _) in KAOMOJI_MAP)
        {
            foreach (var p in patterns)
                result = result.Replace(p, "");
        }
        return result;
    }

    /// <summary>
    /// 颜文字 → 表情动作（带触发）：模型输出颜文字时，
    /// 执行 Live2D 脸部表情 PlayExpression + 广播 OnExpressionTag（像素画表情帧/徽章），
    /// 再把颜文字从文本中移除，气泡只显示纯净话语。
    /// </summary>
    private string StripKaomoji(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string result = text;
        foreach (var (patterns, emote) in KAOMOJI_MAP)
        {
            foreach (var p in patterns)
            {
                string cleaned = result.Replace(p, "");
                if (cleaned.Length != result.Length)
                {
                    PlayExpressionUnified(emote, pulseMouth: true);
                    OnExpressionTag?.Invoke(emote); // ★ 广播表情：像素画表情帧 + 徽章
                    Debug.Log($"[ChatManager] 🎭 颜文字兜底: {p} → {emote}");
                    result = cleaned;
                }
            }
        }
        return result;
    }

    /// <summary>尝试将自然语言描述匹配到已知表达式或动作</summary>
    private static string TryMatchKnown(string desc)
    {
        // 先查表情
        string exp = MapExpName(desc);
        if (exp != desc) return "exp:" + exp;

        // 再查动作
        string act = MapActionName(desc);
        if (act != desc) return act;

        // 模糊关键词匹配
        if (desc.Contains("微笑") || desc.Contains("笑")) return "exp:happy";
        if (desc.Contains("怒") || desc.Contains("气")) return "exp:angry";
        if (desc.Contains("惊") || desc.Contains("吓")) return "exp:surprise";
        if (desc.Contains("羞") || desc.Contains("脸红")) return "exp:blush";
        if (desc.Contains("困") || desc.Contains("哈欠")) return "exp:sleepy";
        if (desc.Contains("哭") || desc.Contains("泪")) return "exp:sad";

        return null; // 未匹配
    }
}
