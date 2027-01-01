#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Soul;

namespace FuXuanPet.Core.M4
{
    // Valid for a single decision interval. Only a pose callback may mark the
    // dispatched generation visible. Control changes retire the result, even
    // if a later worker publishes a generation with the same number.
    public struct ActivityExecution51
    {
        readonly long ticket, epoch;
        readonly int generation;
        readonly M18Plan plan;
        bool witnessed;

        public ActivityExecution51(long ticket, long epoch, int generation, FxRuntime.BodyPlan body)
        {
            this.ticket = ticket;
            this.epoch = epoch;
            this.generation = generation;
            witnessed = false;
            var p = body.Motion.Plan;
            // A replacement goal policy may attenuate a reach.
            if (p.Reach > 0)
            {
                var actual = body.Goal;
                if (actual.Reach <= 0 || actual.Side != p.Side) p = default;
                else
                {
                    p.Reach = actual.Reach;
                    p.Lift = actual.Lift;
                    p.Pair = actual.Pair;
                    p.Spread = actual.Spread;
                    p.Offset = actual.Offset;
                    p.Depth = actual.Depth;
                    p.Bend = actual.Bend;
                    p.Incline = actual.Incline;
                    p.Brace = actual.Brace;
                    p.Carrying = actual.Portable;
                }
            }
            plan = p;
        }

        public bool Witnessed => witnessed;

        // The open exhibit needs its lease during a turn. No target, wrist,
        // affect or pose parameters from an unpublished goal are exposed.
        public M18Plan Presented => witnessed ? plan : new M18Plan { Motive = plan.Motive };

        public bool Matches(long currentTicket, long control, int requested, int published) =>
            ticket > 0 && currentTicket == ticket && epoch == control && generation >= 0 &&
            generation == requested && requested == published;

        public bool Witness(long currentTicket, long control, int requested, int published)
        {
            bool first = !witnessed;
            witnessed = Matches(currentTicket, control, requested, published);
            return first && witnessed;
        }

        public bool CanMeasure(long currentTicket, long control, int requested, int published)
            => witnessed && Matches(currentTicket, control, requested, published);

        public static Activity47Receipt Stop(Activity47Choice choice, bool interrupted, bool failed)
        {
            if (!choice.Continuous || failed)
                return new Activity47Receipt { Ticket = choice.Ticket, Failed = true };
            return new Activity47Receipt { Ticket = choice.Ticket,
                Status = interrupted ? Activity47Status.Interrupted : Activity47Status.Withheld };
        }

        public static bool ClearForWork(R32Workspace.Layout body, R32Workspace.Sample sample,
            R32Workspace.ExitState state) =>
            body.Valid && sample.Valid && sample.Busy &&
            (state == R32Workspace.ExitState.Idle || state == R32Workspace.ExitState.Cleared) &&
            !R32Workspace.InWorkingZone(body,sample);

        public static bool QuietInFlow(Activity47Choice choice, Activity47Input input,
            FxRuntime.PlanDraft d, R32Workspace.Decision workspace, bool reserved)
        {
            var p = d.Plan;
            return choice.Continuous && choice.Authoritative && choice.Active && choice.Ticket > 0 &&
                choice.Id == Activity47Ids.Quiet && choice.Target == 0 && input.QuietClear51 &&
                input.Flow && input.Stable && !input.Walking && !input.Revoked &&
                !input.CanObserve && input.Target == 0 && !reserved && !workspace.Clearing &&
                workspace.RequestPixels == 0 && !d.PersonalDrive && !d.RoomFacing.HasValue &&
                d.Travel == 0 && d.Approach == 0 && p.Motive == "quiet" && p.HoldTravel &&
                p.Step == 0 && p.Turn == 0 && p.Reach == 0 && p.Brace == 0 && p.Pair == 0 &&
                !p.Carrying && !p.Desktop && p.Look == M18Focus.None && p.Focus == M18Focus.None;
        }
    }
}
#endif
