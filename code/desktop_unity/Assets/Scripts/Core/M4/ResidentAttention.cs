using System.Collections.Generic;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Id identifies a continuous observation within one space. Positions
    // are in body heights. All other cues are dimensionless, in [0,1].
    public struct ResidentObservation
    {
        public int Id;
        public bool Visible;
        public Vector3 Position;
        public float Change, Near, Expense, Known, Unfinished;
        public float Detail, Resolution;
        // Optional measured progress of the current, still-visible action.
        // This does not mean new visual detail, another receipt or success.
        public float Progress;
    }

    public sealed class ResidentAttention
    {
        // Conditional on this exact frame, not a second rollout. Exposed by
        // value so reading an audit cannot alter a bid or consume evidence.
        public readonly struct ProgressComparison
        {
            public readonly long Ticket;
            public readonly RestAttentionCandidate Candidate;
            public readonly float Signal, Familiarity;
            public readonly RestAttentionDecision Without, With;
            internal ProgressComparison(long ticket, RestAttentionCandidate candidate, float signal,
                float familiarity, RestAttentionDecision without, RestAttentionDecision withProgress)
            {
                Ticket = ticket;
                Candidate = candidate;
                Signal = signal;
                Familiarity = familiarity;
                Without = without;
                With = withProgress;
            }
        }

        public ProgressComparison Comparison { get; private set; }

        sealed class Trace
        {
            public Vector3 Position, LastSeen;
            public bool Witnessed;
            public float LastNear;
            public float Known, Salience, Unfinished, Peak;
            public long Last;
        }

        readonly Dictionary<int, Trace> traces = new Dictionary<int, Trace>();
        readonly List<RestAttentionCandidate> bids = new List<RestAttentionCandidate>();
        readonly RestAttention ranking = new RestAttention();
        int space, pending = -1;
        public int TargetId { get; private set; } = -1;
        public long Ticket { get; private set; }
        public float Carry { get; private set; }
        public int ConfirmedId { get; private set; } = -1;
        public float Familiarity(int id) => traces.TryGetValue(id, out var trace) ? trace.Known : 0;

        public void Reset()
        {
            Comparison = default;
            traces.Clear();
            bids.Clear();
            TargetId = ConfirmedId = pending = -1;
            Ticket++;
            Carry = 0;
        }

        public void EnterSpace(int world)
        {
            if (space == world) return;
            LeaveSpace();
            space = world;
        }

        public void LeaveSpace()
        {
            float residue = Carry;
            Reset();
            Carry = residue;
        }

        static float Unit(float x) => float.IsNaN(x) ? 0 : Mathf.Clamp01(x);

        // Offer the last committed, aligned gaze exactly once. A matching id
        // alone cannot confirm a new pose, a jump, or a different world.
        public RestAttentionDecision Step(int world, float dt, IList<ResidentObservation> candidates,
            RestAttentionContext context, int witnessedId = -1, long witnessedTicket = 0, float purchase = 0)
        {
            Comparison = default;
            EnterSpace(world);
            int prior = TargetId;
            long previous = Ticket++;
            ConfirmedId = TargetId = -1;
            bids.Clear();
            if (context.Revoked) Reset();
            if (!(dt > 0 && dt <= .5f) || context.Revoked)
                return ranking.Rank(bids,context,false);

            Carry *= Mathf.Exp(-.62f * dt);
            if (context.Occluded || context.UserPreempted || candidates == null)
                return ranking.Rank(bids,context,false);

            int compare = -1;
            float raw = 0, habit = 0;
            RestAttentionCandidate boosted = default;
            bool retained = false;
            for (int i=0; i<candidates.Count; ++i)
            {
                var item = candidates[i];
                if (!item.Visible || item.Id < 0 || !(item.Position.sqrMagnitude < float.PositiveInfinity)) continue;
                if (!traces.TryGetValue(item.Id,out var trace))
                    traces.Add(item.Id,trace = new Trace { Last = -1 });
                if (trace.Last == Ticket) continue;
                float distance = Vector3.Distance(item.Position,trace.Position);
                bool continuous = trace.Last == previous && distance <= .12f;
                float change = Unit(item.Change);
                float detail = Unit(item.Detail);
                float near = Unit(item.Near);
                float unfinished = Unit(item.Unfinished);
                if (!continuous) trace.Salience = 0;
                // Familiarity concerns the witnessed view. A new approach,
                // or a substantial change of position since the last look,
                // can reopen a moving cue. Static proximity cannot.
                if (trace.Witnessed && change > 0)
                {
                    float shift = Vector3.Distance(item.Position,trace.LastSeen);
                    float approach = near-trace.LastNear;
                    if (shift > .36f || approach > .32f)
                    {
                        trace.Known *= .35f;
                        trace.Witnessed = false;
                    }
                }
                if ((detail <= 0 && unfinished > trace.Unfinished + RestAttention.UnfinishedRoundDelta) ||
                    change > trace.Peak + .15f)
                    trace.Known *= .4f;
                trace.Unfinished = unfinished;
                if (continuous && prior == item.Id && witnessedId == prior && witnessedTicket == previous)
                {
                    ConfirmedId = prior;
                    trace.Witnessed = true;
                    trace.LastSeen = item.Position;
                    trace.LastNear = near;
                    float rate = detail > 0 ? .045f + .17f * Unit(item.Resolution) : .075f + .22f * Unit(purchase);
                    trace.Known = Unit(trace.Known + dt * rate);
                    trace.Peak = Mathf.Max(trace.Peak,trace.Salience);
                }
                trace.Position = item.Position;
                trace.Last = Ticket;
                // Hold a moving local cue through a pause, but do not invent
                // interest in an unchanging point simply because it is close.
                float signal = Unit(change * (1 + .65f * near));
                trace.Salience = Mathf.Max(signal,trace.Salience * Mathf.Exp(-dt * Mathf.Lerp(2.8f,.45f,near)));
                bool resume = item.Id == pending && (change > 0 || detail > 0);
                retained |= resume;
                // Only a new, actually changing cue may recruit residual
                // attention across spaces; never transport the old target.
                float incentive = prior == item.Id && continuous ? .40f :
                    resume ? .35f * Carry : prior < 0 ? .12f * Carry * change : 0;
                // Only the last owner can put recent physical progress at
                // stake. Recover at most half of the attenuated signal for
                // ranking. No visible signal, no bid. Never rewrite knowledge.
                float retainedSignal = 1 - trace.Known;
                var bid = new RestAttentionCandidate
                {
                    Id = item.Id, Visible = true, Change = trace.Salience * retainedSignal,
                    Detail = detail * retainedSignal,
                    Expense = Unit(item.Expense), Known = Mathf.Max(Unit(item.Known),trace.Known),
                    Unfinished = Mathf.Max(unfinished,incentive)
                };
                bids.Add(bid);
                if (continuous && prior == item.Id && item.Progress > 0 && item.Progress <= 1)
                {
                    // Only the unique, continuous prior owner can differ.
                    compare = bids.Count - 1;
                    raw = Mathf.Max(trace.Salience, detail);
                    habit = trace.Known;
                    retainedSignal += .5f * habit * item.Progress;
                    boosted = bid;
                    boosted.Change = trace.Salience * retainedSignal;
                    boosted.Detail = detail * retainedSignal;
                }
            }
            RestAttentionDecision without = default;
            if (compare >= 0)
            {
                // Rank(consume:false) is read-only. The old bid is evaluated
                // before the actual one is installed, never by stepping again.
                without = ranking.Rank(bids,context,false);
                bids[compare] = boosted;
            }
            var decision = ranking.Rank(bids,context,false);
            if (compare >= 0)
                Comparison = new ProgressComparison(previous, boosted, raw, habit, without, decision);
            TargetId = decision.TargetId;
            if (TargetId >= 0)
            {
                pending = TargetId;
                Carry = Mathf.Max(Carry,decision.Attention);
            }
            else if (!retained || Carry < .01f) pending = -1;
            return decision;
        }
    }
}
