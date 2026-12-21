#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // The same choice, observation and outcome accounting as M18. These
    // refinements change only the spatial condition offered to the worker.
    sealed partial class M18Play
    {
        Vector3 previousPatch, revisionPatch, revisionObject;
        float previousGap, bestGap, available;

        Vector3 Patch(M18ObjectSense item) => item.ContactPoint(side);

        float Gap(M18ObjectSense item) => paired ? Mathf.Min(item.LeftGap, item.RightGap)
            : side > 0 ? item.LeftGap : item.RightGap;

        // A predictable pass on one side favours a single free hand.
        // Crossing towards the midline, uncertainty and spare effort can
        // justify preparing both arms before the pass.
        float Prepare(M18ObjectSense item, Vector3 aim, float room, float uncertainty,
            float reserve, bool otherFree)
        {
            previousPatch = revisionPatch = Patch(item);
            revisionObject = item.Position;
            available = reserve;
            float inward = Mathf.Clamp01(-side * velocity.x / .18f);
            float burden = (side > 0 ? right : left).Fatigue;
            float need = room * (.51f + .39f * uncertainty) + .22f * inward +
                .13f * surprise - .24f * (1 - reserve) - .19f * burden;
            float pair = otherFree && need > .72f && Mathf.Abs(aim.x) < .19f
                ? Mathf.Clamp(.39f + .37f * need, .61f, .90f) : 0;
            paired = pair > 0;
            previousGap = bestGap = Gap(item);
            return pair;
        }

        // A near, incoming object can be met with a shorter reach. Following
        // a receding object costs more, particularly with a fatigued arm.
        void ScaleEffort(ref M18Plan plan, Vector3 aim)
        {
            float radial = Vector3.Dot(velocity, aim.normalized);
            float distance = Mathf.Clamp01((aim.magnitude - .14f) / .23f);
            float fatigue = (side > 0 ? left : right).Fatigue;
            float extension = Mathf.Clamp01(distance + 1.4f * radial + .26f * (available - .6f) - .30f * fatigue);
            plan.Reach = Mathf.Clamp(plan.Reach + .17f * (extension - .58f), .53f, .97f);
            plan.Incline = Mathf.Clamp01(plan.Incline * (.65f + .48f * extension));
            plan.Bend = Mathf.Clamp01(plan.Bend * (.72f + .36f * extension));
        }

        // False means the opportunity has physically moved out of reach.
        // Only a submitted lift authorises a change. The observed forearm
        // gap takes precedence over a hand forecast near contact.
        public bool Continue(M18Input s, float progress, bool otherFree, float budget, ref M18Plan trial)
        {
            var item = s.Item;
            Vector3 hand = Patch(item);
            Vector3 travel = hand - previousPatch;
            previousPatch = hand;
            float gap = Gap(item);
            float opening = gap - previousGap;
            previousGap = gap;
            if (progress < .12f) return true;
            bestGap = Mathf.Min(bestGap, gap);
            float raised = Mathf.Clamp01((progress - .12f) / .48f);
            // Lead the observation by inference and a short continuation.
            // An unknown latency should not suggest instantaneous execution.
            float latency = s.GoalLeadSeconds > 0 && !float.IsInfinity(s.GoalLeadSeconds)
                ? Mathf.Max(.20f, s.GoalLeadSeconds) : .38f;
            float horizon = Mathf.Min(.60f, latency + Mathf.Lerp(.14f, .05f, raised));
            Vector3 next = Predict(item, horizon);
            bool unavailable = !paired && !otherFree;
            if (gap > .085f && opening > -.01f &&
                ((Outside(item.Position, unavailable) && Outside(next, unavailable)) ||
                 (bestGap < .08f && gap > bestGap + .07f && opening > .035f &&
                  Vector3.Dot(next - item.Position, item.Position - hand) > 0)))
                return false;

            // Do not invalidate a correction still in flight, or issue
            // another with no room to observe it. Withdrawal has priority.
            if ((trial.Revisions > 0 && s.GoalPending) || budget < latency + .25f ||
                gap < .023f || speed > .57f || Outside(next, unavailable) || next.z < .035f ||
                trial.Revisions >= 2) return true;

            // If the measured hand and the object are already converging
            // inside the publication window, let that motion play out.
            // This is never an impact. Only Measure/Confirm can award one.
            Vector3 separation = item.Position - hand;
            Vector3 relative = velocity - travel * 4;
            float nearest = Mathf.Clamp(-Vector3.Dot(separation, relative) /
                Mathf.Max(.0001f, relative.sqrMagnitude), 0, latency);
            if (opening < -.01f && gap < .13f && nearest > 0 &&
                (separation + relative * nearest).magnitude < .075f) return true;

            // A revision must have had a chance to act before another is
            // requested. Repeated reads of a stalled hand cannot relaunch it.
            if (trial.Revisions > 0 &&
                ((hand - revisionPatch).magnitude < .04f ||
                 (item.Position - revisionObject).magnitude < .035f)) return true;

            Vector3 lead = hand + Vector3.ClampMagnitude(travel * (horizon * 4), .09f);
            Vector3 residual = next - lead;
            if (residual.magnitude < .05f && opening <= 0) return true;
            // Compensate for a measured shortfall only as extension slows.
            float shortfall = raised * Mathf.Clamp01(1 - travel.magnitude / .14f);
            Vector3 shift = next - lastAim + Vector3.ClampMagnitude(residual, .10f) * (.45f * shortfall);
            float tolerance = trial.Revisions == 0 ? .042f : .065f;
            bool recruit = !paired && otherFree && progress < .47f && Mathf.Abs(next.x) < .135f &&
                side * next.x < .085f && (side * velocity.x < -.055f || side * next.x < -.04f);
            if (!recruit && shift.magnitude < tolerance) return true;
            Vector3 revised = lastAim + Vector3.ClampMagnitude(shift, Mathf.Lerp(.145f, .085f, raised));
            float pair = recruit ? Mathf.Clamp(.54f + speed - .12f * raised, .56f, .80f) : trial.Pair;
            var proposal = Aim(revised, pair, item);
            ScaleEffort(ref proposal, revised);
            if (!new M18Goal(trial).Differs(new M18Goal(proposal))) return true;
            proposal.Motive = trial.Motive;
            CommitRevision(ref trial, proposal, revised, progress);
            revisionPatch = hand;
            revisionObject = item.Position;
            if (recruit) previousGap = bestGap = Gap(item);
            return true;
        }

        bool Outside(Vector3 point, bool unilateral) =>
            Mathf.Abs(point.x) > .43f || Mathf.Abs(point.y) > .29f || point.z > .51f ||
            point.z < .01f || side * point.x < (unilateral ? -.105f : -.22f);
    }
}
#endif
