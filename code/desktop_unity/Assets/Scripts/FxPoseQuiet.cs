// Optional rendition of quiet presence. Keep the upstream body pose and
// gaze, omit only the secondary micro-life adjustment.
static class FxPoseQuiet
{
    [FxExport("pose.quiet")]
    static FxUnit Create() => FxPose.Layer("pose.quiet", FxPose.Role.MicroLife, _ => frame => { });
}
