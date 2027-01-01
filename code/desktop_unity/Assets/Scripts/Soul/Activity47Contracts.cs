namespace FuXuanPet.Soul
{
    // One local observation per decision. Now is monotonic seconds.
    // Target is an opaque, currently authorised screen identity (>0), never a coordinate.
    // CanMove/CanCreate grant admission. Revoked preempts every activity.
    // Flow with explicit CanObserve may admit a glance even without body permission.
    public struct Activity47Input
    {
        public double Now;
        public long Epoch, Target;
        // Zero means no live field. This is the original creation ticket,
        // independent of subsequent motor tickets and of the visual target.
        public long WorkshopId;
        // Requested leftward clearance (metres) to fit a *new* exhibit.
        // Never a command or permission to override a workspace veto.
        public float WorkshopStep;
        public bool Allowed, Revoked, Stable, HandsFree, CanMove, CanCreate, CanObserve, Flow, Walking;
        // Some close-to-face motions require a clearer arm path. This must
        // never block watching, relaxing or working on an open object.
        public bool PostureBlocked;
        // A measured free work area allows quiet presence during flow only.
        public bool QuietClear51;
        public float Curiosity, RestDrive, Absorption, Load, Salience, SpaceNeed;
    }

    // Unit interval. Energy is capacity, Fatigue is current effort burden.
    public struct Activity47State
    {
        public float Energy, Sleepiness, Stiffness, Interest, Engagement, Fatigue;
    }

    // Only Measured may convey a result. Pending retains the ticket, while an
    // interruption or an admission veto releases it without teaching failure.
    public enum Activity47Status { Measured, Pending, Interrupted, Withheld }

    // Receipt for the PREVIOUS decision, submitted once per new sample.
    // Progress is cumulative motor progress [0,1] for this ticket.
    // Recovery, Information, Relief are observed INCREMENTS [0,1] since the
    // previous sample, not rates or totals. They denote restored capacity,
    // information gained and reduced stiffness respectively. Finished closes
    // the action, but does not imply any of those benefits.
    public struct Activity47Receipt
    {
        public long Ticket;
        public float Progress, Recovery, Information, Relief;
        public bool Finished, Failed;
        public Activity47Status Status;
    }

    public struct Activity47Choice
    {
        public string Id, Reason;
        public long Ticket, Target;
        public float Score, Progress, Engagement;
        public bool Active, Started, Resumed, Authoritative, Continuous;
    }

    // One terminal event per Step. Ticket == 0 means no transition this sample.
    public struct Activity47End
    {
        public string Id, Reason;
        public long Ticket, Target;
        public float Progress, Recovery, Information, Relief;
    }

    // default means unavailable. All scores are unit estimates except the
    // explicit second limits. CompletionGraceSeconds allows a skill to
    // observe its result after full motor progress, without awarding it. Zero budget permits sustained activity,
    // zero stall time is for passive presence without a motor receipt.
    public struct Activity47Offer
    {
        public bool Available, Resumable, NeedsWorkshop, AwaitChangeOnMiss;
        public long Target;
        public float Appeal, Recovery, Information, Relief, Cost, Commitment, Repeat;
        public float StallSeconds, BudgetSeconds, CompletionGraceSeconds;
    }

    // Implementations are pure. Per-resident state is owned by Activity47.
    public interface IActivity47
    {
        string Id { get; }
        Activity47Offer Offer(Activity47Input input, Activity47State state, bool continuing);
    }

    public static class Activity47Ids
    {
        public const string Quiet = "quiet", Rest = "rest", Observe = "observe", Move = "move";
        public const string Starlight = "starlight", Stretch = "stretch", Cover = "cover", Support = "support";
    }
}
