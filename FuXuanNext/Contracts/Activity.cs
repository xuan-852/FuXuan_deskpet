using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Next.Contracts;

// Values at the activity boundary. Target is an opaque permitted identity, never a coordinate.
// A workshop has a separate identity which persists across motor tickets.
public struct ActivityInput
{
    public double Now;
    public long Epoch, Target, WorkshopId;
    public float WorkshopStep;
    public bool Allowed, Revoked, Stable, HandsFree, CanMove, CanCreate, CanObserve, Flow, Walking;
    public bool PostureBlocked, QuietClear51;
    public float Curiosity, RestDrive, Absorption, Load, Salience, SpaceNeed;
}

public struct ActivityState
{
    public float Energy, Sleepiness, Stiffness, Interest, Engagement, Fatigue;
}

public readonly record struct ActivityQuery(ActivityInput Input, ActivityState State, bool Continuing);

public struct ActivityOffer
{
    public bool Available, Resumable, NeedsWorkshop, AwaitChangeOnMiss;
    public long Target;
    public float Appeal, Recovery, Information, Relief, Cost, Commitment, Repeat;
    public float StallSeconds, BudgetSeconds, CompletionGraceSeconds;
}

// Keep identifiers lossless across the unmanaged boundary. Never hash an unknown action into an enum.
internal struct Identifier
{
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Data { }
    private Data _data;
    private byte _length;

    public Identifier(string? text)
    {
        if (text == null) return;
        if (text.Length > 64) throw new ArgumentException("Activity identifiers allow at most 64 ASCII characters.");
        _length = (byte)(text.Length + 1);
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref _data, 1));
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] > 127) throw new ArgumentException("Non-ASCII activity identifier.");
            bytes[i] = (byte)text[i];
        }
    }

    public readonly string? Text
    {
        get
        {
            if (_length == 0) return null;
            var data = _data;
            return Encoding.ASCII.GetString(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref data, 1)).Slice(0, _length - 1));
        }
    }
}

public struct ActivityChoice
{
    private Identifier _id, _reason;
    public string? Id { readonly get => _id.Text; set => _id = new(value); }
    public string? Reason { readonly get => _reason.Text; set => _reason = new(value); }
    public long Ticket, Target;
    public float Score, Progress, Engagement;
    // Authoritative means the winner within this graph. There is no actuator output in P2.
    public bool Active, Started, Resumed, Authoritative, Continuous;
}

public struct ActivityEnd
{
    private Identifier _id, _reason;
    public string? Id { readonly get => _id.Text; set => _id = new(value); }
    public string? Reason { readonly get => _reason.Text; set => _reason = new(value); }
    public long Ticket, Target;
    public float Progress, Recovery, Information, Relief;
}

public enum ReceiptStatus { Measured, Pending, Interrupted, Withheld }

public struct ActivityReceipt
{
    public long Ticket;
    public float Progress, Recovery, Information, Relief;
    public bool Finished, Failed;
    public ReceiptStatus Status;
}

public readonly record struct ActivitySample(long Resident, int Seed, ActivityInput Input, bool GoalPending = false);
public readonly record struct ActivityDecision(long Resident, long Epoch, double Now, long Workshop, ActivityChoice Choice, ActivityState State, ActivityEnd End);

// The body adapter has to say which request actually reached presentation.
// Sequence numbers order incremental benefits within one resident and control epoch.
public readonly record struct ActivityWitness(long Resident, long Epoch, long Sequence, long Target,
    long Workshop, double MeasuredAt, int Dispatched, int Requested, int Published, bool Presented, ActivityReceipt Receipt);

public enum EvidenceStatus
{
    Absent, Accepted, Pending, Control, OwnerMismatch, TicketMismatch, TargetGone,
    WorkshopGone, Invalid, Duplicate, OldGeneration, Unseen, Revoked, OutOfOrder, Recorded
}

// Keep an approved receipt and the exact sample it was approved against indivisible.
public readonly record struct ActivityFrame(ActivitySample Sample, CheckedReceipt Prior);

public readonly record struct CheckedReceipt(ActivityReceipt Receipt, EvidenceStatus Status)
{
    public string Disposition => Status.ToString();
}
