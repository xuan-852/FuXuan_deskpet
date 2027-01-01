using System;
using Next.Runtime;
using Next.Contracts;

namespace Next.Evidence;

// Only this adapter turns simulated presentation evidence into the previous interval's receipt.
// The selector never receives a dispatch, a body reference or a raw event.
[Export("evidence.witnessed")]
public sealed class ReceiptGate() : ReceiptPolicy(false);

// The source measures the previous presentation now, instead of forecasting it
// during the decision tick. Never treat dispatch alone as a reward.
[Export("evidence.measured")]
public sealed class MeasuredGate() : ReceiptPolicy(true);

public abstract class ReceiptPolicy : Component
{
    private readonly Input<ActivitySample> _sample;
    private readonly Input<ActivityDecision> _prior;
    private readonly Input<ActivityWitness> _witness;
    private readonly Input<BodyIntent>? _dispatch;
    private readonly Output<ActivityFrame> _result;
    private long _resident, _epoch, _lastSequence;
    private int _generation = -1;

    protected ReceiptPolicy(bool currentMeasurement)
    {
        _sample = In<ActivitySample>("sample", "/local/activity");
        _prior = In<ActivityDecision>("decision", "/activities/decision", 1, optional: true, previous: true, requireSource: true);
        if (currentMeasurement) _dispatch = Dispatched<BodyIntent>("dispatched", "/boundary/body");
        _witness = currentMeasurement
            ? In<ActivityWitness>("witness", "/presentation/measured", optional: true, requireSource: true)
            : In<ActivityWitness>("witness", "/presentation/witness", 1, optional: true, previous: true, requireSource: true);
        _result = Out<ActivityFrame>("frame", "/activities/frame");
    }

    public override void Tick(long tick)
    {
        var sample = _sample.Read();
        if (sample.Resident == _resident && sample.Input.Epoch < _epoch)
        {
            _result.Write(new ActivityFrame(sample, new CheckedReceipt(default, EvidenceStatus.OwnerMismatch)));
            return;
        }
        if (_resident != sample.Resident || _epoch != sample.Input.Epoch)
        {
            _resident = sample.Resident;
            _epoch = sample.Input.Epoch;
            _lastSequence = 0;
            _generation = -1;
        }
        var check = _prior.TryRead(out var prior) && _witness.TryRead(out var witness)
            ? Check(sample, prior, witness)
            : new CheckedReceipt(default, EvidenceStatus.Absent);
        _result.Write(new ActivityFrame(sample, check));
    }

    private CheckedReceipt Check(ActivitySample sample, ActivityDecision prior, ActivityWitness witness)
    {
        static CheckedReceipt Drop(EvidenceStatus reason) => new(default, reason);
        static bool Unit(float value) => value >= 0 && value <= 1;
        var input = sample.Input;
        var receipt = witness.Receipt;
        var choice = prior.Choice;
        if (input.Revoked) return Drop(EvidenceStatus.Revoked);
        if (_dispatch != null && (!_dispatch.TryRead(out var sent) || sent.Kind != BodyIntentKind.Activity ||
            sent.Key != new ObservationKey(prior.Resident, sample.Seed, prior.Epoch, prior.Now) ||
            sent.Choice.Ticket != choice.Ticket || sent.Choice.Target != choice.Target ||
            sent.Workshop != prior.Workshop)) return Drop(EvidenceStatus.Unseen);
        if (prior.Resident != _resident || witness.Resident != _resident ||
            prior.Epoch != _epoch || witness.Epoch != _epoch) return Drop(EvidenceStatus.OwnerMismatch);
        if (!choice.Active || receipt.Ticket <= 0 || receipt.Ticket != choice.Ticket)
            return Drop(EvidenceStatus.TicketMismatch);
        if (witness.Target != choice.Target ||
            choice.Target > 0 && (!input.CanObserve || input.Target != choice.Target))
            return Drop(EvidenceStatus.TargetGone);
        if (witness.Workshop != prior.Workshop || prior.Workshop > 0 && input.WorkshopId != prior.Workshop)
            return Drop(EvidenceStatus.WorkshopGone);
        if (witness.Sequence <= _lastSequence) return Drop(EvidenceStatus.Duplicate);
        if (!double.IsFinite(witness.MeasuredAt) || !double.IsFinite(input.Now) || !double.IsFinite(prior.Now) ||
            input.Now <= prior.Now || witness.MeasuredAt < prior.Now || witness.MeasuredAt > input.Now ||
            input.Now - witness.MeasuredAt > (double)Period / TickHz + 1e-9)
            return Drop(EvidenceStatus.OutOfOrder);
        if (receipt.Status is < ReceiptStatus.Measured or > ReceiptStatus.Withheld) return Drop(EvidenceStatus.Invalid);

        if (witness.Requested < 0 || witness.Dispatched < 0 || witness.Requested < _generation ||
            witness.Dispatched < _generation)
            return Drop(EvidenceStatus.OldGeneration);
        if (witness.Dispatched != witness.Requested) return Drop(EvidenceStatus.Unseen);

        CheckedReceipt result;
        // Cancellations need an in-generation command but no presentation. Strip any claimed benefit.
        if (receipt.Status is ReceiptStatus.Interrupted or ReceiptStatus.Withheld)
            result = new(new ActivityReceipt { Ticket = choice.Ticket, Status = receipt.Status }, EvidenceStatus.Control);
        else if (receipt.Status == ReceiptStatus.Pending || sample.GoalPending && !receipt.Failed)
            result = new(new ActivityReceipt { Ticket = choice.Ticket, Status = ReceiptStatus.Pending }, EvidenceStatus.Pending);
        else
        {
            if (!witness.Presented || witness.Requested != witness.Published) return Drop(EvidenceStatus.Unseen);
            if (!Unit(receipt.Progress) || !Unit(receipt.Information) || !Unit(receipt.Recovery) || !Unit(receipt.Relief) ||
                receipt.Failed && receipt.Finished)
                return Drop(EvidenceStatus.Invalid);
            result = new(receipt, EvidenceStatus.Accepted);
        }

        // A rejected sample must never invalidate the next legitimate measurement.
        _lastSequence = witness.Sequence;
        _generation = witness.Requested;
        return result;
    }
}
