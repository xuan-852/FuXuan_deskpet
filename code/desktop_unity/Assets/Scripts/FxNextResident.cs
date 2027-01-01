#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using Next.Contracts;
using ResidentObservation = Next.Contracts.ResidentObservation;
using Next.Host;
using Next.Runtime;

namespace FuXuanPet.Core.M4
{
    public partial struct M18Input
    {
        internal MotorObservation NextMotor;
    }
    public partial struct M18Plan
    {
        internal NextDecisionStamp Next;
    }

    internal struct NextDecisionStamp
    {
        public bool Enabled, Shadow, InputDiff, ChoiceDiff, HasPermit;
        public long Step, Instance, Ticket;
        public string State, Fault, Evidence, Activity, End;
        public bool MayTravel;
    }
}

// These role ports bind the machine's chosen implementations to a fresh graph
// per resident. Query keys must match the existing skill executors exactly.
internal sealed class FxNextResident : IOwnedResidentPlan
{
    static readonly FxPort<string> Source = new FxPort<string>("next/source");
    static readonly FxPort<string> Project = new FxPort<string>("next/project");
    static readonly FxPort<string> Feedback = new FxPort<string>("next/feedback");
    static readonly FxPort<string> Policy = new FxPort<string>("next/policy");
    static readonly FxPort<string> Submit = new FxPort<string>("next/submit");

    [FxExport("live.facts")] static FxUnit Facts() => Role("live.facts", Source);
    [FxExport("live.project")] static FxUnit Context() => Role("live.project", Project);
    [FxExport("live.evidence")] static FxUnit Witness() => Role("live.evidence", Feedback);
    [FxExport("live.policy51")] static FxUnit Rule() => Role("planner.continuous51", Policy, "live.policy51");
    [FxExport("live.submit")] static FxUnit Boundary() => Role("live.submit", Submit);
    static FxUnit Role(string id, FxPort<string> output, string alias = null) => FxUnit.Provide(alias ?? id, FxDomain.Startup, output, _ => id);

    [FxExport("planner.next")] static FxUnit Main() => Controller("planner.next", false);
    [FxExport("planner.compare")] static FxUnit Compare() => Controller("planner.compare", true);

    static FxUnit Controller(string id, bool shadow) => FxUnit.Define(id, FxDomain.Startup,
        new FxPort[] { FxActivity47.Catalog, Source, Project, Feedback, Policy, Submit, FxGraph.PhaseClock },
        new FxPort[] { FxRuntime.Brain, FxMind.SoulOwner, FxActivity47.Authority, FxActivity47.Mode },
        (data, publish) =>
        {
            if (!data.Read(FxGraph.PhaseClock)) throw new InvalidOperationException("Inactive phase clock");
            var entries = data.Read(FxActivity47.Catalog);
            var profile = ResidentProfile.Create(data.Read(Source), data.Read(Project), data.Read(Feedback),
                data.Read(Policy), data.Read(Submit), entries.Select(e => e.Provider));
            var abilities = entries.Select(e => e.Offer).ToArray();
            using (var probe = new ResidentController(profile, 0, typeof(RuntimeGraph).Assembly))
            {
                var next = probe.Inspect().Order.SelectMany(n => n.Queries).Select(q => q.Key);
                if (!next.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(
                    abilities.Select(e => e.Id).OrderBy(x => x, StringComparer.Ordinal)))
                    throw new InvalidDataException("Next offer and execution catalog mismatch");
            }
            publish.Write(FxRuntime.Brain, new ResidentStrategy(ResidentPolicy.A, resident =>
            {
                var live = new FxNextResident(profile, resident.Seed, shadow ? abilities : null);
                return live.Decide;
            }));
            publish.Write(FxMind.SoulOwner, true);
            publish.Write(FxActivity47.Authority, true);
            publish.Write(FxActivity47.Mode, true);
        });

    readonly ResidentController controller;
    readonly Activity47 baseline;
    readonly int seed;

    internal FxNextResident(Profile profile, int seed, IActivity47[] reference)
    {
        this.seed = seed;
        controller = new ResidentController(profile, seed, typeof(RuntimeGraph).Assembly);
        if (reference != null) baseline = new Activity47(seed, reference, true, true);
    }

    internal static ResidentObservation Observe(M18Input s, int seed, long instance)
    {
        var d = s.Desktop;
        var c = s.Context47;
        return new ResidentObservation {
            Key = new ObservationKey(instance, seed, d.Control, d.Now),
            Valid = d.Valid, OnGround = d.OnGround, Free = s.Free, Stable = s.Stable,
            Walking = s.Walking, Cancel = s.Cancel, Call = s.Sense.Call, Away = s.Away,
            Revoked = s.Revoked, GoalPending = s.GoalPending, Private = c.Private, Blocked = c.Blocked,
            Flow = s.Sense.Flow, WorkFlow = c.Flow, QuietClear = c.QuietClear51,
            CanUseHands = c.Hands, Room = c.Move, PrivateMove = c.PrivateMove,
            Studio = c.Create, Attentive = c.Attentive, Target = c.Target, Workshop = c.WorkshopId,
            Facing = s.Facing, LeftProgress = s.LeftProgress, RightProgress = s.RightProgress,
            Salience = c.Salience, Curiosity = s.Drives.Curiosity, Absorption = s.Drives.Absorption,
            RestDrive = s.Drives.RestDrive, SpaceNeed = c.SpaceNeed, WorkshopStep = c.WorkshopStep,
            Motor = s.NextMotor
        };
    }

    internal M18Plan Decide(M18Input s)
    {
        var value = Observe(s, seed, controller.Incarnation);
        var result = controller.Step(value);
        var stamp = new NextDecisionStamp {
            Enabled = true, Step = controller.Sequence, Instance = controller.Incarnation,
            Shadow = baseline != null, State = controller.Status, Fault = controller.Fault, HasPermit = result.HasValue
        };
        var live = new M18Plan { Motive = "activity", Result = "none" };
        if (result is ResidentPermit permit)
        {
            var b = live.Decision47 = Convert(permit);
            stamp.Ticket = b.Choice.Ticket;
            stamp.Activity = b.Choice.Id;
            stamp.End = b.End.Reason;
            stamp.MayTravel = permit.AllowTravel;
            stamp.Evidence = permit.Frame.Prior.Status.ToString();
        }
        else
        {
            // Explicit retire: an empty, authoritative decision lets the body
            // release a prior studio, gaze or hand target through normal paths.
            live.Decision47 = new ActivityDecision47(
                new Activity47Input { Revoked = true, Now = value.Key.Now, Epoch = value.Key.Epoch },
                new Activity47Choice { Authoritative = true, Continuous = true, Id = "", Reason = "revoked" },
                default, default);
        }
        if (baseline != null)
        {
            var old = FxActivity47.Decide(baseline, s);
            var lhs = live.Decision47;
            var rhs = old.Decision47;
            stamp.InputDiff = !lhs.Input.Equals(rhs.Input);
            stamp.ChoiceDiff = lhs.Choice.Id != rhs.Choice.Id || lhs.Choice.Ticket != rhs.Choice.Ticket ||
                lhs.Choice.Target != rhs.Choice.Target || lhs.Choice.Active != rhs.Choice.Active ||
                lhs.Choice.Started != rhs.Choice.Started || lhs.Choice.Resumed != rhs.Choice.Resumed;
            // The control case is the only authoritative plan in compare mode.
            live = old;
        }
        live.Next = stamp;
        return live;
    }

    static ActivityDecision47 Convert(ResidentPermit permit)
    {
        var i = permit.Frame.Sample.Input;
        var c = permit.Decision.Choice;
        var s = permit.Decision.State;
        var e = permit.Decision.End;
        return new ActivityDecision47(
            new Activity47Input {
                Now=i.Now, Epoch=i.Epoch, Target=i.Target, WorkshopId=i.WorkshopId, WorkshopStep=i.WorkshopStep,
                Allowed=i.Allowed, Revoked=i.Revoked, Stable=i.Stable, HandsFree=i.HandsFree,
                CanMove=i.CanMove, CanCreate=i.CanCreate, CanObserve=i.CanObserve, Flow=i.Flow, Walking=i.Walking,
                PostureBlocked=i.PostureBlocked, QuietClear51=i.QuietClear51, Curiosity=i.Curiosity,
                RestDrive=i.RestDrive, Absorption=i.Absorption, Load=i.Load, Salience=i.Salience, SpaceNeed=i.SpaceNeed
            },
            new Activity47Choice {
                Id=c.Id, Reason=c.Reason, Ticket=c.Ticket, Target=c.Target, Score=c.Score,
                Progress=c.Progress, Engagement=c.Engagement, Active=c.Active, Started=c.Started, Resumed=c.Resumed,
                Authoritative=c.Authoritative, Continuous=c.Continuous
            },
            new Activity47State { Energy=s.Energy, Sleepiness=s.Sleepiness, Stiffness=s.Stiffness,
                Interest=s.Interest, Engagement=s.Engagement, Fatigue=s.Fatigue },
            new Activity47End { Id=e.Id, Reason=e.Reason, Ticket=e.Ticket, Target=e.Target, Progress=e.Progress,
                Recovery=e.Recovery, Information=e.Information, Relief=e.Relief });
    }

    public void Dispose() => controller.Dispose();
}
#endif
