namespace Next.Contracts;

// Measurements and affordances from the current resident. Driver state is supplied
// separately from presentation. No host reference, delegates, text or image payloads.
public struct ResidentObservation
{
    public ObservationKey Key;
    public bool Valid, OnGround, Free, Stable, Walking, Cancel, Call, Away, Revoked, GoalPending;
    public bool Private, Blocked, Flow, WorkFlow, QuietClear, CanUseHands, Room, PrivateMove, Studio, Attentive;
    public long Target, Workshop;
    public float Facing, LeftProgress, RightProgress, Salience, Curiosity, Absorption, RestDrive, SpaceNeed, WorkshopStep;
    public MotorObservation Motor;
}

public struct MotorObservation
{
    public long Ticket, Epoch, Target, Workshop;
    public int Requested, Published;
    public bool Admitted, Witnessed;
    public ActivityReceipt Result;
}

// This is an authorization to submit a plan to the existing work/skill arbiter.
// A withdrawal, a refusal and a completed gesture are distinct occurrences.
public readonly record struct ResidentPermit(ObservationKey Key, ActivityFrame Frame,
    ActivityDecision Decision, bool Private, bool AllowTravel);
