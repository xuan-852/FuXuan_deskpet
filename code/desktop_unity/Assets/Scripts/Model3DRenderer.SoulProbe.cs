using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// Passive evidence recorder for soul-layer research. Enabled only in isolated
// test runs via FU_XUAN_SOUL_PROBE=1 or test-inbox probe commands. Never writes
// bones, never changes decisions, and refuses to write outside scratch.
public partial class Model3DRenderer
{
    partial void SoulExtraInbox(string body);

    private SoulProbeTicker _soulProbeTicker;
    private StreamWriter _soulTraceWriter;
    private double _soulTraceNextT;
    private float _soulTraceLastFlush;

    private readonly ConcurrentQueue<SoulRawFrame> _soulFrameQueue = new ConcurrentQueue<SoulRawFrame>();
    private Thread _soulWriterThread;
    private volatile bool _soulWriterStop;
    private bool _soulRecording;
    private FileStream _soulFrameStream, _soulTimeStream;
    private string _soulRecordDir;
    private int _soulRecW, _soulRecH;
    private long _soulRecFrames;
    private double _soulRecStartT, _soulRecNextT, _soulRecFps = 20.0;
    private Texture2D _soulRecTex;
    private string _soulTracePath;
    private Coroutine _soulRecCoroutine;

    private sealed class SoulRawFrame
    {
        public byte[] Data;
        public double Time;
    }

    private sealed class SoulProbeTicker : MonoBehaviour
    {
        public Model3DRenderer Owner;
        private void LateUpdate()
        {
            if (Owner != null)
            {
                Owner.SoulSilentPulse();
                Owner.SoulProbeLateTick();
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    private bool _soulSilentMode;
    private float _soulNextHideAt;
    private int _soulOffscreenX = -30000, _soulOffscreenY = -30000;

    private void SoulSilentPulse()
    {
        if (!_soulSilentMode || Time.realtimeSinceStartup < _soulNextHideAt) return;
        _soulNextHideAt = Time.realtimeSinceStartup + 0.25f;
        HideOwnProcessWindows();
    }

    // Keep windows unhidden to DWM so the D3D11 swapchain is never marked occluded,
    // but park them 20000px outside the entire virtual screen bounding box so no
    // physical monitor can display them. WS_EX_NOACTIVATE via SetWindowPos prevents focus.
    private void HideOwnProcessWindows()
    {
        try
        {
            if (_soulOffscreenX == -30000)
            {
                int vx = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
                int vy = GetSystemMetrics(77); // SM_YVIRTUALSCREEN
                _soulOffscreenX = vx - 20000;
                _soulOffscreenY = vy - 20000;
            }
            int myPid = System.Diagnostics.Process.GetCurrentProcess().Id;
            int index = 0;
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out int pid);
                if (pid == myPid)
                {
                    if (!IsWindowVisible(h)) ShowWindow(h, 8); // SW_SHOWNA (no activate)
                    SetWindowPos(h, IntPtr.Zero, _soulOffscreenX - index * 1500, _soulOffscreenY - index * 1500, 0, 0,
                        0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
                    index++;
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
    }

    private static string SoulNum(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "null";
        return v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private static void SoulQuat(StringBuilder sb, Transform b, string prefix)
    {
        Quaternion q = b != null ? b.localRotation : Quaternion.identity;
        sb.Append('"').Append(prefix).Append("_q\":[").Append(SoulNum(q.x)).Append(',')
            .Append(SoulNum(q.y)).Append(',').Append(SoulNum(q.z)).Append(',').Append(SoulNum(q.w)).Append("],");
    }

    private void StartSoulProbeIfRequested()
    {
        if (Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT") == "1")
        {
            _soulSilentMode = true;
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            if (_nativeOverlay != null) _nativeOverlay.enabled = false;
            if (!_overlayOwnerActive) SetOverlayActive(true);
            if (_modelRoot != null) _modelRoot.SetActive(true);
            HideOwnProcessWindows();
        }
        if (Environment.GetEnvironmentVariable("FU_XUAN_SOUL_PROBE") != "1" && !_soulSilentMode) return;
        EnsureSoulProbeTicker();
        string dir = Environment.GetEnvironmentVariable("FU_XUAN_SOUL_RECORD_DIR");
        if (!string.IsNullOrWhiteSpace(dir) && IsSafeScratchPath(dir))
        {
            double fps = 20.0;
            double.TryParse(Environment.GetEnvironmentVariable("FU_XUAN_SOUL_RECORD_FPS"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed);
            if (parsed >= 5 && parsed <= 30) fps = parsed;
            StartSoulRecording(dir, fps);
        }
        Debug.Log($"[SoulProbe] passive probe enabled silent={_soulSilentMode}");
    }

    private void EnsureSoulProbeTicker()
    {
        if (_soulProbeTicker == null)
        {
            _soulProbeTicker = gameObject.AddComponent<SoulProbeTicker>();
            _soulProbeTicker.Owner = this;
        }
    }

    private static bool IsSafeScratchPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
        string full = Path.GetFullPath(path);
        return full.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase);
    }

    private void StartSoulRecording(string dir, double fps)
    {
        StopSoulRecording();
        if (!IsSafeScratchPath(dir))
        {
            Debug.LogWarning("[SoulProbe] refused record dir outside scratch");
            return;
        }
        Directory.CreateDirectory(dir);
        _soulRecordDir = dir;
        _soulTracePath = Path.Combine(dir, "soul_trace.jsonl");
        _soulTraceWriter = new StreamWriter(_soulTracePath, false, new UTF8Encoding(false), 65536);
        _soulTraceNextT = 0;
        _soulRecFps = Mathf.Clamp((float)fps, 5f, 30f);
        _soulFrameStream = new FileStream(Path.Combine(dir, "frames.rgba"), FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
        _soulTimeStream = new FileStream(Path.Combine(dir, "frames.time"), FileMode.Create, FileAccess.Write, FileShare.Read, 65536);
        _soulWriterStop = false;
        _soulWriterThread = new Thread(SoulWriterLoop) { IsBackground = true, Name = "SoulProbeWriter" };
        _soulWriterThread.Start();
        _soulRecStartT = Time.realtimeSinceStartupAsDouble;
        _soulRecNextT = _soulRecStartT;
        _soulRecW = 0; _soulRecH = 0; _soulRecFrames = 0;
        _soulRecording = true;
        _soulRecCoroutine = StartCoroutine(SoulFrameCaptureLoop());
        Debug.Log($"[SoulProbe] recording started dir={dir} fps={_soulRecFps}");
    }

    private void SoulWriterLoop()
    {
        try
        {
            while (!_soulWriterStop || _soulFrameQueue.Count > 0)
            {
                if (_soulFrameQueue.TryDequeue(out SoulRawFrame packet))
                {
                    _soulFrameStream.Write(packet.Data, 0, packet.Data.Length);
                    byte[] tb = BitConverter.GetBytes(packet.Time);
                    _soulTimeStream.Write(tb, 0, tb.Length);
                }
                else
                {
                    Thread.Sleep(5);
                }
            }
            _soulFrameStream?.Flush();
            _soulTimeStream?.Flush();
        }
        catch (Exception ex)
        {
            Debug.LogError("[SoulProbe] writer error: " + ex.Message);
        }
    }

    private IEnumerator SoulFrameCaptureLoop()
    {
        while (_soulRecording)
        {
            yield return new WaitForEndOfFrame();
            if (!_soulRecording || _overlayRT == null || !_overlayRT.IsCreated() || !_overlayOwnerActive) continue;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now + 0.001 < _soulRecNextT) continue;
            _soulRecNextT = Math.Max(_soulRecNextT + 1.0 / _soulRecFps, now + 0.5 / _soulRecFps);
            int w = _overlayRT.width, h = _overlayRT.height;
            if (_soulRecTex == null || _soulRecTex.width != w || _soulRecTex.height != h)
            {
                if (_soulRecTex != null) Destroy(_soulRecTex);
                _soulRecTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                _soulRecW = w; _soulRecH = h;
            }
            RenderTexture prev = RenderTexture.active;
            try
            {
                RenderTexture.active = _overlayRT;
                _soulRecTex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                RenderTexture.active = prev;
                byte[] raw = _soulRecTex.GetRawTextureData<byte>().ToArray();
                _soulFrameQueue.Enqueue(new SoulRawFrame { Data = raw, Time = now });
                _soulRecFrames++;
            }
            finally
            {
                RenderTexture.active = prev;
            }
        }
    }

    private void StopSoulRecording()
    {
        if (!_soulRecording && _soulTraceWriter == null) return;
        _soulRecording = false;
        if (_soulRecCoroutine != null) { StopCoroutine(_soulRecCoroutine); _soulRecCoroutine = null; }
        _soulWriterStop = true;
        if (_soulWriterThread != null && !_soulWriterThread.Join(15000))
            Debug.LogWarning("[SoulProbe] writer thread join timed out");
        _soulWriterThread = null;
        try { _soulFrameStream?.Close(); } catch { }
        try { _soulTimeStream?.Close(); } catch { }
        _soulFrameStream = null; _soulTimeStream = null;
        if (_soulTraceWriter != null)
        {
            try { _soulTraceWriter.Flush(); _soulTraceWriter.Close(); } catch { }
            _soulTraceWriter = null;
        }
        if (_soulRecordDir != null && _soulRecW > 0)
        {
            double wall = Time.realtimeSinceStartupAsDouble - _soulRecStartT;
            string meta = "{\n" +
                $"  \"width\": {_soulRecW},\n  \"height\": {_soulRecH},\n" +
                $"  \"frames\": {_soulRecFrames},\n  \"wall_seconds\": {SoulNum(wall)},\n" +
                $"  \"fps_requested\": {SoulNum(_soulRecFps)},\n  \"fps_actual\": {SoulNum(_soulRecFrames / Math.Max(0.01, wall))}\n" +
                "}\n";
            File.WriteAllText(Path.Combine(_soulRecordDir, "capture_meta.json"), meta, new UTF8Encoding(false));
            Debug.Log($"[SoulProbe] recording stopped frames={_soulRecFrames} wall={wall:F2}s");
        }
        _soulRecordDir = null;
    }


    private void SoulProbeLateTick()
    {
        if (_soulTraceWriter == null) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (now < _soulTraceNextT) return;
        _soulTraceNextT = now + 0.05;
        try
        {
            var sb = new StringBuilder(1400);
            Transform chest = _animator != null ? _animator.GetBoneTransform(H.Chest) ?? _animator.GetBoneTransform(H.Spine) : null;
            Vector3 lw = chest != null ? chest.InverseTransformPoint(_animator.GetBoneTransform(H.LeftHand).position) : Vector3.zero;
            Vector3 rw = chest != null ? chest.InverseTransformPoint(_animator.GetBoneTransform(H.RightHand).position) : Vector3.zero;
            sb.Append("{\"type\":\"frame\",\"t\":").Append(SoulNum(now)).Append(",\"frame\":").Append(Time.frameCount);
            sb.Append(",\"is_speaking\":").Append(_expressionController != null && _expressionController.IsSpeaking ? "true" : "false");
            sb.Append(",\"dlg_active\":").Append(DialogueActive ? "true" : "false");
            sb.Append(",\"yaw\":").Append(SoulNum(_smoothYaw));
            sb.Append(",\"pet_x\":").Append(_pet != null ? _pet.petX : 0).Append(",\"pet_y\":").Append(_pet != null ? _pet.petY : 0);
            sb.Append(",\"lw\":[").Append(SoulNum(lw.x)).Append(',').Append(SoulNum(lw.y)).Append(',').Append(SoulNum(lw.z)).Append(']');
            sb.Append(",\"rw\":[").Append(SoulNum(rw.x)).Append(',').Append(SoulNum(rw.y)).Append(',').Append(SoulNum(rw.z)).Append("],");
            SoulQuat(sb, _animator.GetBoneTransform(H.Spine), "spine");
            SoulQuat(sb, _animator.GetBoneTransform(H.Chest), "chest");
            SoulQuat(sb, _animator.GetBoneTransform(H.Head), "head");
            SoulQuat(sb, _animator.GetBoneTransform(H.LeftUpperArm), "lu");
            SoulQuat(sb, _animator.GetBoneTransform(H.LeftLowerArm), "ll");
            SoulQuat(sb, _animator.GetBoneTransform(H.LeftHand), "lh");
            SoulQuat(sb, _animator.GetBoneTransform(H.RightUpperArm), "ru");
            SoulQuat(sb, _animator.GetBoneTransform(H.RightLowerArm), "rl");
            SoulQuat(sb, _animator.GetBoneTransform(H.RightHand), "rh");
#if UNITY_EDITOR || FX_DAILY
            sb.Append("\"daily_user_active\":").Append(DailyUserActive ? "true" : "false");
            sb.Append(",\"m17_active\":").Append(M17Active ? "true" : "false");
            sb.Append(",\"m17_op\":\"").Append(M17Active ? _m17.Operation : "none").Append('"');
            sb.Append(",\"m17_stable\":").Append(M17Active && _m17.Feedback.Stable ? "true" : "false");
            sb.Append(",\"m17_speed\":").Append(SoulNum(M17Active ? _m17.Feedback.Speed : 0));
            sb.Append(",\"plan_focus\":").Append((int)_m18Plan.Focus).Append(",\"plan_look\":").Append((int)_m18Plan.Look);
            sb.Append(",\"plan_reach\":").Append(SoulNum(_m18Plan.Reach)).Append(",\"plan_lift\":").Append(SoulNum(_m18Plan.Lift));
            sb.Append(",\"plan_spread\":").Append(SoulNum(_m18Plan.Spread)).Append(",\"plan_pair\":").Append(SoulNum(_m18Plan.Pair));
            sb.Append(",\"plan_bend\":").Append(SoulNum(_m18Plan.Bend)).Append(",\"plan_incline\":").Append(SoulNum(_m18Plan.Incline));
            sb.Append(",\"plan_turn\":").Append(SoulNum(_m18Plan.Turn)).Append(",\"plan_step\":").Append(SoulNum(_m18Plan.Step));
            sb.Append(",\"plan_motive\":\"").Append((_m18Plan.Motive ?? "none").Replace("\"", "'")).Append('"');
#endif
            SoulProbeAppendExtra(sb);
            sb.Append('}');
            _soulTraceWriter.WriteLine(sb.ToString());
            if (Time.realtimeSinceStartup - _soulTraceLastFlush > 1f)
            {
                _soulTraceLastFlush = Time.realtimeSinceStartup;
                _soulTraceWriter.Flush();
            }
        }
        catch (Exception ex)
        {
            if (Time.frameCount % 300 == 0) Debug.LogWarning("[SoulProbe] trace error: " + ex.Message);
        }
    }

    partial void SoulProbeAppendExtra(StringBuilder sb);

    public bool RunSoulProbeInbox(string body)
    {
        if (string.IsNullOrWhiteSpace(body) || !ChatManager.IsTestMode) return false;
        try
        {
            if (body.StartsWith("pos:", StringComparison.Ordinal))
            {
                string[] p = body.Substring(4).Split(':');
                if (p.Length >= 2 && int.TryParse(p[0], out int x) && int.TryParse(p[1], out int y) && _pet != null)
                {
                    if (y < 0) y = _pet.petY;
                    _pet.TeleportTo(x, y);
                    Debug.Log($"[SoulProbe] teleport to {x},{y}");
                    return true;
                }
            }
            if (body.StartsWith("recstart", StringComparison.Ordinal))
            {
                string[] p = body.Split('|');
                string dir = p.Length > 1 && !string.IsNullOrWhiteSpace(p[1]) ? p[1] :
                    Path.Combine(DataPathConfig.DataRoot, "soul_evidence_" + Time.realtimeSinceStartup.ToString("0", CultureInfo.InvariantCulture));
                double fps = p.Length > 2 && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double f) ? f : 20.0;
                StartSoulRecording(dir, fps);
                return true;
            }
            if (body.Equals("recstop", StringComparison.Ordinal))
            {
                StopSoulRecording();
                return true;
            }
            if (body.StartsWith("speak:", StringComparison.Ordinal))
            {
                SpeakText(body.Substring(6), -1f);
                Debug.Log("[SoulProbe] injected SpeakText len=" + (body.Length - 6));
                return true;
            }
            if (body.StartsWith("emote:", StringComparison.Ordinal))
            {
                PlayExpression(body.Substring(6), 4.5f);
                return true;
            }
            if (body.StartsWith("mark:", StringComparison.Ordinal))
            {
                string label = body.Substring(5).Replace("\"", "'").Replace("\r", "").Replace("\n", "");
                string line = "{\"type\":\"mark\",\"t\":" + SoulNum(Time.realtimeSinceStartupAsDouble) + ",\"label\":\"" + label + "\"}";
                if (_soulTraceWriter != null) { _soulTraceWriter.WriteLine(line); _soulTraceWriter.Flush(); }
                Debug.Log("[SoulProbeMark] t=" + Time.realtimeSinceStartupAsDouble.ToString("0.###", CultureInfo.InvariantCulture) + " " + label);
                return true;
            }
            if (body.Equals("status", StringComparison.Ordinal))
            {
#if UNITY_EDITOR || FX_DAILY
                Debug.Log($"[SoulProbe] status ready={IsReady} m17={M17Active} op={(M17Active ? _m17.Operation : "none")} reach={_m18Plan.Reach:F2} speaking={(_expressionController != null && _expressionController.IsSpeaking)} pet=({_pet?.petX},{_pet?.petY})");
#else
                Debug.Log("[SoulProbe] status ready=" + IsReady);
#endif
                return true;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[SoulProbe] inbox error: " + ex.Message);
            return true;
        }
        SoulExtraInbox(body);
        return true;
    }
}
