using System;

namespace FuXuanPet.Core.Autonomy
{
    public enum FingerSynergyId
    {
        RelaxedCurl = 0,
        SleeveGather = 1,
        DivinerPoint = 2,
        ChinPoise = 3,
        GuardedFold = 4
    }

    /// <summary>
    /// Cortical Laban Effort & Shape modulation parameters in [0, 1].
    /// Fu Xuan's baseline is Light (low Weight), Sustained (high Sustain), Direct, and Bound.
    /// </summary>
    public readonly struct LabanEffort
    {
        public readonly float Weight;    // 0 = Light/buoyant, 1 = Heavy/firm
        public readonly float Sustain;   // 0 = Sudden/quick, 1 = Sustained/unhurried
        public readonly float Directness;// 0 = Indirect/sweeping, 1 = Direct/focused
        public readonly float Boundness; // 0 = Free/expansive, 1 = Bound/composed

        public static LabanEffort FuXuanBaseline => new LabanEffort(0.25f, 0.72f, 0.68f, 0.75f);

        public LabanEffort(float weight, float sustain, float directness, float boundness)
        {
            Weight = Clamp01(weight);
            Sustain = Clamp01(sustain);
            Directness = Clamp01(directness);
            Boundness = Clamp01(boundness);
        }

        public static LabanEffort Evaluate(CompanionActivity activity, CompanionDrives drives, bool inFlow)
        {
            float weight = 0.25f + 0.12f * drives.RestDrive - 0.08f * drives.Curiosity;
            float sustain = 0.72f + 0.14f * drives.Absorption - 0.12f * drives.Curiosity;
            float direct = 0.68f + 0.18f * drives.Curiosity + (inFlow ? 0.10f : 0f);
            float bound = 0.75f + 0.14f * drives.Absorption - 0.15f * drives.SocialDrive;

            switch (activity)
            {
                case CompanionActivity.PerchRest:
                    weight -= 0.05f;
                    sustain += 0.08f;
                    bound -= 0.12f;
                    break;
                case CompanionActivity.SoloDivine:
                    sustain += 0.12f;
                    direct += 0.10f;
                    bound += 0.10f;
                    break;
                case CompanionActivity.QuietWatch:
                    direct += 0.14f;
                    sustain += 0.06f;
                    break;
                case CompanionActivity.Relocate:
                    sustain -= 0.18f;
                    bound -= 0.10f;
                    break;
                case CompanionActivity.EngageUser:
                    sustain -= 0.14f;
                    direct += 0.16f;
                    bound -= 0.08f;
                    break;
            }
            if (inFlow) bound += 0.12f;
            return new LabanEffort(weight, sustain, direct, bound);
        }

        public static FingerSynergyId SelectFingerSynergy(CompanionActivity activity, bool hasPhysicalControl, bool responding)
        {
            if (hasPhysicalControl) return FingerSynergyId.GuardedFold;
            if (responding) return FingerSynergyId.RelaxedCurl;
            switch (activity)
            {
                case CompanionActivity.SoloDivine: return FingerSynergyId.DivinerPoint;
                case CompanionActivity.QuietWatch: return FingerSynergyId.ChinPoise;
                case CompanionActivity.PerchRest: return FingerSynergyId.SleeveGather;
                default: return FingerSynergyId.RelaxedCurl;
            }
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    /// <summary>
    /// Basal Ganglia motor-gating weights controlling which DOF synergy groups are released vs suppressed.
    /// </summary>
    public readonly struct BasalGangliaGate
    {
        public readonly float ContrappostoGate;
        public readonly float UpperSynergyGate;
        public readonly float FingerSynergyGate;
        public readonly float GrabGuardGate;

        public BasalGangliaGate(float contrapposto, float upperSynergy, float fingerSynergy, float grabGuard)
        {
            ContrappostoGate = contrapposto;
            UpperSynergyGate = upperSynergy;
            FingerSynergyGate = fingerSynergy;
            GrabGuardGate = grabGuard;
        }

        public static BasalGangliaGate Compute(
            bool hasPhysicalControl,
            bool usesLocomotion,
            bool seated,
            bool maintainsPosture,
            float responseWeight)
        {
            if (hasPhysicalControl)
                return new BasalGangliaGate(0f, 0.25f, 1f, 1f);
            if (usesLocomotion)
                return new BasalGangliaGate(0f, 0.25f, 0.75f, 0f);
            if (seated)
                return new BasalGangliaGate(0.15f, 0.65f * (1f - 0.5f * responseWeight), 1f, 0f);
            float quiet = 1f - 0.6f * responseWeight;
            return new BasalGangliaGate(maintainsPosture ? 0.85f * quiet : 0.65f * quiet, 0.90f * quiet, 1f, 0f);
        }
    }
}
