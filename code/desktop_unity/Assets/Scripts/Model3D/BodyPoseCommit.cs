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
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
    internal FxMachineTrace Machine;
#endif
    private readonly List<IPoseLayer> _layers = new List<IPoseLayer>();

    readonly Dictionary<IPoseLayer,System.Action<PoseFrame>> _writers =
        new Dictionary<IPoseLayer,System.Action<PoseFrame>>();
    readonly List<IPoseLayer> _extras = new List<IPoseLayer>();
#if UNITY_EDITOR || FX_DAILY
    BodyCoordinator51 _coordinator;
    internal System.Func<bool,long?> ArmHandoffEpoch;
#endif
    FxGraph _routing;
    FxPose.SourceWriter _sourceWriter;
    System.Action _sourceUsed;
    private bool _stoppedForShutdown;

    // 仅在宿主开始退出时封闭本实例。暂停、隐藏和角色切换仍可正常恢复。
    internal void StopForShutdown() => _stoppedForShutdown = true;

    public void Initialize(Animator rig)
    {
        Rig = rig;
        Frame.Bind(transform, rig);
        _base.Bind(transform, rig);
        Frame.SetBaseFrame(_base);
        BindPoseGraph(FxRuntime.Current);
    }

    internal void BindPoseGraph(FxGraph graph)
    {
        if (_routing == graph) return;
        ReleaseExtras();
        _routing = graph;
        bool routed = graph != null && graph.HasPort(FxPose.SourcePort);
        _sourceWriter = routed ? graph.Read(FxPose.SourcePort) : null;
        _sourceUsed = routed ? graph.Usage(FxPose.SourcePort) : null;
        void Attach(IPoseLayer layer)
        {
            _extras.Add(layer);
            RegisterLayer(layer);
        }
#if UNITY_EDITOR || FX_DAILY
        _coordinator = routed && graph.HasPort(FxBody51.Coordinator)
            ? new BodyCoordinator51(graph,transform,Rig,_base,Attach) : null;
#endif
        foreach (var layer in FxPose.Extras(graph)) Attach(layer);
    }

    void ReleaseExtras()
    {
        foreach (var layer in _extras)
        {
            UnregisterLayer(layer);
            (layer as System.IDisposable)?.Dispose();
        }
        _extras.Clear();
    }

    void OnDestroy() => ReleaseExtras();

    void WriteSource(IPoseSource selected)
    {
        if (_sourceWriter == null) { selected?.WritePose(Frame); return; }
        _sourceWriter(Frame, selected);
        _sourceUsed();
    }

    public void PrepareFrame(IPoseSource source = null)
    {
        CaptureBaseFrame();
        WriteSource(source ?? Source);
    }

    public void RegisterLayer(IPoseLayer layer) => Install(layer, null);
    public void RegisterLayer(IPoseLayer layer, FxPose.Role role) => Install(layer, role);

    void Install(IPoseLayer layer, FxPose.Role? role)
    {
        if (layer == null || _layers.Contains(layer)) return;
        System.Action<PoseFrame> apply = layer.ApplyPose;
        if (role.HasValue) apply = FxPose.Bind(_routing,role.Value,apply);
        _writers.Add(layer,apply);
        int at = _layers.FindIndex(previous => previous.Order > layer.Order);
        _layers.Insert(at < 0 ? _layers.Count : at, layer);
    }

    public void UnregisterLayer(IPoseLayer layer)
    {
        if (layer == null) return;
        _layers.Remove(layer);
        _writers.Remove(layer);
    }

    public void CaptureVisiblePose() => Frame.CaptureVisiblePose();

    internal event System.Action<PoseFrame> BeforeLayers37;

    public void CommitPreparedFrame(IPoseSource source = null, Pose? rootPose = null)
    {
        if (_stoppedForShutdown || Rig == null) return;
        bool presentingSeed = PresentingSeed;
        PresentingSeed = false;
        if (presentingSeed) Frame.CaptureVisiblePose();
        else CaptureBaseFrame();
        if (rootPose.HasValue) Frame.SetRootPose(rootPose.Value.position, rootPose.Value.rotation);
        WriteSource(source ?? Source);
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
        var trace = Machine?.Active == true ? Machine : null;
        trace?.Begin(Frame,source ?? Source);
#endif
        var target = Frame;
#if UNITY_EDITOR || FX_DAILY
        if (_coordinator != null && !presentingSeed)
        {
            target = _coordinator.Draft;
            target.CopyPresentation51(Frame);
            target.MotionTick51 = -1;
        }
#endif
        if (!presentingSeed) BeforeLayers37?.Invoke(target);
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
        trace?.Sample(target,"before-layers",int.MinValue+1);
#endif
        for (int i = 0; !presentingSeed && i < _layers.Count; i++)
        {
            if (_layers[i] is Behaviour behaviour && !behaviour.isActiveAndEnabled) continue;
            _writers[_layers[i]](target);
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
            if (trace != null)
            {
                var layer = _layers[i];
                trace.Sample(target,layer is BodyCoordinator51.Candidate proposal ? proposal.TraceLabel :
                    layer is FxPose.ExtraLayer other ? other.TraceLabel : layer.GetType().Name,layer.Order);
            }
#endif
        }
#if UNITY_EDITOR || FX_DAILY
        _coordinator?.Resolve(Frame,source ?? Source,presentingSeed,ArmHandoffEpoch);
#if FX_NEXT
        trace?.Sample(Frame,"coordinator",int.MaxValue);
#endif
#endif
        // 姿态源或层回调也可能在本帧内发起退出。根与骨骼必须一起保留在上次提交的位置。
        if (_stoppedForShutdown) return;
        if (Frame.HasRootPose) transform.SetPositionAndRotation(Frame.RootWorldPosition, Frame.RootWorldRotation);
        Frame.Commit();
#if UNITY_EDITOR || FX_DAILY
        _coordinator?.Committed(Frame);
#endif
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
