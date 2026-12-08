using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Poc = FuXuan.RealtimeBridgePoc;

/// <summary>
/// Opt-in (--l2-realtime) formal desktop-pet coordinator for the 500 Hz / 60 Hz SharedMemory pose bridge.
/// Keeps default classic M4 / grab / walk priorities untouched and smoothly falls back to the real local
/// pose source on disconnect, timeout, epoch mismatch, or interaction handoff.
/// </summary>
internal sealed class L2RealtimePoseController : IDisposable
{
    private const float BlendInSeconds = 0.24f;
    private const float BlendOutSeconds = 0.35f;
    private const double StaleTimeoutMs = 80.0;
    private const float OfficialSoleLiftMeters = 0.00112f;

    private readonly BodyPoseCommit _body;
    private readonly Animator _animator;
    private readonly DesktopPoseBackend _backend;
    private readonly Poc.SharedMemoryPoseReader _reader;
    private readonly Poc.SharedMemoryPoseSource _source;
    private readonly Poc.PoseFrame _pocScratch = new Poc.PoseFrame();
    private readonly PoseFrame _l2Frame = new PoseFrame();
    private readonly RelaxedHandLayer _hands;
    private readonly string _evidenceDir;
    private readonly string _reportPath;
    private readonly long _startQpc;
    private readonly double _qpcToMs;

    private OfficialRetarget _retarget;
    private bool _awaitingBackend;
    private bool _disposed;
    private bool _canDriveThisFrame;
    private Vector3 _anchor;
    private Quaternion _heading = Quaternion.identity;
    private float _blendWeight;
    private double _nextBackendPoll;
    private double _nextReportFlush;
    private Poc.BridgeConsumerState _lastState = Poc.BridgeConsumerState.FallbackLocal;

    // Live runtime telemetry for formal verification
    private int _totalWriteCalls;
    private int _drivingTicks;
    private int _liveTicks;
    private int _fallbackTicks;
    private int _reconnectCount;
    private bool _fallbackObservedAfterLive;
    private bool _recoveredAfterFallback;
    private readonly List<double> _e2eLatencyMs = new List<double>(4096);
    private readonly List<double> _frameDeltaMs = new List<double>(4096);
    private readonly List<string> _events = new List<string>(64);
    private long _lastCommitQpc;

    public bool IsDrivingBody => !_disposed && _blendWeight > 0.001f;
    public float BlendWeight => _blendWeight;
    public Poc.BridgeConsumerState State => _source.State;

    public static bool IsEnabledByEnvironmentOrArgs()
    {
        string env = Environment.GetEnvironmentVariable("FU_XUAN_L2_REALTIME");
        if (string.Equals(env, "1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(env, "true", StringComparison.OrdinalIgnoreCase))
            return true;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
            if (string.Equals(args[i], "--l2-realtime", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static L2RealtimePoseController TryCreate(BodyPoseCommit body, Animator animator, Transform modelRoot)
    {
        if (!IsEnabledByEnvironmentOrArgs() || body == null || animator == null || !animator.isHuman || modelRoot == null)
            return null;

        string[] args = Environment.GetCommandLineArgs();
        string python = ResolveArgOrEnv(args, "--l2-python", "FU_XUAN_L2_PYTHON") ?? ResolveDefaultPython();
        string script = ResolveArgOrEnv(args, "--l2-script", "FU_XUAN_L2_SCRIPT") ??
            ResolveRepoRelative("research/g2_cloud_prep/realtime_bridge_poc/shm_publisher.py");
        string policy = ResolveArgOrEnv(args, "--l2-policy", "FU_XUAN_L2_POLICY") ??
            ResolveRepoRelative("research/g2_cloud_prep/arm41_motion_v1/r2_eval_9000/r2_update15_arm41.npz");
        string pythonPath = ResolveArgOrEnv(args, "--l2-pythonpath", "FU_XUAN_L2_PYTHONPATH") ??
            ResolveDefaultPythonPath();
        string evidenceDir = ResolveArgOrEnv(args, "--l2-evidence", "FU_XUAN_L2_EVIDENCE");
        bool trial = HasFlag(args, "--l2-trial") ||
            string.Equals(Environment.GetEnvironmentVariable("FU_XUAN_L2_TRIAL"), "1", StringComparison.OrdinalIgnoreCase);

        double crashAt = ParseDoubleArg(args, "--l2-crash-at", -1.0);
        double durationS = ParseDoubleArg(args, "--l2-duration", -1.0);
        int targetFps = (int)ParseDoubleArg(args, "--l2-target-fps", -1.0);
        if (targetFps > 0)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = targetFps;
        }

        if (string.IsNullOrWhiteSpace(python) || string.IsNullOrWhiteSpace(script) || !File.Exists(script) ||
            string.IsNullOrWhiteSpace(policy) || !File.Exists(policy))
        {
            Debug.LogWarning(
                $"[L2Realtime] Disabled: missing runtime asset(s) python='{python}' script='{script}' policy='{policy}'");
            return null;
        }

        if (string.IsNullOrWhiteSpace(evidenceDir))
            evidenceDir = Path.Combine(DataPathConfig.DataRoot, "l2_realtime_runtime");
        Directory.CreateDirectory(evidenceDir);

        return new L2RealtimePoseController(
            body, animator, modelRoot, python, script, policy, pythonPath, evidenceDir, trial, crashAt, durationS);
    }

    private L2RealtimePoseController(
        BodyPoseCommit body,
        Animator animator,
        Transform modelRoot,
        string python,
        string script,
        string policy,
        string pythonPath,
        string evidenceDir,
        bool trial,
        double crashAtSeconds,
        double durationSeconds)
    {
        _body = body;
        _animator = animator;
        _evidenceDir = evidenceDir;
        _reportPath = Path.Combine(evidenceDir, "formal_l2_report.json");
        _qpcToMs = 1000.0 / Poc.SharedMemoryPoseReader.QpcFrequency;
        _startQpc = Poc.SharedMemoryPoseReader.ReadQpc();

        _l2Frame.Bind(modelRoot, animator);

        _backend = new DesktopPoseBackend(python, script, policy, evidenceDir, trial, pythonPath, crashAtSeconds, durationSeconds);
        _backend.Start(0.0);
        _awaitingBackend = true;

        _reader = new Poc.SharedMemoryPoseReader(_backend.MapName);
        _source = new Poc.SharedMemoryPoseSource(_reader, new Poc.LocalIdlePoseSource())
        {
            StaleTimeoutMs = StaleTimeoutMs,
            BlendOutDurationMs = BlendOutSeconds * 1000.0,
            BlendInDurationMs = BlendInSeconds * 1000.0,
            UseExactJointAxes = true,
        };

        _hands = new RelaxedHandLayer(animator) { Active = false, Weight = 0f };
        _body.RegisterLayer(_hands);

        RecordEvent("init_started");
        Debug.Log(
            $"[L2Realtime] Enabled (--l2-realtime) | map={_backend.MapName} | fingerBones={_hands.FingerBones} | " +
            $"trial={trial} | evidence={_evidenceDir}");
    }

    public void UpdateFrameState(Vector3 anchor, Quaternion heading, bool canDrive, float dt)
    {
        if (_disposed) return;
        _anchor = anchor;
        _heading = heading;
        _canDriveThisFrame = canDrive;
        // Default off each frame; TryWritePose re-enables only on frames actually driven by L2.
        _hands.Active = false;
        _hands.Weight = 0f;

        double elapsedS = ElapsedSeconds();
        if (elapsedS >= _nextBackendPoll)
        {
            _nextBackendPoll = elapsedS + 0.10;
            bool inFullFallback = _source.State == Poc.BridgeConsumerState.FallbackLocal && _blendWeight <= 0.001f;
            if (_backend.Poll(elapsedS, inFullFallback))
            {
                _reconnectCount++;
                _source.BeginGeneration((ulong)_backend.Generation);
                _reader.SwitchMap(_backend.MapName);
                _awaitingBackend = true;
                RecordEvent($"backend_reconnect_gen={_backend.Generation}");
                Debug.Log($"[L2Realtime] Reconnecting publisher generation={_backend.Generation} map={_backend.MapName}");
            }

            if (_awaitingBackend && File.Exists(_backend.ReadyPath) && _reader.TryConnect())
            {
                if (_retarget == null && File.Exists(_backend.BindPath))
                {
                    _retarget = new OfficialRetarget(_animator, _backend.BindPath, OfficialSoleLiftMeters);
                    RecordEvent($"retarget_bound_gen={_backend.Generation}");
                }
                File.WriteAllText(_backend.SignalPath, "Formal DesktopPet ready");
                _awaitingBackend = false;
                RecordEvent($"backend_signaled_gen={_backend.Generation}");
                Debug.Log($"[L2Realtime] Connected to publisher generation={_backend.Generation} map={_backend.MapName}");
            }
        }

        if (elapsedS >= _nextReportFlush)
        {
            _nextReportFlush = elapsedS + 1.0;
            WriteReportSnapshot();
        }
    }

    public bool TryWritePose(PoseFrame frame, Action<PoseFrame> writeLocalFallback)
    {
        if (_disposed) return false;

        long tickQpc = Poc.SharedMemoryPoseReader.ReadQpc();
        if (_lastCommitQpc != 0 && _frameDeltaMs.Count < 4096)
            _frameDeltaMs.Add((tickQpc - _lastCommitQpc) * _qpcToMs);
        _lastCommitQpc = tickQpc;
        _totalWriteCalls++;

        ulong prevSeq = _source.LastSeq;
        _source.WritePose(_pocScratch);

        var st = _source.State;
        if (st != _lastState)
        {
            RecordEvent($"{_lastState}->{st}({_source.LastFallbackReason})");
            if (st == Poc.BridgeConsumerState.FallbackLocal && _liveTicks > 0)
                _fallbackObservedAfterLive = true;
            if (st == Poc.BridgeConsumerState.Live && _fallbackObservedAfterLive)
                _recoveredAfterFallback = true;
            _lastState = st;
        }

        if (st == Poc.BridgeConsumerState.Live) _liveTicks++;
        else if (st == Poc.BridgeConsumerState.FallbackLocal) _fallbackTicks++;

        bool wantRemote = _canDriveThisFrame && _retarget != null && _source.HasValidSample &&
            (st == Poc.BridgeConsumerState.Live || st == Poc.BridgeConsumerState.BlendingIn);

        float dt = Mathf.Min(Time.unscaledDeltaTime > 0f ? Time.unscaledDeltaTime : Time.deltaTime, 0.05f);
        float rate = wantRemote ? (1f / BlendInSeconds) : (1f / BlendOutSeconds);
        _blendWeight = Mathf.MoveTowards(_blendWeight, wantRemote ? 1f : 0f, dt * rate);

        if (_blendWeight <= 0.001f || _retarget == null || !_source.HasValidSample)
        {
            _hands.Active = false;
            _hands.Weight = 0f;
            return false;
        }

        // Always compose against the real local standing pose for tear-free, zero-teleport transitions.
        writeLocalFallback(frame);
        Vector3 localRootPos = frame.HasRootPose ? frame.RootWorldPosition : _anchor;
        Quaternion localRootRot = frame.HasRootPose ? frame.RootWorldRotation : _heading;

        _l2Frame.CaptureRestPose();
        _retarget.Apply(_l2Frame, _source, _anchor, _heading);

        float smoothW = _blendWeight * _blendWeight * (3f - 2f * _blendWeight);
        if (smoothW >= 0.999f)
        {
            frame.CopyFrom(_l2Frame);
        }
        else
        {
            frame.BlendLocalPoseFrom(_l2Frame, smoothW);
            frame.SetRootPose(
                Vector3.Lerp(localRootPos, _l2Frame.RootWorldPosition, smoothW),
                Quaternion.Slerp(localRootRot, _l2Frame.RootWorldRotation, smoothW));
            frame.LeftFootContact = Mathf.Lerp(frame.LeftFootContact, _l2Frame.LeftFootContact, smoothW);
            frame.RightFootContact = Mathf.Lerp(frame.RightFootContact, _l2Frame.RightFootContact, smoothW);
        }

        _hands.Active = true;
        _hands.Weight = smoothW;
        _drivingTicks++;

        if (_source.LastSeq != prevSeq && _source.LastAcceptedPublishQpc > 0 && _e2eLatencyMs.Count < 4096)
        {
            long appliedQpc = Poc.SharedMemoryPoseReader.ReadQpc();
            _e2eLatencyMs.Add((appliedQpc - _source.LastAcceptedPublishQpc) * _qpcToMs);
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hands.Active = false;
        _hands.Weight = 0f;
        RecordEvent("dispose_begin");
        WriteReportSnapshot();
        _reader?.Dispose();
        _backend?.Dispose();
        RecordEvent("dispose_done");
        WriteReportSnapshot();
    }

    private double ElapsedSeconds() => (Poc.SharedMemoryPoseReader.ReadQpc() - _startQpc) * _qpcToMs / 1000.0;

    private void RecordEvent(string label)
    {
        if (_events.Count >= 64) return;
        _events.Add($"{ElapsedSeconds().ToString("F3", CultureInfo.InvariantCulture)}s:{label}");
    }

    private void WriteReportSnapshot()
    {
        try
        {
            var e2e = ComputeStats(_e2eLatencyMs);
            var dt = ComputeStats(_frameDeltaMs);
            double fps = dt.Mean > 0.001 ? 1000.0 / dt.Mean : 0.0;

            var sb = new StringBuilder(1024);
            sb.Append("{\n");
            sb.Append("  \"formal_entry\": true,\n");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"elapsed_s\": {0:F3},\n", ElapsedSeconds());
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"consumer_fps\": {0:F2},\n", fps);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"total_write_calls\": {0},\n", _totalWriteCalls);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"driving_ticks\": {0},\n", _drivingTicks);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"live_ticks\": {0},\n", _liveTicks);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"fallback_ticks\": {0},\n", _fallbackTicks);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"live_new_frames\": {0},\n", _source.LiveNewFrames);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"dropped_sequences\": {0},\n", _source.DroppedSequences);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"torn_retries\": {0},\n", _reader.TornRetryCount);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"stale_transitions\": {0},\n", _source.StaleTransitions);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"eof_transitions\": {0},\n", _source.EofTransitions);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"epoch_rejects\": {0},\n", _source.EpochRejects);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"safety_rejects\": {0},\n", _source.SafetyRejects);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"last_seq\": {0},\n", _source.LastSeq);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"final_state\": \"{0}\",\n", _source.State);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"last_fallback_reason\": \"{0}\",\n", Escape(_source.LastFallbackReason ?? ""));
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"last_stale_detect_ms\": {0:F3},\n", _source.LastStaleDetectLatencyMs);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"fallback_observed_after_live\": {0},\n", _fallbackObservedAfterLive ? "true" : "false");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"recovered_after_fallback\": {0},\n", _recoveredAfterFallback ? "true" : "false");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"reconnect_count\": {0},\n", _reconnectCount);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"backend_generations\": {0},\n", _backend.Generation);
            sb.Append("  \"backend_pids\": [").Append(string.Join(", ", _backend.Pids)).Append("],\n");
            sb.Append("  \"backend_exits\": [").Append(string.Join(", ", _backend.Exits)).Append("],\n");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"backend_last_error\": \"{0}\",\n", Escape(_backend.LastError ?? ""));
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"retarget_vertical_offset_m\": {0:F6},\n", _retarget?.VerticalOffset ?? 0f);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"hand_layer_finger_bones\": {0},\n", _hands.FingerBones);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"hand_layer_applied_frames\": {0},\n", _hands.AppliedFrames);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"hand_layer_max_raw_swing_deg\": {0:F3},\n", _hands.MaxRawSwing);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"hand_layer_max_final_swing_deg\": {0:F3},\n", _hands.MaxFinalSwing);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"hand_layer_max_shared_twist_deg\": {0:F3},\n", _hands.MaxSharedTwist);
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "  \"e2e_latency_ms\": {{ \"mean\": {0:F3}, \"p50\": {1:F3}, \"p95\": {2:F3}, \"p99\": {3:F3}, \"max\": {4:F3} }},\n",
                e2e.Mean, e2e.P50, e2e.P95, e2e.P99, e2e.Max);
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "  \"frame_dt_ms\": {{ \"mean\": {0:F3}, \"p50\": {1:F3}, \"p95\": {2:F3}, \"p99\": {3:F3}, \"max\": {4:F3} }},\n",
                dt.Mean, dt.P50, dt.P95, dt.P99, dt.Max);
            sb.Append("  \"events\": [");
            for (int i = 0; i < _events.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"').Append(Escape(_events[i])).Append('"');
            }
            sb.Append("]\n}\n");
            File.WriteAllText(_reportPath, sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[L2Realtime] Failed writing report snapshot: {ex.Message}");
        }
    }

    private static (double Mean, double P50, double P95, double P99, double Max) ComputeStats(List<double> values)
    {
        if (values == null || values.Count == 0) return (0, 0, 0, 0, 0);
        double[] copy = values.ToArray();
        Array.Sort(copy);
        double sum = 0;
        for (int i = 0; i < copy.Length; i++) sum += copy[i];
        return (sum / copy.Length, Quantile(copy, 0.50), Quantile(copy, 0.95), Quantile(copy, 0.99), copy[copy.Length - 1]);
    }

    private static double Quantile(double[] sorted, double p)
    {
        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx);
        int hi = (int)Math.Ceiling(idx);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");

    private static bool HasFlag(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static string ResolveArgOrEnv(string[] args, string argName, string envName)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], argName, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        string env = Environment.GetEnvironmentVariable(envName);
        return string.IsNullOrWhiteSpace(env) ? null : env;
    }

    private static double ParseDoubleArg(string[] args, string argName, double fallback)
    {
        string raw = ResolveArgOrEnv(args, argName, "");
        if (!string.IsNullOrWhiteSpace(raw) &&
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
            return val;
        return fallback;
    }

    private static string ResolveRepoRelative(string relativePath)
    {
        string rel = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var roots = new List<string>();
        try { roots.Add(Path.GetFullPath(Path.Combine(Application.dataPath, ".."))); } catch { }
        try { roots.Add(Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."))); } catch { }
        try { roots.Add(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."))); } catch { }
        try { roots.Add(Environment.CurrentDirectory); } catch { }
        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            string candidate = Path.Combine(root, rel);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string ResolveDefaultPython()
    {
        string scoop = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "scoop", "apps", "python313", "current", "python.exe");
        if (File.Exists(scoop)) return scoop;
        return "python";
    }

    private static string ResolveDefaultPythonPath()
    {
        string existing = Environment.GetEnvironmentVariable("PYTHONPATH");
        if (!string.IsNullOrWhiteSpace(existing)) return existing;
        string tempBase = Path.Combine(Path.GetTempPath(), "opencode", "night-406");
        var parts = new List<string>(3);
        foreach (string sub in new[] { "proto-deps", "compat", "deps" })
        {
            string dir = Path.Combine(tempBase, sub);
            if (Directory.Exists(dir)) parts.Add(dir);
        }
        return parts.Count > 0 ? string.Join(";", parts) : null;
    }
}
