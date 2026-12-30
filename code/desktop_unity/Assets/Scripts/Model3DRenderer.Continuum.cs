using System;
using System.Runtime.InteropServices;
using FuXuanPet.Core.Continuum;
using FuXuanPet.StarMaking;
using UnityEngine;

public partial class Model3DRenderer
{
    private FocalContinuum _continuum;
    private float? _continuumIdleOverride;
    private bool _continuumGazeOwned;
    private FocalContinuumState _continuumLoggedPhase = FocalContinuumState.Companion;
    private int _continuumLoggedReturnCount;

    public string ContinuumPhaseName => EnsureContinuum().State.ToString();
    public float LastContinuumReturnSeconds => EnsureContinuum().LastReturnDurationSeconds;

    private FocalContinuum EnsureContinuum()
    {
        if (_continuum == null)
        {
            float idleAfter = 75f, returnSec = 0.95f;
            try
            {
                string idleEnv = Environment.GetEnvironmentVariable("FU_XUAN_CONTINUUM_IDLE_SEC");
                string retEnv = Environment.GetEnvironmentVariable("FU_XUAN_CONTINUUM_RETURN_SEC");
                if (!string.IsNullOrEmpty(idleEnv) && float.TryParse(idleEnv, out float v) && v >= 3f) idleAfter = v;
                if (!string.IsNullOrEmpty(retEnv) && float.TryParse(retEnv, out float r) && r > 0f) returnSec = r;
            }
            catch { /* environment read is best-effort */ }
            _continuum = new FocalContinuum(idleAfter, returnSec) { FollowOsIdle = !R32DailyActive };
        }
        return _continuum;
    }

    public void TriggerContinuumAloneForTest(float holdSeconds = 18f) => EnsureContinuum().TriggerAloneNow(holdSeconds);
    public void ForceContinuumReturnForTest() => EnsureContinuum().ForceReturn();
    public void SetContinuumIdleOverrideForTest(float? seconds) => _continuumIdleOverride = seconds;

    public void LogContinuumAndTaskStatusForTest()
    {
        var c = EnsureContinuum();
        Debug.Log($"[Continuum] status state={c.State} retreat={c.RetreatAmount:F2} moon={c.MoonAmount:F2} suppress={c.SuppressProactive} lastReturnSec={c.LastReturnDurationSeconds:F3}");
        Debug.Log($"[TaskWorld] status state={CurrentTaskWorldState} visual={_taskSealTrackState} smoothAlpha={_taskSealAlphaSmooth:F2}");
    }

    public bool SaveContinuumCaptureForTest(string safeName)
    {
        if (string.IsNullOrEmpty(safeName)) safeName = "trinity";
        byte[] png = CaptureModelSnapshot(false);
        if (png == null || png.Length == 0) return false;
        string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures");
        System.IO.Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, safeName + ".png");
        System.IO.File.WriteAllBytes(path, png);
        Debug.Log($"[Continuum] capture saved: {path} ({png.Length} bytes)");
        return true;
    }

    private void TickTrinityVisuals()
    {
        if (_overlayCamera == null || _modelRoot == null || _animator == null) return;
        var director = EnsureContinuum();
        float idleSeconds = _continuumIdleOverride ?? (director.FollowOsIdle ? ReadOsIdleSeconds() : 0f);
        bool hardInterrupt = _pet == null || _pet.isDragging || _desktopGrab || _m0GrabProbe != null;
        director.Step(Time.deltaTime, idleSeconds, hardInterrupt);

        if (director.State != _continuumLoggedPhase)
        {
            Debug.Log($"[Continuum] phase={director.State} (idleSec={idleSeconds:F1}, returnTarget={director.ReturnDurationSeconds:F2}s)");
            _continuumLoggedPhase = director.State;
        }
        if (director.CompletedReturnCount != _continuumLoggedReturnCount)
        {
            _continuumLoggedReturnCount = director.CompletedReturnCount;
            Debug.Log(FormattableString.Invariant(
                $"[Continuum] Returned to Companion in {director.LastReturnDurationSeconds:F3}s (count={director.CompletedReturnCount})"));
        }

        Vector3 right = _overlayCamera.transform.right;
        Vector3 up = _overlayCamera.transform.up;
        Vector3 forward = _overlayCamera.transform.forward;

        // Distance pull-back: applied AFTER UpdateWorldPoseAndFraming on this frame's fresh camera
        // position, so offsets never accumulate frame over frame.
        float pull = director.RetreatAmount;
        if (pull > 0.0001f)
        {
            Vector3 camPos = _overlayCamera.transform.position;
            float depth = Mathf.Max(0.5f, Vector3.Dot(_modelRoot.transform.position + Vector3.up * 0.6f - camPos, forward));
            _overlayCamera.transform.position = camPos - forward * (depth * 0.22f * pull);
        }

        TickContinuumGaze(director);

        var view = EnsureStarSealView();
        if (!view.Available) return;
        view.Begin();
        DrawContinuumAuraIntoView(view, right, up, forward);
        DrawTaskSealIntoView(view, right, up, forward, Mathf.Min(Time.deltaTime, 0.25f));
        view.End();
    }

    private void TickContinuumGaze(FocalContinuum director)
    {
        if (_lookAtController == null) return;
        bool allowGaze = _m0AttentionProbe == null && _m0GrabProbe == null && !_desktopGrab && (_pet == null || !_pet.isDragging);
#if UNITY_EDITOR || FX_DAILY
        if (M17Active) allowGaze = false;
#endif
        if (allowGaze && director.State == FocalContinuumState.InnerWorld)
        {
            _lookAtController.SetGazeTarget(0f, -0.24f);
            _continuumGazeOwned = true;
        }
        else if (allowGaze && director.State == FocalContinuumState.Returning)
        {
            // The serendipitous catch: her eyes lift to meet the camera directly.
            _lookAtController.SetGazeTarget(0f, 0.02f);
            _continuumGazeOwned = true;
        }
        else if (_continuumGazeOwned)
        {
            _lookAtController.SetGazeTarget(null, null);
            _continuumGazeOwned = false;
        }
    }

    private void DrawContinuumAuraIntoView(StarSealView view, Vector3 right, Vector3 up, Vector3 forward)
    {
        var director = EnsureContinuum();
        float retreat = director.RetreatAmount;
        float moon = director.MoonAmount;
        float converge = director.ConvergeAmount;
        float glint = director.CatchGlint;
        if (retreat < 0.004f && moon < 0.004f && glint < 0.004f) return;

        float unit = Mathf.Max(0.5f, _modelHeightMeters) / 1.48f;
        Vector3 basePos = _modelRoot.transform.position;
        Vector3 heart = basePos + Vector3.up * (0.92f * unit) - forward * 0.14f;
        Vector3 ringCenter = basePos + Vector3.up * (1.02f * unit);
        float t = Time.realtimeSinceStartup;

        // Warm dusk light dissolving into quiet moonlight behind her silhouette.
        if (retreat > 0.004f)
        {
            float warmWeight = retreat * (1f - 0.6f * moon);
            Vector3 back = basePos + Vector3.up * (0.88f * unit) + forward * 0.38f;
            Color duskColor = new Color(1.0f, 0.50f, 0.22f, 1f);
            view.Glow(back, right, up, 1.10f * unit, WithAlpha(duskColor, 0.24f * warmWeight));
        }
        if (moon > 0.004f)
        {
            Vector3 back = basePos + Vector3.up * (1.02f * unit) + forward * 0.40f;
            Color moonColor = new Color(0.38f, 0.60f, 1.0f, 1f);
            view.Glow(back, right, up, 1.12f * unit, WithAlpha(moonColor, 0.34f * moon));
            view.Glow(back, right, up, 0.62f * unit, WithAlpha(new Color(0.55f, 0.76f, 1f), 0.26f * moon));
            view.Ring(ringCenter + forward * 0.24f, right, up, 0.36f * unit, 0.0032f * unit,
                WithAlpha(new Color(0.72f, 0.86f, 1f), 0.42f * moon), 48, t * 0.08f, 6.2831853f);
            view.Ring(ringCenter + forward * 0.24f, right, up, 0.43f * unit, 0.0022f * unit,
                WithAlpha(moonColor, 0.28f * moon), 40, -t * 0.06f, 5.0f);
        }

        // Fourteen star-motes: outer inner-world orbit, then centripetal convergence to heart on catch.
        float motePresence = Mathf.Max(moon, converge * 0.9f) * (StateAliveAlpha(director));
        if (motePresence > 0.004f)
        {
            float spread = Mathf.Max(0.04f, 1f - 0.92f * converge);
            Color starColor = Color.Lerp(new Color(0.58f, 0.78f, 1f), new Color(1f, 0.84f, 0.46f), Mathf.Clamp01(converge * 1.2f));
            for (int i = 0; i < 14; i++)
            {
                float angle = i * Mathf.PI * 2f / 14f + t * (0.16f + 0.55f * converge);
                Vector3 orbitPos = ringCenter + right * (Mathf.Cos(angle) * 0.34f * unit * spread)
                    + up * (Mathf.Sin(angle) * 0.27f * unit * spread)
                    - forward * (0.05f + Mathf.Sin(angle * 2f) * 0.10f);
                Vector3 pos = Vector3.Lerp(orbitPos, heart, converge * 0.85f);
                float twinkle = 0.65f + 0.35f * Mathf.Sin(t * 2.2f + i * 1.7f);
                view.Mote(pos, right, up, 0.0075f * unit, WithAlpha(starColor, motePresence * twinkle));
            }
        }

        if (glint > 0.004f)
        {
            Color gold = new Color(1f, 0.84f, 0.44f);
            view.Glow(heart, right, up, 0.30f * unit, WithAlpha(gold, 0.36f * glint));
            view.FourStar(heart, right, up, 0.05f * unit, 0.018f * unit, t * 0.8f, WithAlpha(gold, 0.9f * glint), 0.0032f * unit, forward);
        }
    }

    private static float StateAliveAlpha(FocalContinuum director)
    {
        if (director.State != FocalContinuumState.Returning) return 1f;
        return Mathf.Clamp01(1.15f - director.ConvergeAmount);
    }

    private static float ReadOsIdleSeconds()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        try
        {
            var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf(typeof(LastInputInfo)) };
            if (GetLastInputInfo(ref info))
            {
                uint nowTick = unchecked((uint)Environment.TickCount);
                uint idleMs = unchecked(nowTick - info.dwTime);
                return Mathf.Max(0f, idleMs / 1000f);
            }
        }
        catch { }
#endif
        return 0f;
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);
#endif
}
