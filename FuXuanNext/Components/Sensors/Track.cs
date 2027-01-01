using Next.Contracts;
using Next.Runtime;

namespace Examples.Sensors;

[Export("sensor.track")]
public sealed class Track : Component
{
    private readonly Output<Observation> _observation;
    public Track() => _observation = Out<Observation>("observation", "/local/target");

    public override void Tick(long tick) =>
        _observation.Write(new Observation((int)(tick / Period % 5) * 4 + 8));
}
