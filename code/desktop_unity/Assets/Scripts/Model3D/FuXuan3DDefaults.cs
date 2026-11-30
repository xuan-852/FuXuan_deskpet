internal static class FuXuan3DDefaults
{
    // Desktop rendering
    internal const int ModelLayer = 30;
    internal const float BasePixelHeight = 294f; // 配合 5 头身骨骼缩比后完整双鞋高度与 Live2D 高度对齐
    internal const float CalfSinkRatio = 0.25f;
    internal const int SupersampleScale = 2;
    internal const float OverlayPaddingPx = 72f;
    internal const float OverlayMinWidthPx = 320f;
    internal const float OverlayMinHeightPx = 384f;
    internal const int OverlaySizeQuantum = 32;
    internal const float FootBottomMarginPx = 8f;
    internal const float TelephotoFovDeg = 18f; // 接近长焦插画透视，减弱近大远小畸变

    // Procedural pose
    internal const float ChestGemScale = 1.04f;
    internal const float HeadScale = 1.05f;
    internal const float IrisScaleX = 1.03f;
    internal const float IrisScaleY = 1.05f;
    internal const float FringeLiftMeters = 0.0005f;
    internal const float TwintailSpreadDeg = 5.2f;
    internal const float SideHairSpreadDeg = 1.8f;
    internal const float OuterSkirtSpreadDeg = 4.0f;
    internal const float InnerSkirtSpreadDeg = 6.5f;
    internal const float BaseArmLowerDeg = 31.5f;
    internal const float IdleArmLowerDeg = 2.5f;
    internal const float BaseArmForwardDeg = 5f;
    internal const float BaseElbowForwardDeg = 10f;

    // SpringBone component defaults
    internal const float SpringWindStrength = 0.018f;
    internal const float SpringInertiaScale = 0.48f;
    internal const int SpringSubsteps = 2;
    internal const int SpringSolverIterations = 3;
}
