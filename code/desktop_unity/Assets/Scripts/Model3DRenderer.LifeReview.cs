using System;
using System.Globalization;
using System.IO;
using UnityEngine;
#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
#endif

// Review switches have no effect in the installed account.
internal static class LifeReview
{
    internal static readonly bool Enabled = DailyMotion.Enabled && DataPathConfig.IsTestMode &&
        DataPathConfig.DataRoot.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase) &&
        Environment.GetEnvironmentVariable("FX_R26_REVIEW") == "1";
    internal static readonly bool Empty = Enabled && Environment.GetEnvironmentVariable("FX_R26_EMPTY") == "1";
    // Keep shortcuts, pixel sampling and the cursor out of a geometry-only run.
    internal static readonly bool Geometry = Empty && Environment.GetEnvironmentVariable("FX_R27_GEOMETRY") == "1";
    internal static readonly bool Threshold = Empty &&
        Environment.GetEnvironmentVariable("FX_COURTYARD") == "1" &&
        Environment.GetEnvironmentVariable("FX_COURTYARD_STUDY") == "1" &&
        Environment.GetEnvironmentVariable("FX_COURTYARD_THRESHOLD") == "1";
    static readonly string mode = Environment.GetEnvironmentVariable("FX_R38_MODE");
    internal static readonly bool Balance = Empty && !Geometry && !Threshold &&
        Environment.GetEnvironmentVariable("FX_COURTYARD")=="1" &&
        Environment.GetEnvironmentVariable("FX_COURTYARD_STUDY")=="1" &&
        (mode=="balance" || mode=="forget");
    internal static readonly bool SeatEnabled = Empty &&
        Environment.GetEnvironmentVariable("FX_COURTYARD")=="1" &&
        Environment.GetEnvironmentVariable("FX_COURTYARD_STUDY")=="1" &&
        Environment.GetEnvironmentVariable("FX_COURTYARD_SEAT")=="1";
    internal static readonly string SeatMode = Environment.GetEnvironmentVariable("FX_SEAT_MODE") ?? "";
    internal static float SeatHeightSet
    {
        get
        {
            string raw = Environment.GetEnvironmentVariable("FX_SEAT_HEIGHT");
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float h) && h >= 0.72f && h <= 1.55f)
                return h;
            return 1.08f;
        }
    }
    internal static float SeatStartOffsetPx
    {
        get
        {
            string raw = Environment.GetEnvironmentVariable("FX_SEAT_START");
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= -600f && v <= 600f)
                return v;
            return 0f;
        }
    }
    internal static readonly bool Forget = Balance && mode=="forget";
    internal static readonly bool Wings = Threshold && Environment.GetEnvironmentVariable("FX_R36_WINGS")=="1";
    internal static readonly bool Reverie = Wings && Environment.GetEnvironmentVariable("FX_R37_REVERIE")=="1";
    internal static readonly bool DrawMemory = Balance || (Reverie && Environment.GetEnvironmentVariable("FX_R37_PLAIN")!="1");
    internal static readonly bool East = Wings && Environment.GetEnvironmentVariable("FX_R36_EAST")=="1";
    internal static readonly bool Control = Geometry && Environment.GetEnvironmentVariable("FX_R27_CONTROL") == "1";
    internal static readonly bool Baseline = Enabled && Environment.GetEnvironmentVariable("FX_R26_BASELINE") == "1";
    internal static int Seed(int fallback) => Enabled &&
        int.TryParse(Environment.GetEnvironmentVariable("FX_R26_SEED"), out int seed) && seed>0 ? seed : fallback;
}
#if UNITY_EDITOR || FX_DAILY
public partial class Model3DRenderer
{
    private bool _traceError;
    private void ReviewChoice(M18Plan p, M18Input input, double now, float yaw, string reason)
    {
        if (!LifeReview.Enabled || _traceError || (LifeReview.Threshold || LifeReview.Balance) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FX_R26_SECONDS"))) return;
        try
        {
            var fmt = CultureInfo.InvariantCulture;
            string row = string.Join(",", now.ToString("F3",fmt), StageCenter, yaw.ToString("F0",fmt),
                _m17.Operation, _m17Drive.Reason, _m17Drive.Activity, p.Motive, p.Result, p.Look, p.Side,
                p.Reach.ToString("F2",fmt), input.LeftProgress.ToString("F2",fmt), input.RightProgress.ToString("F2",fmt),
                input.Stable?1:0, p.HoldTravel?1:0, input.GoalPending?1:0, reason,
                _m17Sense.Status, _m17Sense.Window.Strength.ToString("F2",fmt),
                _m17Drive.Facing.ToString("F0",fmt),
                _lookAtController.CurrentEyeAnglesDeg.x.ToString("F1",fmt),
                _lookAtController.CurrentHeadAnglesDeg.x.ToString("F1",fmt));
            if (LifeReview.Geometry) row+=string.Format(fmt,",{0},{1},{2},{3:F0}",
                _desktopLook?.Engaged==true ? 1 : 0, _desktopLook?.OwnsTurn==true ? 1 : 0,
                _desktopLook?.Seen==true ? 1 : 0, p.Desktop ? _desktopResidual : 0);
            File.AppendAllText(Path.Combine(DataPathConfig.DataRoot,"plan.csv"),row+"\n");
        }
        catch (Exception) { _traceError = true; Debug.LogWarning("[LifeReview] trace unavailable"); }
    }
}
#endif
