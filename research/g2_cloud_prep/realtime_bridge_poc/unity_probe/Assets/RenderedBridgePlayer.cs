using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using Poc = FuXuan.RealtimeBridgePoc;

public sealed class RenderedBridgePlayer : MonoBehaviour
{
    public Animator Animator;
    public BodyPoseCommit Commit;
    public FuXuanSpringBone Spring;
    public Camera ProbeCamera;
    public Transform Floor;
    public string ModelAsset;
    private Poc.SharedMemoryPoseReader _reader;
    private Poc.SharedMemoryPoseSource _source;
    private FrozenStandingFallback _fallback;
    private OfficialRetarget _retarget;
    private RelaxedHandLayer _hands;
    private DesktopPoseBackend _backend;
    private bool _desktop,_windowReady,_awaitingBackend,_firstPose;
    private bool _taskbarEdge;
    private IntPtr _anchorWindow;
    private double _nextPlacement;
    private DesktopOverlayWindow.Placement _placement;
    private int _windowWidth,_windowHeight;
    private double _nextBackendPoll;
    private DesktopOverlayWindow.Rect _window;
    private Process _process;
    private double _cpuStart, _duration;
    private double _mainCpuStart;
    private long _start;
    private long _lastRender, _commitBytes, _peakCommitBytes;
    private bool _tuned, _threadGcCounterVerified;
    private ProfilerRecorder _frameGcRecorder;
    private string _output, _signal, _evidence;
    private readonly List<double> _lag = new List<double>(5000);
    private readonly List<double> _frame = new List<double>(2500);
    private readonly List<double> _commit = new List<double>(5000);
    private readonly List<double> _gpu = new List<double>(2500);
    private readonly List<double> _cloth = new List<double>(2500);
    private readonly List<double> _frameGcBytes = new List<double>(5000);
    private readonly List<string> _events = new List<string>();
    private readonly List<VisualSample> _visual = new List<VisualSample>();
    private readonly FrameTiming[] _timings = new FrameTiming[1];
    private double[] _captures = {2.0,10.48,12.0,21.0,32.0,36.3};
    private int _nextCapture, _ticks, _renderTicks, _goodWrites, _liveTicks;
    private bool _finished;
    private Poc.BridgeConsumerState _state;
    private SkinnedMeshRenderer[] _meshes;
    private Mesh _scratch;
    private readonly List<Vector3> _vertices = new List<Vector3>(16000);
    private readonly List<Vector3> _lowVertices = new List<Vector3>(600);

    private void Awake()
    {
        _process = Process.GetCurrentProcess();
        _process.PriorityClass = ProcessPriorityClass.BelowNormal;
        long allocationProbe = GC.GetAllocatedBytesForCurrentThread();
        var buffer = new byte[1024];
        _threadGcCounterVerified = GC.GetAllocatedBytesForCurrentThread()-allocationProbe >= buffer.Length;
        GC.KeepAlive(buffer);
        _frameGcRecorder=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame",1);
        Application.runInBackground = true;
        _tuned = Array.IndexOf(Environment.GetCommandLineArgs(),"--tuned") >= 0;
        Application.targetFrameRate = _tuned ? 124 : 60;
        QualitySettings.vSyncCount = 0;
        OnDemandRendering.renderFrameInterval = _tuned ? 2 : 1;
        _output = Arg("--out-json");
        _signal = Arg("--signal-start");
        _evidence = Arg("--evidence");
        _duration = double.Parse(Arg("--duration-s"), CultureInfo.InvariantCulture);
        var args=Environment.GetCommandLineArgs();
        _desktop=Array.IndexOf(args,"--desktop")>=0;
        _taskbarEdge=Array.IndexOf(args,"--taskbar-edge")>=0;
        if(long.TryParse(Arg("--anchor-hwnd"),out long anchor)) _anchorWindow=new IntPtr(anchor);
        _windowWidth=Screen.width;
        _windowHeight=Screen.height;
        int capture=Array.IndexOf(args,"--capture-times");
        if (capture>=0 && capture+1<args.Length)
            _captures=Array.ConvertAll(args[capture+1].Split(','),
                value=>double.Parse(value,CultureInfo.InvariantCulture));
        Directory.CreateDirectory(_evidence);
        _meshes = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (!Animator.isHuman || _meshes.Length == 0) throw new InvalidOperationException("Model rig missing");
        _scratch = new Mesh();
        AlignStageToAuthoredScale();
        if (_desktop)
        {
            Floor.GetComponent<Renderer>().enabled=false;
            ProbeCamera.backgroundColor=new Color32(DesktopOverlayWindow.KeyR,DesktopOverlayWindow.KeyG,
                                                    DesktopOverlayWindow.KeyB,255);
            _backend=new DesktopPoseBackend(Arg("--backend-python"),Arg("--backend-script"),
                Arg("--backend-policy"),_evidence,Array.IndexOf(args,"--desktop-test")>=0);
            _backend.Start(0);
            _awaitingBackend=true;
            foreach (var mesh in _meshes) mesh.enabled=false;
        }
        _reader = new Poc.SharedMemoryPoseReader(_desktop ? _backend.MapName : Arg("--map-name"));
        _fallback = new FrozenStandingFallback();
        _source = new Poc.SharedMemoryPoseSource(_reader, _fallback)
        {
            StaleTimeoutMs=80, BlendOutDurationMs=350, UseExactJointAxes=true,
        };
        Commit.Initialize(Animator);
        if (_desktop && Array.IndexOf(args,"--raw-hands")<0)
        {
            _hands=new RelaxedHandLayer(Animator);
            Commit.RegisterLayer(_hands);
        }
        Commit.enabled=false;
        Animator.enabled=false;
        Spring.GroundHeight=Floor.position.y;
        Spring.Initialize(gameObject);
        Spring.enabled=false;
        if (_tuned)
        {
            Spring.FixedStandSubsteps=true;
            Spring.substeps=1;
            Spring.solverIterations=2;
        }
        if (!Spring.HasOfficialPhysicsSpec || Spring.DynamicNodeCount == 0)
            throw new InvalidOperationException("Official cloth/hair configuration failed");
        if (!_desktop) BindRetarget(Arg("--bind-json"));
    }

    private void BindRetarget(string path)
    {
        _retarget = new OfficialRetarget(Animator,_source,path,Floor.position.y,_tuned ? .00112f : 0f);
        Commit.Source=_retarget;
    }

    private void PollDesktop(double time)
    {
        if (!_windowReady && DesktopOverlayWindow.Configure(Screen.width,Screen.height,out _window))
        {
            _windowReady=true;
            File.WriteAllText(Path.Combine(_evidence,"window.json"),JsonUtility.ToJson(_window));
        }
        if (_windowReady && time>=_nextPlacement)
        {
            _nextPlacement=time+.25;
            if (DesktopOverlayWindow.Place(_windowWidth,_windowHeight,_anchorWindow,_taskbarEdge,out var placement)
                && (_placement.monitor_count==0 || !DesktopOverlayWindow.Same(_placement.window,placement.window)))
            {
                _placement=placement;
                File.WriteAllText(Path.Combine(_evidence,"window.json"),JsonUtility.ToJson(placement.window));
                File.WriteAllText(Path.Combine(_evidence,"placement.json"),JsonUtility.ToJson(placement));
            }
        }
        if (_backend==null || time<_nextBackendPoll) return;
        _nextBackendPoll=time+.10;
        if (_backend.Poll(time,_source.State==Poc.BridgeConsumerState.FallbackLocal))
        {
            _source.BeginGeneration((ulong)_backend.Generation);
            _reader.SwitchMap(_backend.MapName);
            _awaitingBackend=true;
        }
        if (_awaitingBackend && File.Exists(_backend.ReadyPath) && _reader.TryConnect())
        {
            if (_retarget==null) BindRetarget(_backend.BindPath);
            File.WriteAllText(_backend.SignalPath,"Desktop Player ready");
            _awaitingBackend=false;
        }
    }

    private void AlignStageToAuthoredScale()
    {
        Bounds bounds = _meshes[0].bounds;
        foreach (var mesh in _meshes) bounds.Encapsulate(mesh.bounds);
        float size = Mathf.Max(.3f,bounds.size.y);
        ProbeCamera.orthographicSize=size*.67f;
        Vector3 center = new Vector3(bounds.center.x, Floor.position.y+size*.48f,bounds.center.z);
        ProbeCamera.transform.position=center+new Vector3(.40f,.17f,2.6f)*size;
        ProbeCamera.transform.LookAt(center);
        if (_desktop && (_taskbarEdge || _anchorWindow!=IntPtr.Zero))
        {
            // Align the visible stage floor to the viewport edge without changing
            // visual sole calibration, rigid-body coordinates, or the desktop plane.
            var projected=ProbeCamera.WorldToViewportPoint(new Vector3(bounds.center.x,Floor.position.y,bounds.center.z));
            float lift=(projected.y-.018f)*2f*ProbeCamera.orthographicSize;
            ProbeCamera.transform.position+=lift*ProbeCamera.transform.up;
        }
    }

    private void LateUpdate()
    {
        if (_finished) return;
        if (_desktop)
        {
            double timeSinceStartup=_start==0 ? Time.realtimeSinceStartupAsDouble :
                Ms(Poc.SharedMemoryPoseReader.ReadQpc()-_start)/1000.0;
            PollDesktop(timeSinceStartup);
            if (_start==0 && (_awaitingBackend || !_windowReady))
            {
                // On a startup failure the trial still produces an explicit result and exits.
                if (timeSinceStartup>_duration) Finish(timeSinceStartup);
                return;
            }
        }
        if (_start == 0)
        {
            if (!_reader.TryConnect()) return;
            _cpuStart = _process.TotalProcessorTime.TotalSeconds;
            _mainCpuStart = MainThreadSeconds();
            _start = Poc.SharedMemoryPoseReader.ReadQpc();
            _nextBackendPoll=0;
            if (!_desktop) File.WriteAllText(_signal,"Rendered Player ready");
        }
        long tick = Poc.SharedMemoryPoseReader.ReadQpc();
        double time = Ms(tick-_start)/1000.0;
        bool render = OnDemandRendering.willCurrentFrameRender;
        if (render && _lastRender != 0) _frame.Add(Ms(tick-_lastRender));
        ulong previous = _source.LastSeq;
        long beforeBytes = _threadGcCounterVerified ? GC.GetAllocatedBytesForCurrentThread() : 0;
        Commit.CommitPreparedFrame();
        if (_threadGcCounterVerified)
        {
            long deltaBytes = GC.GetAllocatedBytesForCurrentThread()-beforeBytes;
            _commitBytes += deltaBytes;
            _peakCommitBytes = Math.Max(_peakCommitBytes,deltaBytes);
        }
        if (_frameGcRecorder.Valid && _frameGcRecorder.Count>0)
            _frameGcBytes.Add(_frameGcRecorder.LastValue);
        if (!_firstPose && _source.LastSeq>0)
        {
            _firstPose=true;
            _source.CopyLastValidPose(_fallback.Stand);
            if (_desktop) foreach (var mesh in _meshes) mesh.enabled=true;
        }
        long applied = Poc.SharedMemoryPoseReader.ReadQpc();
        _commit.Add(Ms(applied-tick));
        if (_source.LastSeq != previous) _lag.Add(Ms(applied-_source.LastAcceptedPublishQpc));
        if (render)
        {
            long clothStart=Poc.SharedMemoryPoseReader.ReadQpc();
            Spring.Step(_tuned && _lastRender!=0 ? (float)(Ms(tick-_lastRender)/1000.0) : Time.unscaledDeltaTime);
            _cloth.Add(Ms(Poc.SharedMemoryPoseReader.ReadQpc()-clothStart));
            _lastRender=tick;
            _renderTicks++;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1,_timings)>0 && _timings[0].gpuFrameTime>0)
                _gpu.Add(_timings[0].gpuFrameTime);
        }
        var leftArm=Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        if (Quaternion.Angle(leftArm.localRotation,Commit.Frame.GetRotation(HumanBodyBones.LeftUpperArm))<.1f)
            _goodWrites++;
        _ticks++;
        if (_state != _source.State)
        {
            _state=_source.State;
            _events.Add(time.ToString("0.000",CultureInfo.InvariantCulture)+" "+_state+" "+_source.LastFallbackReason);
        }
        if (_state==Poc.BridgeConsumerState.Live) _liveTicks++;
        if (render && _nextCapture<_captures.Length && time>=_captures[_nextCapture])
        {
            var file="render_"+_nextCapture+".png";
            _visual.Add(Measure(time,file));
            ScreenCapture.CaptureScreenshot(Path.Combine(_evidence,file));
            _nextCapture++;
        }
        if (time>=_duration) Finish(time);
    }

    private VisualSample Measure(double time,string file)
    {
        float lowLeft=float.PositiveInfinity,lowRight=float.PositiveInfinity;
        var basis = Animator.GetBoneTransform(HumanBodyBones.Chest);
        var midpoint=(Bone(HumanBodyBones.LeftFoot)+Bone(HumanBodyBones.RightFoot))*.5f;
        _lowVertices.Clear();
        foreach (var skin in _meshes)
        {
            skin.BakeMesh(_scratch);
            _scratch.GetVertices(_vertices);
            foreach (var v in _vertices)
            {
                var p=skin.transform.TransformPoint(v);
                if (p.y<midpoint.y+.2f) _lowVertices.Add(p);
            }
        }
        foreach (var p in _lowVertices)
        {
            float height=1000f*(p.y-Floor.position.y);
            if (Vector3.Dot(p-midpoint,transform.right)<0) lowLeft=Mathf.Min(lowLeft,height);
            else lowRight=Mathf.Min(lowRight,height);
        }
        var left=ArmMetrics(HumanBodyBones.LeftUpperArm,HumanBodyBones.LeftLowerArm,HumanBodyBones.LeftHand,basis);
        var right=ArmMetrics(HumanBodyBones.RightUpperArm,HumanBodyBones.RightLowerArm,HumanBodyBones.RightHand,basis);
        return new VisualSample{time_s=time,state=_state.ToString(),file=file,left_sole_mm=lowLeft,
            right_sole_mm=lowRight,left_upper_to_down_deg=left.x,right_upper_to_down_deg=right.x,
            left_elbow_deg=left.y,right_elbow_deg=right.y,left_upper_forearm_ratio=left.z,
            right_upper_forearm_ratio=right.z};
    }

    private Vector3 ArmMetrics(HumanBodyBones shoulder,HumanBodyBones elbow,HumanBodyBones wrist,Transform chest)
    {
        Vector3 a=Bone(elbow)-Bone(shoulder),b=Bone(wrist)-Bone(elbow);
        return new Vector3(Vector3.Angle(a,-chest.up),Vector3.Angle(a,b),a.magnitude/b.magnitude);
    }

    private Vector3 Bone(HumanBodyBones bone) => Animator.GetBoneTransform(bone).position;

    private void Finish(double time)
    {
        _finished=true;
        var report=new TrialReport {
            asset=ModelAsset, device=SystemInfo.graphicsDeviceName, renderer=SystemInfo.graphicsDeviceType.ToString(),
            width=Screen.width,height=Screen.height,core_count=SystemInfo.processorCount,
            seconds=time, fps=(_renderTicks-1)/time, poll_hz=(_ticks-1)/time,
            cpu_core_pct=100.0*(_process.TotalProcessorTime.TotalSeconds-_cpuStart)/time,
            main_thread_core_pct=100.0*(MainThreadSeconds()-_mainCpuStart)/time,
            frames=_ticks, live_frames=_liveTicks, verified_arm_writes=_goodWrites,
            rendered_frames=_renderTicks, thread_gc_counter_verified=_threadGcCounterVerified,
            commit_gc_bytes=_threadGcCounterVerified ? _commitBytes : -1,
            peak_commit_gc_bytes=_threadGcCounterVerified ? _peakCommitBytes : -1,
            live_new_frames=_source.LiveNewFrames, dropped_sequences=_source.DroppedSequences,
            torn_reads=_reader.TornRetryCount, safety_rejects=_source.SafetyRejects,
            eof_transitions=_source.EofTransitions, stale_transitions=_source.StaleTransitions,
            stale_detect_ms=_source.LastStaleDetectLatencyMs,
            commit_ms=Stats(_commit), pose_latency_ms=Stats(_lag), frame_ms=Stats(_frame), gpu_frame_ms=Stats(_gpu),
            cloth_ms=Stats(_cloth),
            frame_gc_bytes=Stats(_frameGcBytes),
            cloth_nodes=Spring.DynamicNodeCount,cloth_colliders=Spring.ColliderCount,cloth_links=Spring.CrossLinkCount,
            final_state=_source.State.ToString(), events=_events.ToArray(), visuals=_visual.ToArray(),
            root_vertical_offset_mm=_retarget==null ? 0 : _retarget.VerticalOffset*1000f,
            transparent_borderless=_windowReady,
            backend_pids=_backend?.Pids.ToArray(),backend_exit_codes=_backend?.Exits.ToArray(),
            backend_error=_backend?.LastError,
            finger_bones=_hands?.FingerBones ?? 0,
            wrist_raw_max_deg=_hands?.MaxRawSwing ?? 0,
            wrist_limited_max_deg=_hands?.MaxFinalSwing ?? 0,
            forearm_shared_max_deg=_hands?.MaxSharedTwist ?? 0,
            display_count=_placement.monitor_count,
            negative_monitor_geometry=DesktopOverlayWindow.CheckNegativeMonitorGeometry(),
        };
        File.WriteAllText(_output,JsonUtility.ToJson(report,true));
        Application.Quit(0);
    }

    private void OnDestroy()
    {
        _reader?.Dispose();
        _backend?.Dispose();
        _process?.Dispose();
        _frameGcRecorder.Dispose();
        if (_scratch!=null) Destroy(_scratch);
    }

    private static double Ms(long ticks) => ticks*1000.0/Poc.SharedMemoryPoseReader.QpcFrequency;
    [DllImport("kernel32.dll")]
    private static extern bool GetThreadTimes(IntPtr thread,out long creation,out long exit,
                                             out long kernel,out long user);
    private static double MainThreadSeconds() =>
        GetThreadTimes(new IntPtr(-2),out _,out _,out long kernel,out long user) ?
        (kernel+user)/10000000.0 : throw new InvalidOperationException("GetThreadTimes failed");
    private static string Arg(string key)
    {
        var args=Environment.GetCommandLineArgs();
        int index=Array.IndexOf(args,key);
        return index>=0 && index+1<args.Length ? args[index+1] : null;
    }

    private static Distribution Stats(List<double> data)
    {
        if (data.Count==0) return new Distribution();
        var values=data.ToArray();
        Array.Sort(values);
        return new Distribution{count=values.Length,p50=values[(int)(.50*(values.Length-1))],
            p99=values[(int)(.99*(values.Length-1))],max=values[values.Length-1]};
    }

    [Serializable] private class Distribution {public int count;public double p50,p99,max;}
    [Serializable] private class VisualSample
    {
        public string state,file;
        public double time_s;
        public float left_sole_mm,right_sole_mm,left_upper_to_down_deg,right_upper_to_down_deg,left_elbow_deg,
            right_elbow_deg,left_upper_forearm_ratio,right_upper_forearm_ratio;
    }
    [Serializable] private class TrialReport
    {
        public string asset,device,renderer,final_state;
        public string backend_error;
        public int[] backend_pids,backend_exit_codes;
        public int finger_bones,display_count;
        public float wrist_raw_max_deg,wrist_limited_max_deg,forearm_shared_max_deg;
        public double seconds,fps,poll_hz,cpu_core_pct,main_thread_core_pct,stale_detect_ms;
        public int width,height,core_count,frames,live_frames,verified_arm_writes,live_new_frames,safety_rejects,
            eof_transitions,stale_transitions,cloth_nodes,cloth_colliders,cloth_links;
        public long dropped_sequences,torn_reads,commit_gc_bytes,peak_commit_gc_bytes;
        public int rendered_frames;
        public bool thread_gc_counter_verified,transparent_borderless,negative_monitor_geometry;
        public float root_vertical_offset_mm;
        public string[] events;
        public Distribution commit_ms,pose_latency_ms,frame_ms,gpu_frame_ms,cloth_ms,frame_gc_bytes;
        public VisualSample[] visuals;
    }

    // Retain the last safe, live standing sample as the local hold. It also
    // gives the sheet a neutral source for the opening frames before a sample.
    private sealed class FrozenStandingFallback : Poc.IPoseSource
    {
        public readonly Poc.PoseFrame Stand = new Poc.PoseFrame();
        public void WritePose(Poc.PoseFrame frame) => frame.CopyFrom(Stand);
    }
}
