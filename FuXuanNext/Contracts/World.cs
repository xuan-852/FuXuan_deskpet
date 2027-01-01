using System;

namespace Next.Contracts;

// One scheduling instant for one resident. An epoch is the local control generation.
public readonly record struct ObservationKey(long Resident, int Seed, long Epoch, double Now)
{
    public bool Valid => Resident > 0 && Epoch >= 0 && double.IsFinite(Now) && Now >= 0;
    public bool Follows(ObservationKey prior, double horizon = 1) =>
        prior.Valid && Resident == prior.Resident && Seed == prior.Seed && Epoch == prior.Epoch &&
        Now > prior.Now && Now - prior.Now <= horizon;
}

public enum SubjectKind { None, Window, Region, Ambient, Pointer, Caret }

// The adapter supplies a rechecked local subject and, separately, the strongest window pulse.
// A geometric match must be witnessed upstream. No title, handle, text, image or key code.
public readonly record struct Subject(SubjectKind Kind, float X, float Y, float Change,
    bool Fresh, bool Continuation = false);

public struct DesktopFacts
{
    public ObservationKey Key;
    public bool Granted, Windows, Region, Ambient;
    public bool OffStage, HasCaret, HasWindowPulse;
    public uint InputClock;
    public int Column, Row; // 64 by 36 stage grid, ignored off stage
    public float CaretX, CaretY, PulseX, PulseY;
    public Subject Subject;
}

// Physical measurements, operator limits and observations of the previous execution.
// Positive capabilities are opt-in. No behaviour or pose is selected here.
public struct BodyFacts
{
    public ObservationKey Key;
    public StageLayout Layout;
    public bool Valid, OnGround, Free, Stable, Settled, Walking, GoalPending, Cancel, Call;
    public bool Busy, Carrying, Supported, Engaged, Viewing, SuspendedTravel, Recall, HasCommand;
    public bool CanSample, CanYield, YieldReady, Accepted, Room, StayNearby, Independent, Minimal;
    public bool Declined, Available, HideLight, StudioAvailable, StudioClearance;
    public bool GlanceReady, WithinView, PrivateTravel;
    public int WalkingDirection, ProposedPixels;
    public long WorkshopId, PresentedTicket, PresentedTarget;
    public float Yaw, LeftProgress, RightProgress, LeftRoom, RightRoom, Curiosity, Absorption, RestDrive;
}

public readonly record struct StageSense(ObservationKey Key, bool Revoked, bool Away, bool Flow,
    WorkSample Work, float Pointer, float Bearing, Subject Subject, bool PulseMatches,
    bool Windows = false, bool Region = false);

public readonly record struct AttentionTarget(ObservationKey Key, SubjectKind Kind, long Id,
    float X, float Y, float Salience, bool Preview);

public readonly record struct LocalContext(ObservationKey Key, bool Private, bool Shared, bool Blocked,
    bool Flow, bool QuietClear, bool ReadyToLook, float Pointer);
