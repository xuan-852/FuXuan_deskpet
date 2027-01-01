using System;
using Next.Contracts;
using Next.Runtime;

namespace Examples.Witness;

// Offline fixture only. No OS or pose writes. Missing a grant emits no presentation.
[Export("witness.simulated")]
public sealed class SimulatedWitness : Component
{
    private readonly Input<ActivityDecision> _decision;
    private readonly Output<ActivityWitness> _witness;

    public SimulatedWitness()
    {
        _decision = In<ActivityDecision>("decision", "/activities/decision");
        _witness = Out<ActivityWitness>("witness", "/presentation/witness");
    }

    public override void Tick(long tick)
    {
        var decision = _decision.Read();
        var grant = decision.Choice;
        if (!grant.Active) return;
        int generation = checked((int)tick);
        var simulated = new ActivityReceipt
        {
            Ticket = grant.Ticket, Progress = Math.Min(1, grant.Progress + .125f)
        };
        _witness.Write(new ActivityWitness(decision.Resident, decision.Epoch, tick + 1, grant.Target,
            decision.Workshop, decision.Now, generation, generation, generation, true, simulated));
    }
}
