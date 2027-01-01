using Next.Contracts;
using Next.Runtime;

namespace Examples.Replay;

// A second provider, written independently. Tick 4 is missing. Tick 12 arrives late.
[Export("sensor.sparse")]
public sealed class Sparse : Component
{
    private readonly Output<Observation> _observation;
    public Sparse() => _observation = Out<Observation>("observation", "/local/target");

    public override void Tick(long tick)
    {
        switch (tick)
        {
            case 0: _observation.Write(new Observation(8)); break;
            case 8: _observation.Write(new Observation(16)); break;
            case 12: _observation.TryWrite(new Observation(12), 4); break;
            case 16: _observation.Write(new Observation(-8)); break;
        }
    }
}
