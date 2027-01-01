#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // A startup recovery provider may additionally translate a visible facing
    // into a neutral probe. It receives no pose writer, timer or worker.
    internal interface IResidentResumeHeading
    {
        float Request(float visible, float frozen, int unsettled);
    }

    public static class R48Recovery
    {
        sealed class DirectHold : IResidentResumeHeading
        {
            public double? Delay(MotorRecoveryCause cause, int used) =>
                ResidentRecovery.Bounded(cause, used);

            public float Request(float visible, float frozen, int unsettled)
            {
                // Worker target = origin - request. The packet subtracts
                // origin, then Publish negates packet yaw for the stage.
                // A direct request therefore shares the visible pose's sign.
                if (unsettled == 0) return visible;

                // Repeating the same history and target is deterministic.
                // Search inside the existing 15 degree acceptance cone,
                // first reducing the turn from the committed branch. The
                // normal 11-tick movement and turn gates still apply.
                float toward = Mathf.DeltaAngle(visible, frozen) < 0 ? -1f : 1f;
                float offset = unsettled == 1 ? 4f : unsettled == 2 ? -4f : 8f;
                return Mathf.DeltaAngle(0, visible + toward * offset);
            }
        }

        [FxExport("motion.recovery48")]
        public static FxUnit Recovery() => FxUnit.Provide("motion.recovery48",
            FxDomain.Startup, FxRuntime.MotorRecovery, _ => new DirectHold().Delay);
    }
}
#endif
