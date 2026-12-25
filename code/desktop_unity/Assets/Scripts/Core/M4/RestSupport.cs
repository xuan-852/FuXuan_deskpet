#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    public enum RestSupportChoice
    {
        BothDown = 0,
        LeftOnly = 1,
        RightOnly = 2,
        Both = 3
    }

    public enum RestSupportAction
    {
        None = 0,
        Continue = 1,
        ReleaseLeft = 2,
        ReleaseRight = 3,
        ReleaseBoth = 4
    }

    // Existing support request, measured wrist positions, body burden and
    // held-object constraints. Side convention follows M18Plan.Side:
    // +1 is the left hand, -1 is the right hand, 0 is no side.
    // LeftBurden/RightBurden add directional burden to BodyBurden and are
    // clamped together per side, so swapping them swaps the preferred side.
    public struct RestSupportInput
    {
        public float LeftRequest;
        public float RightRequest;
        public float LeftWrist;
        public float RightWrist;
        public float BodyBurden;
        public float LeftBurden;
        public float RightBurden;
        public bool Carrying;
        public bool LeftHolding;
        public bool RightHolding;
    }

    public struct RestSupportDecision
    {
        public RestSupportChoice Choice;
        public RestSupportAction Action;
        public float LeftStrength;
        public float RightStrength;
        public int PrimarySide;
        public float Strength;
        public float Cost;
        public bool LeftEffective;
        public bool RightEffective;
    }

    // Compares keeping current support, releasing one side first and lowering
    // both hands by cost. The only memory is the previous discrete choice for
    // hysteresis; there is no elapsed-time or dwell input, and this type never
    // writes bones, poses or animation.
    public sealed class RestSupport
    {
        public const float ReadyLow = .35f;
        public const float ReadyHigh = .65f;
        public const float ReliefGain = .82f;
        public const float HandBaseCost = .07f;
        public const float HandWristCost = .09f;
        public const float SwitchPenalty = .04f;
        const float Epsilon = .0001f;

        RestSupportChoice previous = RestSupportChoice.BothDown;

        public RestSupportChoice Previous { get { return previous; } }

        public void Reset() { previous = RestSupportChoice.BothDown; }

        public void Reset(RestSupportChoice choice) { previous = choice; }

        public RestSupportDecision Evaluate(RestSupportInput input)
        {
            RestSupportDecision decision = EvaluateOnce(input, previous);
            previous = decision.Choice;
            return decision;
        }

        public static RestSupportDecision EvaluateOnce(RestSupportInput input)
        {
            return EvaluateOnce(input, RestSupportChoice.BothDown);
        }

        public static RestSupportDecision EvaluateOnce(RestSupportInput input, RestSupportChoice previous)
        {
            float reqLeft = Unit(input.LeftRequest);
            float reqRight = Unit(input.RightRequest);
            bool requestedLeft = reqLeft > Epsilon;
            bool requestedRight = reqRight > Epsilon;

            bool holdingLeft = input.Carrying || input.LeftHolding;
            bool holdingRight = input.Carrying || input.RightHolding;
            bool lockLeft = holdingLeft && requestedLeft;
            bool lockRight = holdingRight && requestedRight;

            float wristLeft = Unit(input.LeftWrist);
            float wristRight = Unit(input.RightWrist);
            // A holding hand is occupied by an object and never earns recovery
            // as a support hand. A wrist below ReadyLow earns exactly zero too.
            // This projector neither emits nor maintains an approach request
            // while a wrist is still arriving: the owner of the existing
            // request/action chain (RoomBalance / LifeRepose / body chain) must
            // keep that acquisition active until a measured wrist arrives.
            float readyLeft = holdingLeft ? 0f : WristReadiness(wristLeft);
            float readyRight = holdingRight ? 0f : WristReadiness(wristRight);

            float burdenLeft = Clamp01(Unit(input.BodyBurden) + Unit(input.LeftBurden));
            float burdenRight = Clamp01(Unit(input.BodyBurden) + Unit(input.RightBurden));

            bool previousLeft = previous == RestSupportChoice.LeftOnly || previous == RestSupportChoice.Both;
            bool previousRight = previous == RestSupportChoice.RightOnly || previous == RestSupportChoice.Both;

            bool found = false;
            Candidate best = default(Candidate);
            float bestPenalized = float.PositiveInfinity;
            int bestMask = 0;

            for (int mask = 0; mask < 4; mask++)
            {
                bool keepLeft = (mask & 1) != 0;
                bool keepRight = (mask & 2) != 0;
                if (keepLeft && !requestedLeft) continue;
                if (keepRight && !requestedRight) continue;
                if (lockLeft && !keepLeft) continue;
                if (lockRight && !keepRight) continue;

                float strengthLeft = keepLeft ? reqLeft : 0f;
                float strengthRight = keepRight ? reqRight : 0f;
                float effectiveLeft = keepLeft ? strengthLeft * readyLeft : 0f;
                float effectiveRight = keepRight ? strengthRight * readyRight : 0f;
                // A held hand stays locked regardless of benefit. A free hand
                // is only kept when it actually reduces burden; zero benefit
                // (no burden, unready wrist or no directional burden) must not
                // be retained forever by the switch penalty.
                bool benefitLeft = effectiveLeft > 0f && burdenLeft > 0f;
                bool benefitRight = effectiveRight > 0f && burdenRight > 0f;
                if (keepLeft && !lockLeft && !benefitLeft) continue;
                if (keepRight && !lockRight && !benefitRight) continue;

                float residualLeft = burdenLeft * (1f - ReliefGain * effectiveLeft);
                float residualRight = burdenRight * (1f - ReliefGain * effectiveRight);
                float bodyCost = .5f * (residualLeft + residualRight);
                float handCost = strengthLeft * (HandBaseCost + HandWristCost * wristLeft)
                    + strengthRight * (HandBaseCost + HandWristCost * wristRight);
                float cost = bodyCost + handCost;
                int changed = (previousLeft != keepLeft ? 1 : 0) + (previousRight != keepRight ? 1 : 0);
                float penalized = cost + SwitchPenalty * changed;

                Candidate candidate = new Candidate
                {
                    Mask = mask,
                    Choice = mask == 0 ? RestSupportChoice.BothDown :
                        mask == 1 ? RestSupportChoice.LeftOnly :
                        mask == 2 ? RestSupportChoice.RightOnly : RestSupportChoice.Both,
                    KeepLeft = keepLeft,
                    KeepRight = keepRight,
                    LeftStrength = strengthLeft,
                    RightStrength = strengthRight,
                    EffectiveLeft = effectiveLeft,
                    EffectiveRight = effectiveRight,
                    Cost = cost,
                    Penalized = penalized,
                    SameAsPrevious = keepLeft == previousLeft && keepRight == previousRight
                };

                if (!found || IsBetter(candidate, penalized, best, bestPenalized, bestMask))
                {
                    found = true;
                    best = candidate;
                    bestPenalized = penalized;
                    bestMask = mask;
                }
            }

            bool droppedLeft = requestedLeft && !best.KeepLeft;
            bool droppedRight = requestedRight && !best.KeepRight;
            RestSupportAction action;
            if (!requestedLeft && !requestedRight) action = RestSupportAction.None;
            else if (!droppedLeft && !droppedRight) action = RestSupportAction.Continue;
            else if (best.KeepLeft && best.KeepRight) action = RestSupportAction.Continue;
            else if (best.KeepLeft) action = RestSupportAction.ReleaseRight;
            else if (best.KeepRight) action = RestSupportAction.ReleaseLeft;
            else action = RestSupportAction.ReleaseBoth;

            float leftStrength = best.LeftStrength;
            float rightStrength = best.RightStrength;
            int primarySide = leftStrength >= rightStrength
                ? (leftStrength > 0f ? 1 : 0)
                : -1;
            float strength = leftStrength >= rightStrength ? leftStrength : rightStrength;

            return new RestSupportDecision
            {
                Choice = best.Choice,
                Action = action,
                LeftStrength = leftStrength,
                RightStrength = rightStrength,
                PrimarySide = primarySide,
                Strength = strength,
                Cost = best.Cost,
                LeftEffective = best.KeepLeft && best.EffectiveLeft > 0f,
                RightEffective = best.KeepRight && best.EffectiveRight > 0f
            };
        }

        // Below ReadyLow the hand is not in position and earns no recovery.
        // ReadyHigh is the first fully credited position, with a smooth ramp.
        public static float WristReadiness(float wrist)
        {
            float value = Unit(wrist);
            float t = InverseLerp(ReadyLow, ReadyHigh, value);
            return SmoothStep(t);
        }

        struct Candidate
        {
            public int Mask;
            public RestSupportChoice Choice;
            public bool KeepLeft;
            public bool KeepRight;
            public float LeftStrength;
            public float RightStrength;
            public float EffectiveLeft;
            public float EffectiveRight;
            public float Cost;
            public float Penalized;
            public bool SameAsPrevious;
        }

        static bool IsBetter(Candidate a, float penalizedA, Candidate b, float penalizedB, int bMask)
        {
            if (penalizedA < penalizedB - 1e-6f) return true;
            if (penalizedA > penalizedB + 1e-6f) return false;
            if (a.SameAsPrevious != b.SameAsPrevious) return a.SameAsPrevious;
            int aEffective = (a.EffectiveLeft > 0f ? 1 : 0) + (a.EffectiveRight > 0f ? 1 : 0);
            int bEffective = (b.EffectiveLeft > 0f ? 1 : 0) + (b.EffectiveRight > 0f ? 1 : 0);
            if (aEffective != bEffective) return aEffective > bEffective;
            int aKept = (a.KeepLeft ? 1 : 0) + (a.KeepRight ? 1 : 0);
            int bKept = (b.KeepLeft ? 1 : 0) + (b.KeepRight ? 1 : 0);
            if (aKept != bKept) return aKept > bKept;
            float aStrength = a.LeftStrength + a.RightStrength;
            float bStrength = b.LeftStrength + b.RightStrength;
            if (aStrength != bStrength) return aStrength > bStrength;
            return a.Mask < bMask;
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
            if (float.IsNaN(value)) return 0f;
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }

        static float InverseLerp(float a, float b, float value)
        {
            if (b <= a) return value >= b ? 1f : 0f;
            return Clamp01((value - a) / (b - a));
        }

        static float SmoothStep(float t)
        {
            return t * t * (3f - 2f * t);
        }
    }
}
#endif
