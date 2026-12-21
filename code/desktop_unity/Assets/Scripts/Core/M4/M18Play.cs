#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // All vectors in a chest-centred, upright frame. +x anatomical left,
    // +y up, +z forward. Neither target nor wrist coordinates are screen cues.
    public struct M18ObjectSense
    {
        public bool Visible;
        public Vector3 Position, Velocity, LeftWrist, RightWrist;
        public M21ReachOrigin LeftPalm,RightPalm;
        public M21ReachOrigin Palm(int side) => side>0 ? LeftPalm : RightPalm;
        public Vector3 ContactPoint(int side) =>
            Palm(side).CentreOr(side>0 ? LeftWrist : RightWrist);
        public float LeftGap, RightGap;
        public int HitSide;
        public float Impulse;
        // Being visible in the player's window does not make a point
        // behind the head a source of visual evidence for the character.
        public bool InSight => Visible && Position.z >= -.10f * Mathf.Abs(Position.x);
        public bool Valid => Visible && Position.sqrMagnitude < 2.25f &&
            Velocity.sqrMagnitude < 25 && LeftWrist.sqrMagnitude < 2.25f &&
            RightWrist.sqrMagnitude < 2.25f && LeftGap >= -.055f && RightGap >= -.055f &&
            (InSight || HitSide != 0 && Impulse > 0);
    }

    // Working memory for an independently moving, reachable object. Compare
    // what really moved with a free-flight prediction. A prediction error
    // can earn another look even when the arms have given up.
    sealed partial class M18Play
    {
        struct Estimate
        {
            public Vector3 Correction, PreviousAim, PreviousVelocity;
            public float Fatigue, Familiarity;
        }
        Estimate left, right;
        M19Rebound rebound;
        Vector3 expected, velocity, acceleration, lastAttempt, bestError, lastAim, lastVelocity;
        float attention, surprise, evidence, familiarity, closest, speed;
        bool seen, active, adjusted, paired, confirming;
        int side;
        public int ContactSide { get; private set; }
        public bool Responsive { get; }

        public M18Play(bool responsive = false) { Responsive = responsive; }

        public float Salience => seen ? attention : 0;

        public void Forget()
        {
            active = seen = confirming = false;
            rebound = default;
            ContactSide = 0;
            attention = evidence = surprise = 0;
            expected = velocity = acceleration = Vector3.zero;
        }

        public void Observe(M18ObjectSense s)
        {
            if (!s.Valid) { Forget(); return; }
            if (Responsive) rebound.Observe(s);
            float miss = seen ? (s.Position - expected).magnitude : 0;
            speed = s.Velocity.magnitude;
            float novelty = Mathf.Clamp01(miss * 10f + s.Impulse * 2);
            surprise = Mathf.Max(.69f * surprise, novelty);
            attention = seen ? Mathf.Max(attention * .82f, surprise) : .85f;
            // The latest relative velocity is already measured across two
            // observations. Bound the extra lead when a wrist or torso turns.
            acceleration = seen && s.HitSide == 0 ?
                Vector3.Lerp(acceleration, (s.Velocity - velocity) * 4, .45f) : Vector3.zero;
            velocity = s.Velocity;
            expected = s.Position + s.Velocity * .25f;
            // A clock or the next lap is not a new discovery. Only actual
            // perturbations can reduce familiarity with this object.
            if (novelty > .55f) familiarity *= 1 - .09f * novelty;
            left.Fatigue *= .966f;
            right.Fatigue *= .966f;
            bool accessible = s.Position.z > .025f && s.Position.z < .51f &&
                Mathf.Abs(s.Position.x) < .43f && Mathf.Abs(s.Position.y) < .27f && speed < .53f;
            evidence = accessible ? Mathf.Clamp01(evidence + .25f * (.32f + .66f * speed)) : 0;
            seen = true;
        }

        public Vector3 Predict(M18ObjectSense item, float horizon)
        {
            Vector3 curve = Vector3.ClampMagnitude(acceleration * (.30f * horizon * horizon), .052f);
            return item.Position + Vector3.ClampMagnitude(velocity * horizon + curve, .19f);
        }

        public M18Plan? Offer(M18Input s, float interest, float reserve, float caution,
            float leftBlock, float rightBlock, float alternative, float leftQuestion, float rightQuestion)
        {
            var item = s.Item;
            if (!seen || !item.Valid) return null;
            Vector3 aim = Predict(item, .76f);
            // The same incoming object appears wider when its future position
            // is less certain. A central, ambiguous intercept can recruit both
            // arms. A lateral, predictable one favours the closer free wrist.
            float room = Mathf.Clamp01((.30f - Mathf.Abs(aim.x)) / .19f);
            float uncertainty = Mathf.Clamp01(speed * 4.6f + .75f * surprise);
            float interestValue = interest + .22f * surprise + .32f * evidence - .24f * familiarity;
            float leftCost = (aim - item.ContactPoint(1)).magnitude + .12f * left.Fatigue +
                .30f * leftBlock + .42f * Mathf.Max(0, -aim.x);
            float rightCost = (aim - item.ContactPoint(-1)).magnitude + .12f * right.Fatigue +
                .30f * rightBlock + .42f * Mathf.Max(0, aim.x);
            if (Responsive)
            {
                if (!(s.LeftProgress >= 0 && s.LeftProgress < .39f && leftBlock < .35f))
                    leftCost = float.PositiveInfinity;
                if (!(s.RightProgress >= 0 && s.RightProgress < .39f && rightBlock < .35f))
                    rightCost = float.PositiveInfinity;
            }
            int choice = leftCost <= rightCost ? 1 : -1;
            float blocked = choice > 0 ? leftBlock : rightBlock;
            float otherBlocked = choice > 0 ? rightBlock : leftBlock;
            float progress = choice > 0 ? s.LeftProgress : s.RightProgress;
            float other = choice > 0 ? s.RightProgress : s.LeftProgress;
            var arm = choice > 0 ? left : right;
            float change = Mathf.Clamp01((aim - arm.PreviousAim).magnitude * 5f +
                (velocity - arm.PreviousVelocity).magnitude * 2f);
            float cost = .23f * arm.Fatigue + .73f * arm.Familiarity * (1 - .60f * change);
            float opportunity = interestValue + .20f * reserve + .12f * uncertainty - cost - alternative;
            // The risk in a blind self-inspection can be informative for
            // an intentional attempt. Only the same arm in the same patch
            // can benefit. Lower it for a familiar approach. No extra arm,
            // deadline or persistent command is created by the memory.
            float question = choice > 0 ? leftQuestion : rightQuestion;
            float probe = Mathf.Min(.34f, question * Mathf.Clamp01(2.4f * interest) * (1 - cost));
            // A peripheral object can be worth a change of view even when
            // the arms are tired. Require actual samples on the open side,
            // preserving quiet, the opposite side and outbound fly-bys.
            if (item.InSight && Mathf.Abs(s.Facing) > .81f && s.Facing * item.Position.x < -.095f &&
                evidence > .24f && interestValue - .32f * alternative > .24f && caution < .84f &&
                aim.z > .05f && speed < .41f && s.Facing * aim.x < -.04f)
            {
                float bearing = Mathf.Atan2(-item.Position.x, item.Position.z) * Mathf.Rad2Deg;
                if (Mathf.Abs(bearing) > 39)
                    return new M18Plan { Focus = M18Focus.Object, Motive = "orient", Result = "none",
                        Side = choice, Turn = Mathf.Clamp(bearing, -71, 71), HoldTravel = true };
            }
            float opening = Responsive ? rebound.Value(item, aim, choice, reserve, interest) : 0;
            bool feasible = evidence >= .58f && caution <= 0 && opportunity + probe > .56f;
            if (evidence + .26f * opening >= .58f && reserve > .40f &&
                caution <= .56f * opening && opportunity + probe + .26f * opening > .56f &&
                progress >= 0 && progress < .39f && Mathf.Abs(s.Facing) < .80f && aim.z > .025f &&
                blocked < .35f && aim.x * choice >= -.10f && Mathf.Abs(aim.x) < .38f)
            {
                float cooperative = room + .34f * uncertainty + .10f * arm.Fatigue;
                float pair = cooperative > .90f && other >= 0 && other < .40f && otherBlocked < .35f ?
                    Mathf.Clamp(.25f + .42f * cooperative, .62f, .92f) : 0;
                side = choice;
                if (Responsive)
                    pair = Prepare(item, aim, room, uncertainty, reserve,
                        other >= 0 && other < .40f && otherBlocked < .35f);
                active = true;
                adjusted = false;
                paired = pair > 0;
                ContactSide = 0;
                lastAttempt = item.Position;
                lastAim = aim;
                lastVelocity = velocity;
                closest = float.PositiveInfinity;
                bestError = Vector3.zero;
                evidence = 0;
                M18Plan attempt = Aim(aim, pair, item);
                if (Responsive) ScaleEffort(ref attempt, aim);
                attempt.ProbeValue = probe;
                attempt.ProbeDecisive = opportunity + .26f * opening <= .56f;
                attempt.ReboundValue = opening;
                attempt.ReboundDecisive = !feasible;
                rebound = default;
                return attempt;
            }
            if (attention + .22f * interest > .40f || (evidence > .38f && reserve > .40f &&
                opportunity > .53f && caution < .12f && Mathf.Abs(s.Facing) < .80f && blocked < .35f))
                return new M18Plan { Focus = M18Focus.Object, Motive = "track", Result = "none", Side = choice };
            return null;
        }

        M18Plan Aim(Vector3 aim, float pair, M18ObjectSense item)
        {
            // The model consumes a wrist-space condition. Put the intended
            // contact patch, rather than the joint, at the intercept.
            Vector3 corrected = item.Palm(side).WristGoal(aim) + (side > 0 ? left : right).Correction;
            float reach = Mathf.Clamp(.66f + .82f * corrected.z + .52f * corrected.y, .59f, .95f);
            float lift = Mathf.Clamp(.08f + corrected.y * 3.7f + (.81f - reach), -.46f, .70f);
            float offset = pair == 0 ? 0 : Mathf.Clamp((corrected.x - side * .048f) / .094f, -1, 1);
            float depth = Mathf.Clamp(.62f + 7.4f * (corrected.z - .22f), -.80f, 1);
            float low = Mathf.Clamp01((.015f - corrected.y) / .15f);
            float far = Mathf.Clamp01((corrected.z + .29f * Mathf.Abs(corrected.x) - .15f) / .18f);
            float bend = Mathf.Clamp01(.04f + low * (.53f + .40f * far));
            float incline = Mathf.Clamp01(.11f + .43f * low + .44f * far);
            float spread = pair > 0 ? Mathf.Clamp(1.7f * Mathf.Abs(aim.x) - .68f, -.65f, -.05f)
                : Mathf.Clamp((side * corrected.x - .15f) * 5.5f, -.74f, .92f);
            return new M18Plan { Focus = M18Focus.Object, Motive = "intercept", Result = "none",
                Reach = reach, Lift = lift, Spread = spread, Pair = pair, Side = side,
                Offset = offset, Depth = depth, Bend = bend, Incline = incline, HoldTravel = true };
        }

        // Only one revision can consume the remaining reach. Preserve the
        // existing trial's progress, stall limits and lead hand. New evidence
        // can recruit a free second hand, never switch wrists in mid-air.
        public void Reconsider(M18ObjectSense item, float progress, bool otherFree, ref M18Plan trial)
        {
            if (!active || adjusted || !item.Valid || progress > .32f || speed > .50f ||
                Vector3.Distance(item.Position, lastAttempt) < .04f) return;
            float remaining = Mathf.Lerp(.54f, .24f, Mathf.Clamp01(progress / .32f));
            Vector3 next = Predict(item, remaining);
            Vector3 change = next - lastAim;
            if (change.magnitude < .065f || next.x * side < -.11f || next.z < .055f ||
                Mathf.Abs(next.x) > .36f || Mathf.Abs(next.y) > .26f) return;
            Vector3 revised = lastAim + Vector3.ClampMagnitude(change, .135f);
            float pair = trial.Pair;
            if (pair == 0 && otherFree && Mathf.Abs(revised.x) < .10f && progress < .19f)
                pair = Mathf.Clamp(.52f + speed, .62f, .82f);
            M18Plan proposal = Aim(revised, pair, item);
            if (!new M18Goal(trial).Differs(new M18Goal(proposal))) return;
            CommitRevision(ref trial, proposal, revised, progress);
        }

        void CommitRevision(ref M18Plan trial, M18Plan proposal, Vector3 revised, float progress)
        {
            proposal.Revision = proposal.Pair > 0 && !paired ? "assist" : "redirect";
            proposal.Revisions = trial.Revisions + 1;
            proposal.RevisionProgress = progress;
            proposal.ProbeValue = trial.ProbeValue;
            proposal.ProbeDecisive = trial.ProbeDecisive;
            proposal.ReboundValue = trial.ReboundValue;
            proposal.ReboundDecisive = trial.ReboundDecisive;
            trial = proposal;
            trial.Adjusted = adjusted = true;
            paired = trial.Pair > 0;
            lastAim = revised;
            lastVelocity = velocity;
        }

        bool ParticipatingContact(M18ObjectSense item)
        {
            if (!item.Valid || !(item.Impulse > .001f && item.Impulse < float.PositiveInfinity) ||
                !(item.HitSide == side || (paired && item.HitSide == -side))) return false;
            ContactSide = item.HitSide;
            return true;
        }

        public string Measure(M18ObjectSense item, bool raised)
        {
            if (!active || !item.Valid) return "lost";
            float gap = side > 0 ? item.LeftGap : item.RightGap;
            if (raised && gap < closest)
            {
                closest = gap;
                bestError = item.Position - item.ContactPoint(side);
            }
            if (ParticipatingContact(item)) return "deflected";
            if (item.Position.z < .005f ||
                ((!Responsive || !raised) && Vector3.Distance(lastAttempt, item.Position) > .28f))
                return "escaped";
            return null;
        }

        public void End(string result)
        {
            if (!active) return;
            active = false;
            // The last body sample may land just after this 4 Hz decision.
            // Release the target now, but defer negative credit by one read.
            confirming = result == "raised";
            if (!confirming) Record(result);
        }

        public M18Plan? Confirm(M18ObjectSense item)
        {
            if (!confirming) return null;
            confirming = false;
            bool hit = ParticipatingContact(item);
            if (item.Valid) Record(hit ? "deflected" : "raised");
            return new M18Plan {
                Focus = hit ? M18Focus.Object : M18Focus.None,
                Motive = hit ? "follow" : "release", Side = hit ? side : 0,
                ContactSide = hit ? ContactSide : 0,
                Result = hit ? "late-contact" : item.Valid ? "miss" : "lost"
            };
        }

        void Record(string result)
        {
            bool impact = result == "deflected";
            if (!impact && result != "raised" && result != "escaped" && result != "blocked") return;
            // Muscle load belongs to the effort. Familiarity with a hit
            // belongs to the hand that actually made it, even on release.
            ref Estimate lead = ref (side > 0 ? ref left : ref right);
            if (!impact && closest < .32f)
                lead.Correction = Vector3.ClampMagnitude(.70f * lead.Correction + .47f * bestError, .125f);
            lead.Fatigue = Mathf.Clamp01(lead.Fatigue + (impact ? .30f : .68f));
            int experienced = impact ? ContactSide : side;
            ref Estimate arm = ref (experienced > 0 ? ref left : ref right);
            arm.PreviousAim = lastAim;
            arm.PreviousVelocity = lastVelocity;
            arm.Familiarity = Mathf.Lerp(arm.Familiarity, 1, impact ? .34f : .52f);
            familiarity = Mathf.Clamp01(familiarity + (impact ? .28f : .51f));
        }
    }
}
#endif
