public interface IPoseSource
{
    void WritePose(PoseFrame frame);
}

public interface IPoseLayer
{
    int Order { get; }
    void ApplyPose(PoseFrame frame);
}
