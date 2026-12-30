using UnityEngine;

// Bind imported contacts in the authored pose. Keep the original courtyard
// entry for isolated comparisons and calibrate radii only once per instance.
public static class H34Cloth
{
    public static FuXuanSpringBone Bind(GameObject body) => Bind(body, true);

    internal static FuXuanSpringBone Bind(GameObject body, bool calibrate)
    {
        if (!body) throw new System.ArgumentNullException(nameof(body));
        if (body.TryGetComponent<FuXuanSpringBone>(out var existing)) return existing;

        var cloth = body.AddComponent<FuXuanSpringBone>();
        if (calibrate) cloth.InitializeCalibrated(body);
        else cloth.Initialize(body);
        return cloth;
    }
}

public partial class FuXuanSpringBone
{
    internal bool HasDrapeAnchors => HasOfficialPhysicsSpec && _nodes.Exists(n => n.FollowsAnimatedPose && n.Bone);

    internal void InitializeCalibrated(GameObject body)
    {
        Initialize(body);
        if (!HasOfficialPhysicsSpec) return;

        // Initialize already transforms the capsule endpoints and measures the
        // strand lengths in world space. The spec radii are still model-local.
        // The first normal Step fits contacts after the committed arms lower.
        float scale = Mathf.Abs(body.transform.lossyScale.x);
        foreach (var capsule in _colliders) capsule.Radius *= scale;
        foreach (var node in _nodes) node.Radius *= scale;
#if UNITY_EDITOR || FX_DAILY
        foreach (var trim in _sleeveTrim) trim.TrimRadius *= scale;
#endif
    }
}
