#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;

// Reuse the same measured worker. During its first stationary handoff, ease
// the arms from the previously committed pose according to joint distance.
static class SoftEntryMotor
{
    [FxExport("motion.soft-entry")]
    static FxUnit Create() => FxUnit.Provide("motion.soft-entry",FxDomain.Startup,FxRuntime.Worker,
        _ => new FxRuntime.MotorBinding((body,yaw,channels,root,review) =>
        {
            var motor = ResidentMotors.M17(body,yaw,channels,root,review);
            ((IResidentMotorSetup)motor).EaseFirstArms = true;
            return motor;
        }));
}
#endif
