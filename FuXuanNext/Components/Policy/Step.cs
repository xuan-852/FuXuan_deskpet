using System;
using Next.Contracts;
using Next.Runtime;

namespace Examples.Policy;

[Export("policy.step")]
public sealed class Step : Component
{
    private readonly Input<Observation> _target;
    private readonly Input<Presented> _seen;
    private readonly Output<Goal> _goal;
    public Step()
    {
        _target = In<Observation>("target", "/local/target", maxAge: 3);
        _seen = In<Presented>("last", "/display/presented", maxAge: 1, optional: true, previous: true);
        _goal = Out<Goal>("goal", "/display/request");
    }

    public override void Tick(long tick)
    {
        if (!_seen.TryRead(out var prior) && tick != 0) return;
        int start = prior.Position;
        int request = _target.Read().Position;
        _goal.Write(new Goal(start + Math.Clamp(request - start, -1, 1)));
    }
}
