#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    // Latest values already measured upstream: companion RestDrive, body
    // burden (e.g. RoomBalance.Fatigue / LifeContinuity.Load), observed recovery
    // (e.g. LifeRepose.Relief/Ease), and current investment (attention/work).
    // Daylight follows W01's normalised 0..1 sky value.
    public readonly struct RoomEnergyInput
    {
        public readonly float RestDrive;
        public readonly float Burden;
        public readonly float Recovery;
        public readonly float Investment;
        public readonly float Daylight;

        public RoomEnergyInput(float restDrive, float burden, float recovery = 0f,
            float investment = 0f, float daylight = .5f)
        {
            RestDrive = restDrive;
            Burden = burden;
            Recovery = recovery;
            Investment = investment;
            Daylight = daylight;
        }
    }

    // A continuous choice tendency, not an action or pose request. RestTendency
    // and ContinueTendency sum to one so the existing decision chain can weigh
    // it against unresolved work and spatial opportunities.
    public readonly struct RoomEnergyReading
    {
        public readonly float Load;             // unified burden after recovery, before investment deferral
        public readonly float RestTendency;     // [0, 1]
        public readonly float ContinueTendency; // [0, 1]
        public readonly float Deferral;         // load set aside by current investment
        public readonly float NightBias;        // small environment-only contribution
        public readonly float Recovery;
        public readonly float Investment;
        public readonly float Daylight;

        internal RoomEnergyReading(float load, float restTendency, float continueTendency,
            float deferral, float nightBias, float recovery, float investment, float daylight)
        {
            Load = load;
            RestTendency = restTendency;
            ContinueTendency = continueTendency;
            Deferral = deferral;
            NightBias = nightBias;
            Recovery = recovery;
            Investment = investment;
            Daylight = daylight;
        }
    }

    // Pure stateless mixer. Inputs are already-smoothed latest values, so this
    // does not integrate dt or keep a second fatigue bucket: calling it again at
    // the same instant cannot double-count RestDrive, burden or recovery.
    public static class RoomEnergy
    {
        public const float RestDriveWeight = .55f;
        public const float RecoveryRelief = .70f;
        public const float InvestmentDeferral = .42f;
        public const float MaxNightBias = .10f;

        public static RoomEnergyReading Evaluate(RoomEnergyInput input)
        {
            float rest = Unit(input.RestDrive);
            float burden = Unit(input.Burden);
            float recovery = Unit(input.Recovery);
            float investment = Unit(input.Investment);
            float daylight = DaylightUnit(input.Daylight);

            // Saturating overlap: high RestDrive and high body burden do not
            // add past one. Burden remains primary; RestDrive contributes once.
            float combined = 1f - (1f - burden) * (1f - RestDriveWeight * rest);
            float afterRecovery = combined * (1f - RecoveryRelief * recovery);
            float deferral = afterRecovery * InvestmentDeferral * investment;
            float effective = afterRecovery - deferral;
            // Night is a small environmental bias only. It can never force a
            // switch or zero out continued investment.
            float nightBias = MaxNightBias * (1f - daylight);
            float restTendency = Clamp01(effective + nightBias);
            return new RoomEnergyReading(afterRecovery, restTendency, 1f - restTendency,
                deferral, nightBias, recovery, investment, daylight);
        }

        public static RoomEnergyReading Evaluate(float restDrive, float burden,
            float recovery = 0f, float investment = 0f, float daylight = .5f)
        {
            return Evaluate(new RoomEnergyInput(restDrive, burden, recovery, investment, daylight));
        }

        static float Unit(float value)
        {
            if (float.IsNaN(value)) return 0f;
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }

        static float Clamp01(float value)
        {
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }

        static float DaylightUnit(float value)
        {
            if (float.IsNaN(value)) return .5f;
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }
    }
}
#endif
