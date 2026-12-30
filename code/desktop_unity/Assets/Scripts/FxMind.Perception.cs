#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;

public static class FxPerception
{
    // Native access and permission changes stay with the per-resident sensor.
    public static FxUnit Sensor(string id, Func<IDesktopSense> create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        return FxUnit.Provide(id,FxDomain.Startup,FxRuntime.SensorFactory,_=>create);
    }

    // Read exactly once, even for a quiet sample. A cue filter may attenuate
    // a valid pointer, never manufacture a cue, call or user permission.
    public static FxUnit Sense(string id, Func<M14Sense,float> cueWeight = null) =>
        FxUnit.Ingress(id,FxDomain.Observe,FxRuntime.Sense,x =>
        {
            var sensor=x.Source<IDesktopSense>();
            var raw=sensor.Read();
            if (cueWeight == null || sensor.IsSuppressed || sensor.IsAway || raw.Flow || raw.Strength <= 0)
                return raw;
            float weight=cueWeight(raw);
            if (!(weight >= 0 && weight <= 1))
                throw new InvalidOperationException("Invalid cue weight");
            return new M14Sense(raw.Flow,weight > 0 ? raw.Cue : 0,raw.Strength*weight,raw.Call);
        },FxRuntime.SensorFactory).WithBoundary(FxRuntime.Sense);
}
#endif
