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
    bool Fresh, bool Continuation = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public StagePoint Position => new(X, Y);
}

public struct DesktopFacts
{
    public ObservationKey Key;
    public bool Granted, Windows, Region, Ambient;
    public bool OffStage, HasCaret, HasWindowPulse;
    public uint InputClock;
    public int Column, Row; // 64 by 36 stage grid, ignored off stage
    public float CaretX, CaretY, PulseX, PulseY;
    public Subject Subject;

    [System.Text.Json.Serialization.JsonIgnore] public readonly PointerCell Cell => new(Column, Row);
    [System.Text.Json.Serialization.JsonIgnore] public readonly StagePoint Caret => new(CaretX, CaretY);
    [System.Text.Json.Serialization.JsonIgnore] public readonly StagePoint Pulse => new(PulseX, PulseY);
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

// Only the joined observation is published on /world/body. A revoked frame
// retains the scheduling key so consumers can retire the right resident's work.
public readonly struct MeasuredBody
{
    public BodyFacts Facts { get; }
    public ObservationKey Key => Facts.Key;
    public Metres LeftRoom => new(Facts.LeftRoom);
    public Metres RightRoom => new(Facts.RightRoom);
    public YawDegrees Yaw => new(Facts.Yaw);

    private MeasuredBody(BodyFacts facts) => Facts = facts;
    public static MeasuredBody Revoked(ObservationKey key) => new(new BodyFacts { Key = key });

    public static bool TryMeasure(BodyFacts b, out MeasuredBody body)
    {
        body = Revoked(b.Key);
        if (!b.Key.Valid || !b.Valid || !b.OnGround || !float.IsFinite(b.Yaw) ||
            !float.IsFinite(b.LeftProgress) || !float.IsFinite(b.RightProgress) ||
            !float.IsFinite(b.LeftRoom) || !float.IsFinite(b.RightRoom) ||
            b.LeftRoom < 0 || b.RightRoom < 0 || b.WorkshopId < 0 ||
            b.WalkingDirection is < -1 or > 1 ||
            !(b.Curiosity is >= 0 and <= 1 && b.Absorption is >= 0 and <= 1 && b.RestDrive is >= 0 and <= 1))
            return false;

        // Sensor-only feeds may omit geometry. An actor with movement or
        // autonomy permissions always needs a measured, bounded stage.
        if (!b.Layout.Valid && (b.Free || b.CanYield || b.Room || b.Walking ||
            b.WalkingDirection != 0 || b.ProposedPixels != 0 || !b.Layout.IsEmpty)) return false;
        if (b.Layout.Valid && !float.IsFinite(b.Layout.Width / b.Layout.PixelsPerMetre)) return false;
        long goal = (long)b.Layout.Center + b.ProposedPixels;
        if (goal < b.Layout.MinCenter || goal > b.Layout.MaxCenter) return false;
        body = new MeasuredBody(b);
        return true;
    }
}

public readonly record struct StageSense(ObservationKey Key, bool Revoked, bool Away, bool Flow,
    WorkSample Work, float Pointer, float Bearing, Subject Subject, bool PulseMatches,
    bool Windows = false, bool Region = false);

public readonly record struct AttentionTarget(ObservationKey Key, SubjectKind Kind, long Id,
    float X, float Y, float Salience, bool Preview)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public StagePoint Position => new(X, Y);
}

public readonly record struct LocalContext(ObservationKey Key, bool Private, bool Shared, bool Blocked,
    bool Flow, bool QuietClear, bool ReadyToLook, float Pointer);
