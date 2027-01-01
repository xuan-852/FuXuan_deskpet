using System;
using System.Collections.Generic;
using Next.Runtime;
using Next.Contracts;

namespace Next.Selection;

[Export("planner.continuous51")]
public sealed class Selector : Component
{
    private readonly IReadOnlyList<FunctionBinding<ActivityQuery, ActivityOffer>> _bids;
    private readonly Input<ActivityFrame> _frame;
    private long _epoch;
    private double _time;
    private readonly Output<ActivityDecision> _decision;
    private ActivityLedger? _ledger;
    private long _resident;
    private int _seed;

    public Selector()
    {
        _bids = Collect<ActivityQuery, ActivityOffer>("/activities/bids");
        _frame = In<ActivityFrame>("frame", "/activities/frame");
        _decision = Out<ActivityDecision>("decision", "/activities/decision");
    }

    public override void Tick(long tick)
    {
        var (frame, evidence) = _frame.Read();
        if (frame.Resident <= 0) throw new InvalidOperationException("Missing resident identity.");
        if (_ledger == null || _resident != frame.Resident)
        {
            _ledger = new ActivityLedger(frame.Seed, _bids);
            _resident = frame.Resident;
            _seed = frame.Seed;
        }
        else
        {
            if (_seed != frame.Seed) throw new InvalidOperationException("Resident seed changed in place.");
            // A duplicated observation is not another opportunity to dispatch a ticket.
            // A new control epoch or immediate revocation must still preempt the current one.
            if (frame.Input.Epoch < _epoch ||
                frame.Input.Epoch == _epoch && !frame.Input.Revoked && frame.Input.Now <= _time) return;
        }
        _epoch = frame.Input.Epoch;
        _time = frame.Input.Now;
        var choice = _ledger.Step(frame.Input, evidence.Receipt);
        _decision.Write(new ActivityDecision(_resident, frame.Input.Epoch, frame.Input.Now, _ledger.Workshop,
            choice, _ledger.State, _ledger.LastEnd));
    }
}
