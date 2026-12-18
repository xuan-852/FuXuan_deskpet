using FuXuanPet.Core.M3;
using UnityEngine;

/// <summary>Last accepted locomotion sample. Reused between fixed ticks, never integrated into the pose.</summary>
public readonly struct ClothStageMotion
{
    private readonly int _center;
    public readonly float SpeedX;
    public readonly bool Walking;

    public ClothStageMotion(DesktopStageSpace stage, int center, bool peek, int clearance,
        Vector3 worldVelocity, float settledSpeed)
    {
        _center = center;
        // The overlay faces the camera. Reject outward speed at a hard limit, but
        // keep subpixel travel on ticks where rounding did not move the window.
        float vx = -worldVelocity.x;
        bool blocked = vx != 0f &&
            stage.ClampTravelStep(center, center + Mathf.Sign(vx), peek, clearance) == center;
        SpeedX = blocked ? 0f : vx;
        Walking = !blocked && worldVelocity.sqrMagnitude > settledSpeed * settledSpeed;
    }

    public bool Matches(int center) => center == _center;

    public static Vector2 Measure(Vector2 deltaMeters, float dt, ClothStageMotion? sample)
    {
        if (dt <= 0f) return Vector2.zero;
        return Vector2.ClampMagnitude(new Vector2(sample?.SpeedX ?? deltaMeters.x / dt, deltaMeters.y / dt), 4f);
    }
}
