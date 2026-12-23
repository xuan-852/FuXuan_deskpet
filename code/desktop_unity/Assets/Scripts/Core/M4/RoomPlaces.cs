#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;

namespace FuXuanPet.Core.M4
{
    public enum RoomPlaceOutcome
    {
        None = 0,
        StayInPlace = 1,
        Candidate = 2
    }

    // Pure geometric/environmental candidate descriptor. Opaque numeric Id
    // replaces semantic object names so layout swaps naturally alter choice.
    public struct RoomPlaceCandidate
    {
        public int Id;
        public bool Visible;
        public bool Reachable;
        public float Distance;
        public float Clearance;
        public float Illumination;
        public float Disturbance;
        public float PastCost;
        public float Continuity;
        public bool IsCurrentPlace;
        public bool IsFocusTarget;
    }

    // Environment & upstream readiness snapshot; never emits poses or intents.
    public struct RoomPlaceContext
    {
        public float Daylight;
        public float RestTendency;
        public float PreferredIllumination;
        public float MaxReachDistance;
        public float MinClearance;
        public float MinAcceptScore;
        public float SwitchPenalty;

        public static RoomPlaceContext Default
        {
            get
            {
                return new RoomPlaceContext
                {
                    Daylight = 0.5f,
                    RestTendency = 0.35f,
                    PreferredIllumination = -1f,
                    MaxReachDistance = 2.5f,
                    MinClearance = 0.20f,
                    MinAcceptScore = 0.15f,
                    SwitchPenalty = 0.08f
                };
            }
        }
    }

    public struct RoomPlaceScore
    {
        public int Id;
        public bool Eligible;
        public float Score;
        public float ReachScore;
        public float LightScore;
        public float CalmScore;
        public float PastPenalty;
    }

    public struct RoomPlaceSelection
    {
        public RoomPlaceOutcome Outcome;
        public int SelectedId;
        public float BestScore;
        public int EligibleCount;
        public bool HasCurrentPlace;
        public float CurrentPlaceScore;
        public bool FocusTargetAvailable;
    }

    // Stateless environmental evaluator over numeric spatial relations.
    // Supports stay-in-place and explicit empty/unsuitable (`None`) outcomes
    // without generating stances, seats, or fixed schedules.
    public static class RoomPlaces
    {
        public static RoomPlaceSelection Evaluate(
            IList<RoomPlaceCandidate> candidates,
            RoomPlaceContext context,
            IList<RoomPlaceScore> breakdownOut = null)
        {
            if (breakdownOut != null) breakdownOut.Clear();

            RoomPlaceSelection selection = new RoomPlaceSelection
            {
                Outcome = RoomPlaceOutcome.None,
                SelectedId = -1,
                BestScore = 0f,
                EligibleCount = 0,
                HasCurrentPlace = false,
                CurrentPlaceScore = 0f,
                FocusTargetAvailable = false
            };

            if (candidates == null || candidates.Count == 0)
            {
                return selection;
            }

            RoomPlaceContext safeCtx = SanitizeContext(context);
            bool foundWinner = false;
            int winnerIdx = -1;
            float winnerScore = float.NegativeInfinity;
            bool winnerIsCurrent = false;
            int winnerId = int.MaxValue;

            for (int i = 0; i < candidates.Count; i++)
            {
                RoomPlaceCandidate item = candidates[i];
                RoomPlaceScore score;
                bool ok = TryScoreCandidateInternal(item, safeCtx, out score);
                if (breakdownOut != null) breakdownOut.Add(score);

                if (!ok) continue;

                selection.EligibleCount++;
                if (item.IsFocusTarget) selection.FocusTargetAvailable = true;
                if (item.IsCurrentPlace)
                {
                    selection.HasCurrentPlace = true;
                    selection.CurrentPlaceScore = score.Score;
                }

                // Require moving candidates to beat staying put; ties always favor staying in place, then lowest Id.
                float effectiveScore = item.IsCurrentPlace ? score.Score : (score.Score - safeCtx.SwitchPenalty);
                if (score.Score >= safeCtx.MinAcceptScore &&
                    (!foundWinner || IsBetterCandidate(effectiveScore, item.IsCurrentPlace, item.Id, winnerScore, winnerIsCurrent, winnerId)))
                {
                    foundWinner = true;
                    winnerIdx = i;
                    winnerScore = effectiveScore;
                    winnerIsCurrent = item.IsCurrentPlace;
                    winnerId = item.Id;
                    selection.BestScore = score.Score;
                }
            }

            if (foundWinner && winnerIdx >= 0)
            {
                RoomPlaceCandidate chosen = candidates[winnerIdx];
                selection.SelectedId = chosen.Id;
                selection.Outcome = chosen.IsCurrentPlace
                    ? RoomPlaceOutcome.StayInPlace
                    : RoomPlaceOutcome.Candidate;
            }

            return selection;
        }

        public static bool TryScoreCandidate(
            RoomPlaceCandidate candidate,
            RoomPlaceContext context,
            out RoomPlaceScore result)
        {
            return TryScoreCandidateInternal(candidate, SanitizeContext(context), out result);
        }

        private static bool TryScoreCandidateInternal(
            RoomPlaceCandidate c,
            RoomPlaceContext ctx,
            out RoomPlaceScore result)
        {
            result = new RoomPlaceScore
            {
                Id = c.Id,
                Eligible = false,
                Score = 0f,
                ReachScore = 0f,
                LightScore = 0f,
                CalmScore = 0f,
                PastPenalty = 0f
            };

            if (c.Id < 0 || !c.Visible || !c.Reachable ||
                !IsFiniteNonNeg(c.Distance) || !IsFinite(c.Clearance) ||
                !IsFinite(c.Illumination) || !IsFinite(c.Disturbance) ||
                !IsFiniteNonNeg(c.PastCost) || !IsFinite(c.Continuity))
            {
                return false;
            }

            float clearance = Clamp01(c.Clearance);
            if (c.Distance > ctx.MaxReachDistance || clearance < ctx.MinClearance)
            {
                return false;
            }

            float normDist = Clamp01(c.Distance / ctx.MaxReachDistance);
            float reachScore = (1f - normDist) * 0.65f + clearance * 0.35f;

            float illum = Clamp01(c.Illumination);
            float ambientWarmth = Clamp01(illum * 0.80f + ctx.Daylight * 0.20f);
            float lightTarget = ctx.PreferredIllumination >= 0f
                ? Clamp01(ctx.PreferredIllumination)
                : Clamp01(0.76f - 0.38f * ctx.RestTendency);
            float lightScore = Math.Max(0f, 1f - Math.Abs(ambientWarmth - lightTarget) * 1.15f);

            float calmScore = 1f - Clamp01(c.Disturbance);
            float pastPenalty = Math.Min(1f, c.PastCost * 0.55f);
            float continuity = Clamp01(c.Continuity);

            // When resting, quiet/shelter weighs more; when active/curious, reach/light weigh more.
            float calmWeight = 0.26f + 0.16f * ctx.RestTendency;
            float lightWeight = 0.24f - 0.06f * ctx.RestTendency;
            float reachWeight = 0.34f - 0.06f * ctx.RestTendency;
            float contWeight = 0.16f;

            float focusBoost = c.IsFocusTarget ? 0.08f * (1f - ctx.RestTendency) : 0f;
            float rawScore = reachWeight * reachScore
                           + lightWeight * lightScore
                           + calmWeight * calmScore
                           + contWeight * continuity
                           + focusBoost
                           - 0.42f * pastPenalty;

            result.Eligible = true;
            result.ReachScore = reachScore;
            result.LightScore = lightScore;
            result.CalmScore = calmScore;
            result.PastPenalty = pastPenalty;
            result.Score = rawScore;
            return true;
        }

        private static RoomPlaceContext SanitizeContext(RoomPlaceContext ctx)
        {
            RoomPlaceContext d = RoomPlaceContext.Default;
            return new RoomPlaceContext
            {
                Daylight = IsFinite(ctx.Daylight) ? Clamp01(ctx.Daylight) : d.Daylight,
                RestTendency = IsFinite(ctx.RestTendency) ? Clamp01(ctx.RestTendency) : d.RestTendency,
                PreferredIllumination = IsFinite(ctx.PreferredIllumination) ? ctx.PreferredIllumination : d.PreferredIllumination,
                MaxReachDistance = (IsFinite(ctx.MaxReachDistance) && ctx.MaxReachDistance > 0.05f) ? ctx.MaxReachDistance : d.MaxReachDistance,
                MinClearance = IsFinite(ctx.MinClearance) ? Clamp01(ctx.MinClearance) : d.MinClearance,
                MinAcceptScore = IsFinite(ctx.MinAcceptScore) ? ctx.MinAcceptScore : d.MinAcceptScore,
                SwitchPenalty = IsFiniteNonNeg(ctx.SwitchPenalty) ? ctx.SwitchPenalty : d.SwitchPenalty
            };
        }

        private static bool IsBetterCandidate(
            float effectiveScore,
            bool isCurrent,
            int id,
            float winnerScore,
            bool winnerIsCurrent,
            int winnerId)
        {
            const float TieEpsilon = 1e-6f;
            if (effectiveScore > winnerScore + TieEpsilon) return true;
            if (effectiveScore < winnerScore - TieEpsilon) return false;
            if (isCurrent != winnerIsCurrent) return isCurrent;
            return id < winnerId;
        }

        private static bool IsFinite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
        private static bool IsFiniteNonNeg(float v) { return IsFinite(v) && v >= 0f; }
        private static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
    }
}
#endif
