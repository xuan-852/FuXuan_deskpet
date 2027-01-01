using Next.Contracts;
using Next.Runtime;

namespace Examples.Direct;

[Export("policy.direct")]
public sealed class Direct : Component
{
    private readonly Input<Observation> _target;
    private readonly Output<Goal> _goal;
    public Direct()
    {
        _target = In<Observation>("target", "/local/target", maxAge: 3);
        _goal = Out<Goal>("goal", "/display/request");
    }

    public override void Tick(long tick) => _goal.Write(new Goal(_target.Read().Position));
}
