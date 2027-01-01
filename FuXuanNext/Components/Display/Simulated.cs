using System;
using Next.Contracts;
using Next.Runtime;

namespace Examples.Display;

[Export("display.simulated")]
public sealed class Simulated : Component
{
    private readonly Input<Goal> _request;
    private readonly Output<Presented> _actual;
    private int _position;

    public Simulated()
    {
        _request = In<Goal>("request", "/display/request", maxAge: 1, optional: true);
        _actual = Out<Presented>("actual", "/display/presented");
    }

    public override void Tick(long tick)
    {
        // Hold last position through gaps. Publish the result even when different from the goal.
        if (_request.TryRead(out var goal))
            _position += Math.Clamp(goal.Position - _position, -2, 2);
        _actual.Write(new Presented(_position));
    }
}
