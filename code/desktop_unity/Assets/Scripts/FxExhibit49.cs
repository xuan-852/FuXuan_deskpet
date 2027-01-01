#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using FuXuanPet.Core.M3;

// Screen X increases to the right. Side is the placement of one work in
// stage space, independent of where its observer subsequently walks.
public static class FxExhibit49
{
    public const float Clearance = 1.91f;
    public const float Distance = 1.12f;
    public const float Radius = .505f;

    internal static readonly FxPort<Func<float,float,int,int>> Layout =
        new FxPort<Func<float,float,int,int>>("stage/exhibit-side");

    [FxExport("stage.exhibit49")]
    static FxUnit Install() => FxUnit.Provide("stage.exhibit49", FxDomain.Startup, Layout, _ => Choose);

    // Keep the old working hand in a nearly even space. A locked side may
    // become unavailable, but an active or paused field can never flip.
    public static int Choose(float leftMetres, float rightMetres, int lockedSide = 0)
    {
        if (!(leftMetres >= 0 && rightMetres >= 0 &&
            leftMetres < float.PositiveInfinity && rightMetres < float.PositiveInfinity)) return 0;
        bool left = leftMetres > Clearance;
        bool right = rightMetres > Clearance;
        if (lockedSide != 0)
            return (lockedSide == -1 && left) || (lockedSide == 1 && right) ? lockedSide : 0;
        if (left && (!right || leftMetres > rightMetres + .18f)) return -1;
        return right ? 1 : 0;
    }

    public static bool Fits(DesktopStageSpace stage, float anchor, float actor,
        float ppm, float height, int side)
    {
        if (!(ppm > 0 && ppm < float.PositiveInfinity && height > 0 && height < float.PositiveInfinity &&
            actor >= stage.Left && actor < stage.Right && anchor >= stage.Left && anchor < stage.Right &&
            Mathf.Abs(actor-anchor) < 2.2f * ppm && (side == 1 || side == -1))) return false;
        return Choose((anchor-stage.Left)/ppm, (stage.Right-anchor)/ppm, side) == side;
    }

    // Distances relative to the original root, not to the moving body. The
    // observer can reach the far side only when the same local stage fits it.
    public static Vector2 ViewBounds(float leftMetres, float rightMetres, int side)
    {
        if (side == 0 || Choose(leftMetres,rightMetres,side) == 0) return Vector2.zero;
        return new Vector2(Mathf.Max(.44f-leftMetres, side < 0 ? -2.16f : -.20f),
            Mathf.Min(rightMetres-.44f, side < 0 ? .20f : 2.16f));
    }

    public static float CropAnchor(int side) => side < 0 ? .746f : .254f;

    // Leave the upper edge of the hand-sized sphere below the face on a
    // shorter rig. The same anchor feeds the brush, support and hit tests.
    public static Vector3 Hub(int supportSide, float eyeHeight) =>
        new Vector3(.173f * supportSide, Mathf.Clamp(eyeHeight - R40Orbit.Small - .092f, -.061f, .021f), -.212f);

    public static Vector3 Centre(int side) => new Vector3(Distance * side, .018f, -.32f);
}
#endif
