using System;
using System.Collections.Generic;

namespace FuXuanPet.Core.M4
{
    public enum RestAttentionMode
    {
        None = 0,
        Glance = 1,
        Turn = 2
    }

    // Opaque numeric id plus the existing observable terms: unresolved clue
    // importance, measured change, familiarity (known) and viewing expense.
    public struct RestAttentionCandidate
    {
        public int Id;
        public bool Visible;
        public float Unfinished;
        public float Change;
        // Unresolved spatial detail is not a temporal change. The resident
        // supplies this only for a currently visible, sampled part of a scene.
        public float Detail;
        public float Known;
        public float Expense;
    }

    public struct RestAttentionContext
    {
        public bool Occluded;
        public bool UserPreempted;
        public bool Revoked;

        public static RestAttentionContext Default
        {
            get { return new RestAttentionContext(); }
        }
    }

    public struct RestAttentionDecision
    {
        public RestAttentionMode Mode;
        public int TargetId;        // -1 when empty / occluded / yielded
        public float Attention;     // [0, 1]
        public bool WorthTurning;
        public bool Yielded;
        public bool Observable;
        public bool KeepSupport;    // attention does not demand a body turn
        public float Value;
    }

    // Attention only: this type has no body-rest or support state, never emits
    // poses and never changes RestSupport. The same candidate change is first
    // evaluated through familiarity, unfinished clue importance and viewing
    // cost; the memory is a per-id high-water mark of change that was actually
    // attended. Repeated or continuous motion at or below that mark cannot
    // periodically re-grab attention, even across multi-frame low troughs:
    // a quiet gap alone is only a repeated waveform, not new evidence. Only a
    // new unfinished round / stronger clue (unresolved importance rising by
    // more than UnfinishedRoundDelta, including after it fell quiet) or a real
    // change above the high-water mark rearms that object. Occlusion and
    // preemption never update the memory (no fabricated observation) and
    // preemption yields at once.
    public sealed class RestAttention
    {
        public const float FamiliarityWeight = .65f;
        public const float UnfinishedBoost = 1.5f;
        public const float ViewingCostWeight = .30f;
        public const float GlanceThreshold = .09f;
        public const float TurnThreshold = .40f;
        public const float UnfinishedRoundDelta = .08f;
        const float NoveltyEpsilon = .0001f;
        const float TieEpsilon = 1e-6f;

        sealed class Memory
        {
            public float SeenChange;
            public float LastUnfinished;
        }

        readonly Dictionary<int, Memory> memories = new Dictionary<int, Memory>();

        public void Reset()
        {
            memories.Clear();
        }

        public float SeenChange(int id)
        {
            Memory memory;
            return memories.TryGetValue(id, out memory) ? memory.SeenChange : 0f;
        }

        public int RememberedCount { get { return memories.Count; } }

        public static RestAttentionDecision EvaluateOnce(
            IList<RestAttentionCandidate> candidates, RestAttentionContext context)
        {
            return new RestAttention().Evaluate(candidates, context);
        }

        public RestAttentionDecision Evaluate(
            IList<RestAttentionCandidate> candidates, RestAttentionContext context)
        {
            return Rank(candidates, context, true);
        }

        // The resident owns its own measured evidence. Ranking a proposal
        // must neither spend novelty nor alter the legacy one-shot API.
        internal RestAttentionDecision Rank(IList<RestAttentionCandidate> candidates,
            RestAttentionContext context, bool consume)
        {
            RestAttentionDecision result = new RestAttentionDecision
            {
                Mode = RestAttentionMode.None,
                TargetId = -1,
                Attention = 0f,
                WorthTurning = false,
                Yielded = context.UserPreempted || context.Revoked,
                Observable = !context.Occluded,
                KeepSupport = true,
                Value = 0f
            };
            // User/authority preemption is immediate and outranks any object.
            if (result.Yielded) return result;
            // Covered/hidden room: stop looking and do not record observations.
            if (context.Occluded) return result;
            if (candidates == null || candidates.Count == 0) return result;

            bool found = false;
            RestAttentionCandidate best = default(RestAttentionCandidate);
            float bestValue = float.NegativeInfinity;
            float bestNovelty = 0f;

            for (int i = 0; i < candidates.Count; i++)
            {
                RestAttentionCandidate item = candidates[i];
                if (item.Id < 0 || !item.Visible) continue;
                float unfinished = Unit(item.Unfinished);
                float change = Unit(item.Change);
                float known = Unit(item.Known);
                float expense = Unit(item.Expense);

                Memory memory;
                bool hasMemory = memories.TryGetValue(item.Id, out memory) && consume;
                if (hasMemory)
                {
                    // New evidence or a new round of unresolved work raises
                    // unresolved importance; rearm only this object. A low or
                    // zero Change trough by itself is not evidence and never
                    // resets the high-water mark.
                    if (unfinished > memory.LastUnfinished + UnfinishedRoundDelta)
                        memory.SeenChange = 0f;
                    memory.LastUnfinished = unfinished;
                }
                float seen = hasMemory ? memory.SeenChange : 0f;
                // Detail belongs to the measured resident path. The public
                // one-shot/change high-water-mark contract stays unchanged.
                float novelty = change - seen;
                if (!consume) novelty = Math.Max(novelty,Unit(item.Detail));
                if (novelty <= NoveltyEpsilon) continue;

                float familiarity = 1f - FamiliarityWeight * known;
                float unfinishedFactor = 1f + UnfinishedBoost * unfinished;
                float value = novelty * familiarity * unfinishedFactor - ViewingCostWeight * expense;
                if (value <= 0f || value < GlanceThreshold) continue;

                if (!found || IsBetter(item, value, novelty, unfinished, best, bestValue, bestNovelty))
                {
                    found = true;
                    best = item;
                    bestValue = value;
                    bestNovelty = novelty;
                }
            }

            if (!found) return result;

            RestAttentionMode mode = bestValue >= TurnThreshold
                ? RestAttentionMode.Turn : RestAttentionMode.Glance;
            if (consume)
            {
                Memory bestMemory;
                if (!memories.TryGetValue(best.Id, out bestMemory))
                {
                    bestMemory = new Memory();
                    memories[best.Id] = bestMemory;
                }
                float attendedChange = Unit(best.Change);
                if (attendedChange > bestMemory.SeenChange) bestMemory.SeenChange = attendedChange;
                bestMemory.LastUnfinished = Unit(best.Unfinished);
            }

            result.Mode = mode;
            result.TargetId = best.Id;
            result.Attention = Clamp01(bestValue);
            result.WorthTurning = mode == RestAttentionMode.Turn;
            result.Yielded = false;
            result.Observable = true;
            result.KeepSupport = mode != RestAttentionMode.Turn;
            result.Value = bestValue;
            return result;
        }

        static bool IsBetter(RestAttentionCandidate a, float valueA, float noveltyA, float unfinishedA,
            RestAttentionCandidate b, float valueB, float noveltyB)
        {
            if (valueA > valueB + TieEpsilon) return true;
            if (valueA < valueB - TieEpsilon) return false;
            if (unfinishedA > Unit(b.Unfinished) + TieEpsilon) return true;
            if (unfinishedA < Unit(b.Unfinished) - TieEpsilon) return false;
            if (noveltyA > noveltyB + TieEpsilon) return true;
            if (noveltyA < noveltyB - TieEpsilon) return false;
            return a.Id < b.Id;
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
    }
}
