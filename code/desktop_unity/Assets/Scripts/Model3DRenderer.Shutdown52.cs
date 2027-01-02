public partial class Model3DRenderer
{
    internal void StopBodyForShutdown()
    {
        if (_bodyPoseCommit) _bodyPoseCommit.StopForShutdown();
    }
}
