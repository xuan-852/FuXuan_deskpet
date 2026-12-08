using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine;
using Poc = FuXuan.RealtimeBridgePoc;

public sealed class BridgePlayerProbe : MonoBehaviour
{
    private Poc.SharedMemoryPoseReader _reader;
    private Poc.SharedMemoryPoseSource _remote;
    private BodyPoseCommit _commit;
    private LiveAdapter _adapter;
    private Transform _leftArm;
    private readonly List<double> _commitMs = new List<double>(300);
    private readonly List<double> _publishToCommitMs = new List<double>(300);
    private readonly List<double> _tickMs = new List<double>(300);
    private readonly List<string> _events = new List<string>();
    private const double QpcMs = 1000.0;
    private long _start, _previousTick;
    private int _ticks, _verifiedWrites, _blendOutTicks, _mappingPolls;
    private float _maxFallbackJump, _maxLiveJump;
    private Quaternion _lastRotation;
    private Poc.BridgeConsumerState _previousState;
    private string _startFile, _outPath;
    private ulong _initialEpoch;
    private double _duration, _adoptAt;
    private bool _adopted, _finished;
    private long _blendOutStart;
    private double _blendOutActual;
    private readonly double _scale = QpcMs / Stopwatch.Frequency;

    private void Awake()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 60;
        Application.runInBackground = true;
        using (var process = Process.GetCurrentProcess())
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        var animator = GetComponent<Animator>();
        if (!animator.isHuman || animator.avatar == null || !animator.avatar.isValid)
            throw new InvalidOperationException("Expected a valid fixture Humanoid");
        _leftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        _commit = GetComponent<BodyPoseCommit>();
        _commit.Initialize(animator);
        _commit.enabled = false;
        animator.enabled = false;
        _initialEpoch = ulong.Parse(Arg("--epoch","1"), CultureInfo.InvariantCulture);
        _duration = Number("--duration-s",3.65);
        _adoptAt = Number("--adopt-epoch2-at-s",-1);
        _outPath = Arg("--out-json",null);
        _startFile = Arg("--signal-start",null);
        _reader = new Poc.SharedMemoryPoseReader(Arg("--map-name",null));
        _remote = new Poc.SharedMemoryPoseSource(_reader, new Poc.LocalIdlePoseSource(), _initialEpoch)
        {
            StaleTimeoutMs=Number("--stale-ms",80), BlendOutDurationMs=Number("--blend-out-ms",200),
        };
        _adapter = new LiveAdapter(_remote);
        _commit.Source = _adapter;
    }

    private void LateUpdate()
    {
        if (_finished) return;
        if (_start == 0)
        {
            _mappingPolls++;
            if (!_reader.TryConnect()) return;
            if (_startFile != null) File.WriteAllText(_startFile,"Unity Player ready");
            _start = Stopwatch.GetTimestamp();
        }
        long now = Stopwatch.GetTimestamp();
        double seconds = (now-_start)*_scale/1000.0;
        if (_previousTick != 0) _tickMs.Add((now-_previousTick)*_scale);
        _previousTick = now;
        if (!_adopted && _adoptAt >= 0 && seconds >= _adoptAt)
        {
            _remote.ExpectedControlEpoch = _initialEpoch + 1;
            _adopted = true;
        }
        long before = Stopwatch.GetTimestamp();
        ulong previousSequence = _remote.LastSeq;
        _commit.CommitPreparedFrame();
        long commitQpc = Poc.SharedMemoryPoseReader.ReadQpc();
        _commitMs.Add((Stopwatch.GetTimestamp()-before)*_scale);
        if (_remote.LastSeq != previousSequence)
            _publishToCommitMs.Add((commitQpc - _remote.LastAcceptedPublishQpc)
                * QpcMs / Poc.SharedMemoryPoseReader.QpcFrequency);
        var applied = _leftArm.localRotation;
        float mismatch = Quaternion.Angle(applied,_commit.Frame.GetRotation(HumanBodyBones.LeftUpperArm));
        if (mismatch > .1f) throw new InvalidOperationException("BodyPoseCommit transform diverged");
        _verifiedWrites++;
        var state = _remote.State;
        if (state != _previousState)
        {
            _events.Add(seconds.ToString("0.000",CultureInfo.InvariantCulture)+" "+_previousState+" -> "+state+" "+_remote.LastFallbackReason);
            if (state == Poc.BridgeConsumerState.BlendingOut) _blendOutStart = now;
            if (state == Poc.BridgeConsumerState.FallbackLocal && _blendOutStart != 0)
                _blendOutActual = (now-_blendOutStart)*_scale;
            _previousState = state;
        }
        if (state == Poc.BridgeConsumerState.BlendingOut) _blendOutTicks++;
        if (_ticks++ > 0)
        {
            float angle = Quaternion.Angle(applied,_lastRotation);
            if (state == Poc.BridgeConsumerState.Live) _maxLiveJump = Mathf.Max(angle,_maxLiveJump);
            if (state == Poc.BridgeConsumerState.BlendingOut) _maxFallbackJump = Mathf.Max(angle,_maxFallbackJump);
        }
        _lastRotation = applied;
        if (seconds >= _duration) Finish(seconds);
    }

    private void Finish(double seconds)
    {
        _finished = true;
        var report = new Report
        {
            schema_hash_hex=$"0x{Poc.SharedMemoryPoseReader.CanonicalSchemaHash:x16}",
            last_fallback_reason=_remote.LastFallbackReason, consumer_fps=(_ticks-1)/seconds, ticks=_ticks, verified_transform_commits=_verifiedWrites,
            live_new_frames=_remote.LiveNewFrames, dropped_sequences=_remote.DroppedSequences,
            torn_retries=_reader.TornRetryCount, epoch_rejects=_remote.EpochRejects,
            stale_transitions=_remote.StaleTransitions, eof_transitions=_remote.EofTransitions,
            safety_rejects=_remote.SafetyRejects, blend_out_ticks=_blendOutTicks,
            e2e_latency_ms=Stats(_publishToCommitMs), publish_to_read_ms=Stats(_remote.NewFrameLatencyMs),
            commit_ms=Stats(_commitMs),
            frame_interval_ms=Stats(_tickMs), fallback_detect_ms=_remote.LastFallbackDetectLatencyMs,
            stale_detect_ms=_remote.LastStaleDetectLatencyMs, blend_out_ms=_blendOutActual, max_live_arm_delta_deg=_maxLiveJump,
            max_fallback_arm_delta_deg=_maxFallbackJump, final_state=_remote.State.ToString(),
            state_events=_events.ToArray(),
        };
        File.WriteAllText(_outPath,JsonUtility.ToJson(report,true));
        Application.Quit(0);
    }

    private void OnDestroy() => _reader?.Dispose();
    private static double Number(string name,double value) =>
        double.Parse(Arg(name,value.ToString(CultureInfo.InvariantCulture)),CultureInfo.InvariantCulture);
    private static string Arg(string name,string fallback)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a,name);
        return i >= 0 && i+1 < a.Length ? a[i+1] : fallback;
    }
    private static Quantiles Stats(List<double> a)
    {
        if (a.Count == 0) return new Quantiles();
        var v = a.ToArray();
        Array.Sort(v);
        return new Quantiles { p50=v[(int)(.50*(v.Length-1))], p99=v[(int)(.99*(v.Length-1))], max=v[v.Length-1] };
    }

    [Serializable] private class Quantiles { public double p50,p99,max; }
    [Serializable] private class Report
    {
        public double consumer_fps,fallback_detect_ms,stale_detect_ms,blend_out_ms;
        public int ticks,verified_transform_commits,live_new_frames,epoch_rejects,stale_transitions,eof_transitions,safety_rejects,blend_out_ticks;
        public long torn_retries,dropped_sequences;
        public float max_live_arm_delta_deg,max_fallback_arm_delta_deg;
        public string final_state,schema_hash_hex,last_fallback_reason;
        public string[] state_events;
        public Quantiles e2e_latency_ms,publish_to_read_ms,commit_ms,frame_interval_ms;
    }

    private sealed class LiveAdapter : IPoseSource
    {
        private readonly Poc.SharedMemoryPoseSource _source;
        private readonly Poc.PoseFrame _scratch = new Poc.PoseFrame();
        private readonly HumanBodyBones[] _bones = new HumanBodyBones[Poc.PoseFrame.BoneCount];

        public LiveAdapter(Poc.SharedMemoryPoseSource source)
        {
            _source=source;
            for(int i=0;i<_bones.Length;i++)
                _bones[i]=(HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),((Poc.HumanBodyBones)i).ToString());
        }

        public void WritePose(PoseFrame frame)
        {
            _source.WritePose(_scratch);
            for (int i=0;i<_bones.Length;i++)
                if (frame.HasBone(_bones[i]))
                {
                    var rotation=_scratch.GetRotation((Poc.HumanBodyBones)i);
                    frame.SetRotation(_bones[i],new Quaternion(rotation.X,rotation.Y,rotation.Z,rotation.W));
                }
            if (_scratch.HasRootPose)
            {
                var p=_scratch.RootWorldPosition;
                var q=_scratch.RootWorldRotation;
                frame.SetRootPose(new Vector3(p.X,p.Y,p.Z),new Quaternion(q.X,q.Y,q.Z,q.W));
            }
            frame.LeftFootContact=_scratch.LeftFootContact;
            frame.RightFootContact=_scratch.RightFootContact;
        }
    }
}
