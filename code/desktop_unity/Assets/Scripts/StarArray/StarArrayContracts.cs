using System;
using UnityEngine;

namespace FuXuanPet.StarArray
{
    // 手上星辰 · 星阵布阵线：确定性阵型 + 光尘飞控 + 真实手势相位同步。
    // 纯数据契约，不携带脚本、路径或可执行载荷；LLM 只能提议有界离散参数。

    public enum StarMotif
    {
        BaguaMandala = 0,        // 太卜八卦星盘：八组卦爻 + 周天六十四刻度星环
        OrbitalRings = 1,        // 星轨陀螺环：多层不同倾角同心星环反向自转
        CraneConstellation = 2,  // 鹤形星官：展翅仙鹤剪影 + 星官骨架连线
        TaijiSpiral = 3,         // 太清双旋涡：双旋臂对生与阴阳星眼
        AstralSpire = 4,         // 法相星塔：六旋晶柱与星冠
        StarfallLoom = 5,        // 天河织锦：垂星经线与穿插纬弧（三维上下穿插）
        NeuralConstellation = 6, // 星络图：九簇星团与推演星络连线
        CondenseHalo = 7         // 凝星托环：为实体星核让出中心的环抱托环
    }

    public enum StarArrayPhase
    {
        Idle = 0,
        Kindling = 1,      // 指尖蓄星：光尘在掌心聚拢，未展开成阵
        Weaving = 2,       // 布阵展开：进度由真实手部投入推进，非纯计时
        Sustaining = 3,    // 阵成驻留：缓慢自转、呼吸光波与指尖抚星
        Condensing = 4,    // 众星凝物：收束成托环并在掌心上方凝出星核
        Releasing = 5,     // 温柔收阵：光尘顺撤手方向回到掌心散去
        Preempted = 6      // ControlEpoch 抢占：立刻中止旧编舞并撤收
    }

    public enum StarPalette
    {
        AstralJade = 0,   // 太卜司青碧 + 暖金
        GoldenLotus = 1,  // 新春琥珀金 + 朱砂
        LunarViolet = 2   // 星紫 + 冰蓝月白
    }

    public enum StarCmdKind
    {
        Weave = 0,      // 布新阵或从已有阵平滑变阵到 motif
        Condense = 1,   // 众星凝物（掌心凝出实体星核）
        Release = 2,    // 主动收阵
        Touch = 3,      // 星波涟漪脉冲
        Cancel = 4      // 撤手/取消
    }

    [Serializable]
    public sealed class StarArrayCommand
    {
        public long seq;
        public long epoch;
        public long stamp;          // UTC unix ms，仅防陈旧文件，不作编舞时钟
        public long basis;          // 乐观并发基线 revision
        public string action = "weave"; // weave | condense | release | touch | cancel | clear
        // A recall carries identity only. No particle coordinates are accepted from the stage.
        public string characterId, eventId, receipt;
        public int characterEpoch;
        [NonSerialized] internal StarFormationPlan verifiedMemoryPlan;
        public int motif = 0;       // StarMotif
        public int palette = 0;     // StarPalette
        public float density = 0.75f;     // 0.25..1 -> 有效粒子数
        public float radiusScale = 1f;    // 0.7..1.35
        public float spinRate = 1f;       // -1.5..1.5 速率档位倍率
        public int seed = 11;
        public bool holdHandBack;   // 仅限隔离对照：明确注明的手位阻断注入
    }

    public sealed class StarArrayStateSnapshot
    {
        public StarArrayPhase Phase;
        public StarMotif Motif;
        public StarPalette Palette;
        public long Epoch;
        public long LastSeq;
        public int Revision;
        public int ActiveCount;
        public int TargetCount;
        public float KindleCharge;       // 0..1 指尖蓄星完成度
        public float WeaveProgress;      // 0..1 布阵推进度（受手部投入门控）
        public float CoreReveal;         // 0..1 星核显形度
        public float FormedRatio;        // 0..1 已到达阵位的比例
        public float MeanSpread;         // 光尘相对当前锚点的平均分散度（米）
        public float MaxMoteStep;        // 最近一次 Step 的单步最大位移（米）
        public int PreemptCount;
        public int WithdrawalAbortedCount;
        public bool IsOccludedHold;
        public Vector3 FormationCenter;
        public Vector3 KindleCenter;
    }

    public static class StarArrayContract
    {
        public const int MaxParticles = 840;
        public const float MaxPacketBytes = 4096;
        public const int MinMotif = 0;
        public const int MaxMotif = (int)StarMotif.CondenseHalo;

        public static bool IsValidCommandNumbers(StarArrayCommand c, out string code)
        {
            code = "OK";
            if (c == null) { code = "BAD_FIELDS"; return false; }
            if (c.seq <= 0 || c.epoch < 0 || c.basis < 0 || c.seed < 0 || c.seed > 100000000)
            { code = "BAD_FIELDS"; return false; }
            if (c.motif < MinMotif || c.motif > MaxMotif)
            { code = "BAD_MOTIF"; return false; }
            if (c.palette < 0 || c.palette > 2)
            { code = "BAD_PALETTE"; return false; }
            if (!IsFinite(c.density) || c.density < 0.25f || c.density > 1f)
            { code = "BAD_DENSITY"; return false; }
            if (!IsFinite(c.radiusScale) || c.radiusScale < 0.7f || c.radiusScale > 1.35f)
            { code = "BAD_RADIUS"; return false; }
            if (!IsFinite(c.spinRate) || c.spinRate < -1.5f || c.spinRate > 1.5f)
            { code = "BAD_SPIN"; return false; }
            switch (c.action)
            {
                case "weave":
                case "condense":
                case "release":
                case "touch":
                case "cancel":
                case "clear":
                    break;
                default:
                    code = "BAD_ACTION";
                    return false;
            }
            return true;
        }

        public static int TargetCountFor(float density, StarMotif motif)
        {
            float clamped = Mathf.Clamp(density, 0.25f, 1f);
            int n = Mathf.RoundToInt(Mathf.Lerp(260f, MaxParticles, (clamped - 0.25f) / 0.75f));
            if (motif == StarMotif.CondenseHalo) n = Mathf.Clamp(Mathf.RoundToInt(n * 0.8f), 220, 680);
            return Mathf.Clamp(n, 220, MaxParticles);
        }

        public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        // Pure anchor placement rule: keeps the expanded array above the left support palm and
        // strictly clear of the face bounding cylinder and chest plane. Tested in EditMode.
        public static Vector3 ComputeSafeAnchor(Vector3 chest, Vector3 head, Vector3 smoothedPalm,
            float worldRadius, float engagement01)
        {
            Vector3 stageAnchor = chest + new Vector3(0.22f, 0.12f, -0.40f);
            Vector3 palmAnchor = smoothedPalm + new Vector3(0.01f, Mathf.Max(0.15f, worldRadius + 0.045f), -0.05f);
            Vector3 a = Vector3.Lerp(stageAnchor, palmAnchor, Mathf.Clamp01(engagement01) * 0.72f);
            // Horizontal clearance from measured head: array outer edge never overlaps head silhouette.
            float minXFromHead = worldRadius + 0.085f;
            if (a.x - head.x < minXFromHead) a.x = head.x + minXFromHead;
            // Depth: array stays well in front of chest/face plane (negative Z is toward viewer).
            float maxZ = Mathf.Min(chest.z, head.z) - 0.30f - worldRadius * 0.35f;
            if (a.z > maxZ) a.z = maxZ;
            return a;
        }
    }
}
