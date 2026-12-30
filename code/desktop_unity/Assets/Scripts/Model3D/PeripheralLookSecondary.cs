#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

// At commit (order 19) these are the previous spring solve's local deflections.
// Read only, and only used for the isolated review. No new solve or bone write.
public partial class FuXuanSpringBone
{
    internal Vector3 GlanceSecondary(out Vector3 speed)
    {
        Vector3 peak = default;
        speed = default;
        foreach (var node in _nodes)
        {
            if (node.FollowsAnimatedPose || node.Bone == null) continue;
            int channel = node.Category == "ornament" ? 0 :
                node.Category == "twintail" || node.Category == "hair" ? 1 :
                node.Category == "sleeve" || node.Category == "outer_sleeve" ? 2 : -1;
            if (channel < 0) continue;
            peak[channel] = Mathf.Max(peak[channel], Quaternion.Angle(node.RestLocalRot,node.Bone.localRotation));
            speed[channel] = Mathf.Max(speed[channel],node.VelocityWorld.magnitude);
        }
        return peak;
    }
}
#endif
