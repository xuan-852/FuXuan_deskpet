using System;
using System.Collections.Generic;

namespace FuXuanPet.Soul
{
    // A single activity owner per resident. The host supplies capability
    // objects and the next sample's evidence, not a list of timed actions.
    public sealed class Activity47
    {
        sealed class Slot
        {
            public readonly IActivity47 Ability;
            public readonly uint Salt;
            public float Saturation, Risk, Familiarity;
            public long LastTarget, ResumeTarget, Work, Unanswered;
            public float StartSalience, UnansweredSalience;
            public double RetryAt, ResumeUntil;
            public Slot(IActivity47 ability, int seed)
            {
                Ability = ability;
                uint h = unchecked((uint)seed);
                foreach (char c in ability.Id) h = unchecked(h * 16777619u ^ c);
                Salt = h;
            }
        }

        readonly Slot[] slots;
        Slot owner;
        Activity47Offer lease;
        Activity47End evidence;
        Activity47State state;
        long serial, epoch;
        double last = double.NaN, began, advanced;

        public Activity47State State => state;
        public Activity47Choice Current { get; private set; }
        public Activity47End LastEnd { get; private set; }

        public bool Spaced { get; }

        public bool Continuous { get; }

        public Activity47(int seed, IEnumerable<IActivity47> candidates, bool spaced = false, bool continuous = false)
            : this(seed, candidates, Initial(seed), spaced, continuous) { }

        public Activity47(int seed, IEnumerable<IActivity47> candidates, Activity47State initial,
            bool spaced = false, bool continuous = false)
        {
            Spaced = spaced;
            Continuous = continuous;
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<Slot>();
            foreach (var ability in candidates)
            {
                if (ability == null || string.IsNullOrWhiteSpace(ability.Id) || !ids.Add(ability.Id))
                    throw new ArgumentException("An activity needs a unique, nonempty id.", nameof(candidates));
                list.Add(new Slot(ability, seed));
            }
            slots = list.ToArray();
            state = new Activity47State {
                Energy = Unit(initial.Energy), Sleepiness = Unit(initial.Sleepiness),
                Stiffness = Unit(initial.Stiffness), Interest = Unit(initial.Interest),
                Fatigue = Unit(initial.Fatigue), Engagement = Unit(initial.Engagement)
            };
            Current = Empty("empty");
        }

        static Activity47State Initial(int seed)
        {
            var r = new Random(seed);
            return new Activity47State {
                Energy = .74f + .18f * (float)r.NextDouble(),
                Interest = .22f + .20f * (float)r.NextDouble(),
                Sleepiness = .13f + .16f * (float)r.NextDouble(),
                Stiffness = .08f + .14f * (float)r.NextDouble()
            };
        }

        static float Unit(float x) => !(x > 0) || float.IsInfinity(x) ? 0 : Math.Min(1f, x);
        static float Decay(float dt, float seconds) => (float)Math.Exp(-dt / seconds);
        static bool Valid(long target, Activity47Input i) =>
            target == 0 || target > 0 && i.CanObserve && target == i.Target;

        Activity47Choice Empty(string reason) => new Activity47Choice {
            Authoritative = true, Continuous = Continuous, Id = string.Empty, Reason = reason, Engagement = state.Engagement
        };

        void Integrate(Activity47Input i, float dt)
        {
            // Integrate observed body use in seconds, never the proposed action.
            float work = Unit(i.Load + (i.Walking ? .36f : 0));
            float still = i.Stable && !i.Walking ? 1 : 0;
            state.Energy = Unit(state.Energy - dt * (.00055f + .007f * work));
            state.Fatigue = Unit(state.Fatigue + dt * (.011f * work + .0015f * still - .0025f * state.Fatigue));
            state.Sleepiness = Unit(state.Sleepiness + dt * (.00052f + .0031f * i.RestDrive +
                .0014f * (1 - state.Energy)));
            state.Stiffness = Unit(state.Stiffness + dt * ((Spaced ? .00270f * still + .0025f * work : .0047f * still + .003f * work) -
                (i.Walking ? .015f : 0)));
            float curiosity = Unit(.10f + .74f * i.Curiosity + .30f * i.Salience + .08f * state.Energy);
            state.Interest += (curiosity - state.Interest) * (1 - Decay(dt, 19));
            float investment = owner == null ? 0 : Unit(.13f + .35f * lease.Commitment +
                .35f * evidence.Progress + .17f * i.Absorption);
            state.Engagement += (investment - state.Engagement) * (1 - Decay(dt, 1.7f));
            foreach (Slot slot in slots)
            {
                slot.Saturation *= Decay(dt, 48);
                slot.Risk *= Decay(dt, 75);
                if (Spaced) slot.Familiarity *= Decay(dt, 220);
            }
        }

        void Accept(Activity47Receipt receipt, double now)
        {
            float progress = Unit(receipt.Progress);
            // A measured gain may only be attributed to a capability that
            // offered it. An expressive hand movement cannot report sleep.
            float recovery = lease.Recovery > 0 ? Math.Min(1 - evidence.Recovery, Unit(receipt.Recovery)) : 0;
            float info = lease.Information > 0 ? Math.Min(1 - evidence.Information, Unit(receipt.Information)) : 0;
            float relief = lease.Relief > 0 ? Math.Min(1 - evidence.Relief, Unit(receipt.Relief)) : 0;
            if (progress > evidence.Progress || recovery + info + relief > 0) advanced = now;
            evidence.Progress = Math.Max(evidence.Progress, progress);
            evidence.Recovery += recovery;
            evidence.Information += info;
            evidence.Relief += relief;
            state.Energy = Unit(state.Energy + recovery);
            state.Sleepiness = Unit(state.Sleepiness - .85f * recovery);
            state.Fatigue = Unit(state.Fatigue - recovery - .12f * relief);
            state.Stiffness = Unit(state.Stiffness - relief);
            state.Interest = Unit(state.Interest - .68f * info);
        }

        // As in the Soul ledger, an interruption does not teach the resident
        // that an action is physically impossible. Only attempts with actual
        // evidence get a soft resumption bid, always with a new motor ticket.
        void End(double now, string reason)
        {
            if (owner == null) return;
            evidence.Reason = reason;
            LastEnd = evidence;
            // Voluntarily choosing a better use of the body releases the
            // previous commitment. Re-bidding it as an interruption would
            // let its resume bonus displace the new winner on the next tick.
            bool interrupted = reason == "interrupted";
            bool failure = reason == "failed" || reason == "stalled";
            float benefit = evidence.Recovery + evidence.Information + evidence.Relief;
            owner.ResumeUntil = 0;
            if (interrupted && lease.Resumable && evidence.Progress + benefit > 0)
            {
                owner.ResumeTarget = evidence.Target;
                owner.ResumeUntil = now + 5 + 9 * state.Engagement;
            }
            // An unfinished effort can be familiar without having failed.
            // Only measured work counts. The same live attempt can resume
            // without paying for every past interruption a second time.
            if (Spaced && evidence.Target == 0 && (benefit > 0 || evidence.Progress > 0) &&
                (reason == "finished" || reason == "budget" || interrupted || reason == "switch"))
            {
                float effort = Unit(lease.Repeat);
                bool fruitless = reason == "finished" && benefit == 0 &&
                    lease.Recovery + lease.Relief + lease.Information > 0;
                owner.Familiarity = Unit(owner.Familiarity + effort * effort *
                    (.44f * Unit(evidence.Progress) + (fruitless ? .36f : 0)));
            }
            if (failure || reason == "finished" || reason == "budget")
            {
                owner.LastTarget = evidence.Target;
                float repeat = Unit(lease.Repeat);
                owner.Saturation = Unit(owner.Saturation + repeat * (.70f + .30f * evidence.Progress));
                // A bounded look without any progress is not successful. A
                // clock expiry alone cannot turn the same cue into new evidence.
                bool noAnswer = lease.AwaitChangeOnMiss && evidence.Target > 0 &&
                    benefit == 0 && evidence.Progress == 0 &&
                    (reason == "budget" || reason == "stalled" || reason == "finished");
                if (noAnswer)
                {
                    owner.Unanswered = evidence.Target;
                    owner.UnansweredSalience = owner.StartSalience;
                }
                bool missed = noAnswer || reason == "finished" && benefit == 0 &&
                    lease.Recovery + lease.Relief + lease.Information > 0;
                owner.Risk = failure ? Unit(owner.Risk + .52f) :
                    missed ? Unit(owner.Risk + .22f) : owner.Risk * .6f;
                owner.RetryAt = now + .25 + repeat * repeat * 21 + owner.Risk * 14;
            }
            owner = null;
            lease = default;
            evidence = default;
        }

        // A small deterministic draw per decision and capability, independent
        // of registration order. Two draws can differ by at most .032.
        float Tie(Slot slot)
        {
            uint x = unchecked(slot.Salt + 0x9e3779b9u * (uint)(serial + 1));
            x = unchecked((x ^ (x >> 16)) * 0x7feb352du);
            x = unchecked((x ^ (x >> 15)) * 0x846ca68bu);
            x ^= x >> 16;
            return ((x & 65535u) / 65535f - .5f) * .032f;
        }

        float Score(Slot slot, Activity47Offer offer, bool resume)
        {
            float need = .56f * (1 - state.Energy) + .36f * state.Fatigue + .34f * state.Sleepiness;
            float expected = Unit(offer.Recovery) * need + Unit(offer.Information) * .70f * state.Interest +
                Unit(offer.Relief) * .71f * state.Stiffness;
            float cost = Unit(offer.Cost) * (.24f + .18f * state.Fatigue + .16f * (1 - state.Energy));
            bool same = slot.LastTarget == offer.Target;
            float risk = same ? slot.Risk : 0;
            float repeat = same ? .65f * slot.Saturation : 0;
            if (Spaced && offer.Target == 0 && slot != owner && !resume)
                repeat += .45f * slot.Familiarity;
            float commit = slot == owner ? .026f + Unit(offer.Commitment) * (.13f +
                .10f * state.Engagement + .11f * evidence.Progress) : resume ? .085f * Unit(offer.Commitment) : 0;
            return Unit(offer.Appeal) + expected * (1 - .55f * risk) - cost - .24f * risk - repeat + commit;
        }

        bool Permitted(Activity47Input i, Activity47Offer offer, Slot slot)
        {
            if (i.Allowed && (!Continuous || !i.Flow)) return true;
            if (i.Flow && offer.Target > 0 && Valid(offer.Target, i)) return true;
            // Only the built-in, stationary presence can use this permission.
            // An extension sharing its ID cannot acquire the body in flow.
            return Continuous && i.Flow && i.QuietClear51 && i.Stable && !i.Walking &&
                i.Target == 0 && !i.CanObserve && offer.Target == 0 &&
                ReferenceEquals(slot.Ability, Activity47Offers.Quiet);
        }

        public Activity47Choice Step(Activity47Input input, Activity47Receipt receipt = default)
        {
            LastEnd = default;
            double now = input.Now;
            bool first = double.IsNaN(last);
            if (double.IsNaN(now) || double.IsInfinity(now) || now < 0 || !first && now < last)
            {
                End(first ? 0 : last, "invalid");
                foreach (var slot in slots) slot.ResumeUntil = 0;
                return Current = Empty("invalid");
            }
            bool changed = !first && epoch != input.Epoch;
            bool fresh = first || now > last;
            float dt = first ? 0 : (float)Math.Min(1, now - last);
            epoch = input.Epoch;
            last = now;

            // Never apply a delayed acknowledgement across an epoch, privacy
            // veto or vanished identity. This check also runs on duplicate ticks.
            if (input.Revoked || changed)
            {
                string reason = input.Revoked ? "revoked" : "epoch";
                End(now, reason);
                foreach (var slot in slots)
                {
                    slot.ResumeUntil = 0;
                    slot.Unanswered = 0;
                }
                state.Engagement = 0;
                return Current = Empty(reason);
            }
            input.Curiosity = Unit(input.Curiosity);
            input.RestDrive = Unit(input.RestDrive);
            input.Absorption = Unit(input.Absorption);
            input.Load = Unit(input.Load);
            input.SpaceNeed = Unit(input.SpaceNeed);
            input.Salience = input.Target > 0 && input.CanObserve ? Unit(input.Salience) : 0;
            Integrate(input, dt);
            if (owner != null && !Valid(evidence.Target, input)) End(now, "invalid");
            // A retained work surface has its own identity across motor tickets.
            // Losing it retires all results, including a delayed completion.
            if (Continuous && owner != null && owner.Work > 0 && owner.Work != input.WorkshopId)
                End(now, "invalid");
            bool pendingMotor = false;
            if (owner != null && fresh && receipt.Ticket == evidence.Ticket)
            {
                if (Continuous && receipt.Status != Activity47Status.Measured)
                {
                    pendingMotor = receipt.Status == Activity47Status.Pending;
                    if (!pendingMotor)
                        End(now, receipt.Status == Activity47Status.Interrupted ? "interrupted" : "withheld");
                }
                else if (receipt.Failed) End(now, "failed");
                else
                {
                    Accept(receipt, now);
                    if (receipt.Finished) End(now, "finished");
                }
            }
            if (owner != null)
            {
                float stall = evidence.Progress >= 1 ? Math.Max(lease.StallSeconds,
                    lease.CompletionGraceSeconds) : lease.StallSeconds;
                if (!Permitted(input, lease, owner)) End(now, "interrupted");
                else if (lease.BudgetSeconds > 0 && now - began >= lease.BudgetSeconds)
                    End(now, pendingMotor ? "withheld" : "budget");
                else if (stall > 0 && now - advanced >= stall)
                    End(now, pendingMotor ? "withheld" : "stalled");
            }

            Slot best = null;
            Activity47Offer selected = default;
            float value = 0, rank = float.NegativeInfinity;
            bool resume = false, eligible = false;
            foreach (Slot slot in slots)
            {
                if (!Valid(slot.ResumeTarget, input) ||
                    slot.Work > 0 && input.WorkshopId != slot.Work) slot.ResumeUntil = 0;
                if (slot.Unanswered > 0 && input.CanObserve && input.Target > 0 &&
                    (input.Target != slot.Unanswered || input.Salience >= slot.UnansweredSalience + .18f))
                    slot.Unanswered = 0;
                bool continuing = slot == owner;
                var offer = slot.Ability.Offer(input, state, continuing);
                if (!offer.Available || !Valid(offer.Target, input) || !Permitted(input, offer, slot)) continue;
                // Never reissue a withheld command in the very pass that retired it.
                if (Continuous && LastEnd.Id == slot.Ability.Id && LastEnd.Target == offer.Target &&
                    (LastEnd.Reason == "withheld" || LastEnd.Reason == "invalid")) continue;
                if (continuing && offer.Target != evidence.Target) continue;
                if (offer.AwaitChangeOnMiss && offer.Target > 0 && slot.Unanswered == offer.Target) continue;
                if (continuing) eligible = true;
                if (!continuing && slot.LastTarget == offer.Target && now < slot.RetryAt) continue;
                bool pending = !continuing && slot.ResumeUntil > now && slot.ResumeTarget == offer.Target;
                float score = Score(slot, offer, pending);
                float draw = score + Tie(slot);
                if (score <= 0 || draw < rank || draw == rank && best != null &&
                    string.CompareOrdinal(slot.Ability.Id, best.Ability.Id) >= 0) continue;
                best = slot;
                selected = offer;
                value = score;
                rank = draw;
                resume = pending;
            }
            bool started = best != owner;
            if (started) End(now, eligible ? "switch" : "interrupted");
            if (best == null)
                return Current = Empty(input.Allowed ? "empty" : "paused");
            if (started)
            {
                owner = best;
                owner.ResumeUntil = 0;
                lease = selected;
                began = advanced = now;
                evidence = new Activity47End { Ticket = ++serial, Id = owner.Ability.Id, Target = selected.Target };
                if (!resume) owner.Work = selected.NeedsWorkshop ? evidence.Ticket : 0;
                owner.StartSalience = input.Salience;
            }
            return Current = new Activity47Choice {
                Id = evidence.Id, Ticket = evidence.Ticket, Target = evidence.Target,
                Score = value, Engagement = state.Engagement, Progress = evidence.Progress,
                Reason = resume ? "resume" : started ? "start" : "continue",
                Authoritative = true, Continuous = Continuous, Active = true, Started = started, Resumed = resume
            };
        }
    }
}
