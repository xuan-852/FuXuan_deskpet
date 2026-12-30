#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Adjust a new request, never the sampled root, pose, or playback clock.
    // A large heading change from rest spends some of the prediction turning.
    public static class R32Launch
    {
        public static float Speed(float requested, float actual, float yaw, float target)
        {
            if (!(requested > .26f && requested <= 1.6f && actual >= 0 && actual < .16f &&
                  Mathf.Abs(yaw) <= 180 && Mathf.Abs(target) <= 180)) return requested;
            float turn = Mathf.Abs(Mathf.DeltaAngle(yaw, target));
            float across = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(24, 90, turn));
            float still = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.16f, .06f, actual));
            return Mathf.Lerp(requested, Mathf.Max(.26f, requested - .10f), across * still);
        }
    }
}
#endif
