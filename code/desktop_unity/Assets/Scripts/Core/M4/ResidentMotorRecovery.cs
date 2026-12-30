#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.M4;

namespace FuXuanPet.Core.M4
{
    public enum MotorRecoveryCause { Late, Expired, Unsettled }

    // A pure scheduling policy. The resident owns both the monotonic clock
    // and the budget. No component receives a worker, pose writer or timer.
    public delegate double? ResidentRecoveryPolicy(MotorRecoveryCause cause, int attemptsUsed);

    public static class ResidentRecovery
    {
        public static double? Bounded(MotorRecoveryCause cause, int attemptsUsed)
        {
            switch (attemptsUsed)
            {
                case 0: return .75;
                case 1: return 2;
                case 2: return 6;
                default: return null;
            }
        }

        public static double? Legacy(MotorRecoveryCause cause, int attemptsUsed) =>
            cause == MotorRecoveryCause.Unsettled ? null : Bounded(cause, attemptsUsed);

        [FxExport("motion.recovery")]
        public static FxUnit Recovery() => FxUnit.Provide("motion.recovery",
            FxDomain.Startup, FxRuntime.MotorRecovery, _ => Bounded);

        [FxExport("motion.legacy-recovery")]
        public static FxUnit Original() => FxUnit.Provide("motion.legacy-recovery",
            FxDomain.Startup, FxRuntime.MotorRecovery, _ => Legacy);

        // Do not include worker errors, paths or observed content in diagnostics.
        internal static string Reason(M17Recovery recovery, Exception failure = null)
        {
            if (recovery != null && (recovery.Stopped || (failure == null && recovery.Degraded)))
            {
                switch (recovery.LastCause)
                {
                    case MotorRecoveryCause.Expired: return "expired";
                    case MotorRecoveryCause.Unsettled: return "no-settled-entry";
                    default: return "late";
                }
            }
            if (failure is TimeoutException) return "worker-timeout";
            if (failure is InvalidDataException) return "invalid-data";
            if (failure is IOException) return "worker-io";
            return failure == null ? "none" : "unavailable";
        }
    }
}

public static partial class FxRuntime
{
    public static readonly FxPort<ResidentRecoveryPolicy> MotorRecovery =
        new FxPort<ResidentRecoveryPolicy>("motion/recovery");

    internal static ResidentRecoveryPolicy RecoveryPolicy() =>
        ResolveGraph ? graph.Read(MotorRecovery) : ResidentRecovery.Legacy;

    public static void ValidateRecovery(FxGraph compiled)
    {
        string id = compiled.Provider(MotorRecovery);
        foreach (var unit in compiled.Units)
            if (unit.Id == id && unit.Domain != FxDomain.Startup)
                throw new InvalidDataException(id + " must be installed at startup");
    }
}
#endif
