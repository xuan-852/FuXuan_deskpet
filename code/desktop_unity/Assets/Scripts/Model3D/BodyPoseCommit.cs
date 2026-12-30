using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(19)]
public sealed class BodyPoseCommit : MonoBehaviour
{
    public PoseFrame Frame { get; } = new PoseFrame();
    private readonly PoseFrame _base = new PoseFrame();
    public Animator Rig { get; private set; }
    public IPoseSource Source { get; set; }
    internal event System.Action<IPoseSource> PoseCommitted;
    internal bool PresentingSeed { get; set; }
    private readonly List<IPoseLayer> _layers = new List<IPoseLayer>();

    public void Initialize(Animator rig)
    {
        Rig = rig;
        Frame.Bind(transform, rig);
        _base.Bind(transform, rig);
        Frame.SetBaseFrame(_base);
    }

    public void PrepareFrame(IPoseSource source = null)
    {
        CaptureBaseFrame();
        (source ?? Source)?.WritePose(Frame);
    }

    public void RegisterLayer(IPoseLayer layer)
    {
        if (layer == null || _layers.Contains(layer)) return;
        _layers.Add(layer);
        _layers.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    public void UnregisterLayer(IPoseLayer layer) => _layers.Remove(layer);

    public void CaptureVisiblePose() => Frame.CaptureVisiblePose();

    public void CommitPreparedFrame(IPoseSource source = null, Pose? rootPose = null)
    {
        if (Rig == null) return;
        bool presentingSeed = PresentingSeed;
        PresentingSeed = false;
        if (presentingSeed) Frame.CaptureVisiblePose();
        else CaptureBaseFrame();
        if (rootPose.HasValue) Frame.SetRootPose(rootPose.Value.position, rootPose.Value.rotation);
        (source ?? Source)?.WritePose(Frame);
        for (int i = 0; !presentingSeed && i < _layers.Count; i++)
        {
            if (_layers[i] is Behaviour behaviour && !behaviour.isActiveAndEnabled) continue;
            _layers[i].ApplyPose(Frame);
        }
        if (Frame.HasRootPose) transform.SetPositionAndRotation(Frame.RootWorldPosition, Frame.RootWorldRotation);
        Frame.Commit();
        FxRuntime.Presented((source ?? Source)?.GetType().Name ?? "base");
        PoseCommitted?.Invoke(source ?? Source);
    }

    private void CaptureBaseFrame()
    {
        Frame.CaptureRestPose();
        _base.CopyFrom(Frame);
        Frame.SetBaseFrame(_base);
    }

    private void LateUpdate()
    {
        if (isActiveAndEnabled) CommitPreparedFrame();
    }
}
