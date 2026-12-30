#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Perception;

// A/B are controlled upper-body trials. C supplies observations only.
// Never collect a window, pointer, screen or keyboard event on a live desktop.
internal static class CeilingProbe
{
    internal static readonly string Mode = Select();
    internal static readonly string Scenario = Environment.GetEnvironmentVariable("FX_CEILING_INPUT") ?? "";
    internal static double Origin = double.PositiveInfinity;
    internal static float TimeSec => (float)Math.Max(0, Time.realtimeSinceStartupAsDouble-Origin);
    internal static float Anchor;
    internal static int Episode = -1;

    static string Select()
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        string mode = Environment.GetEnvironmentVariable("FX_CEILING");
        if ((mode=="A" || mode=="B" || mode=="C" || mode=="D") && LifeReview.Empty && !LifeReview.Geometry &&
            !LifeReview.Balance && !LifeReview.Threshold && DataPathConfig.IsTestMode &&
            Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD")=="1" &&
            int.TryParse(Environment.GetEnvironmentVariable("FX_R26_SECONDS"),out int seconds) &&
            seconds>=10 && seconds<=165 &&
            string.Equals(DataPathConfig.DataRoot, DailyMotion.Profile, StringComparison.OrdinalIgnoreCase))
        {
            var dir = new DirectoryInfo(DailyMotion.Profile);
            if (!dir.FullName.StartsWith(@"E:\FuXuanLab\scratch\",StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(dir.FullName,"MANIFEST.json")) ||
                !File.Exists(Path.Combine(dir.FullName,".ceiling-opt-in"))) return "";
            for (var d=dir;d!=null;d=d.Parent)
                if((d.Attributes & FileAttributes.ReparsePoint)!=0) return "";
            return mode;
        }
#endif
        return "";
    }

    // Fixed screen region chosen ONCE per episode, never chases the actor.
    internal static void Prepare(int center, int width)
    {
        int round=Round(TimeSec);
        if (round==Episode) return;
        Episode=round;
        Anchor=Mathf.Clamp01(center/(float)Math.Max(1,width));
    }
    internal static int Round(float t) => t<32?0:t<82?1:2;

    internal static void Input(float t, ref uint tick, out int x, out int y,
        out float caret, out VisibleDesktopWindow[] windows, out DesktopGeometry stage)
    {
        float phase=t-(Round(t)==0?0:Round(t)==1?32:82);
        // A paired diagnostic. Move only the synthetic caret during a burst,
        // let the pointer expire without a caret, then restore a live caret.
        bool cross=Scenario=="cross";
        bool transfer=cross && Round(t)==0;
        bool stale=cross && Round(t)==1;
        bool occupied=cross || Scenario=="work" || Scenario=="fallback" || Scenario=="far";
        bool window=occupied || Scenario=="window";
        bool keys=occupied && (stale ? phase>=18 && phase<36 : phase>=6 && phase<24);
        bool drag=window && phase>=2 && phase<11;
        // Move the same rectangle during the first four seconds with no typing,
        // and the next five while typing. Use a second position after the pause.
        int offset=drag ? (int)((phase-2)*9):0;
        int left=70+Math.Abs(offset%48-24)*9;
        stage=new DesktopGeometry(new DesktopRect(0,0,640,360),64,36);
        windows=window ? new[]{new VisibleDesktopWindow(new DesktopRect(left,50,left+300,270),stage)}
            : Array.Empty<VisibleDesktopWindow>();
        float col=Scenario=="far" || transfer ? (Anchor>.5f?.15f:.85f) : Anchor;
        x=window && phase>=4 ? Mathf.Clamp((int)(64*col),0,63) : 4;
        y=window && phase>=4 ? 33 : 2;
        if (keys || window && phase>=4 && phase<4.25f) ++tick;
        caret=keys && !stale && Scenario!="fallback" ? (transfer && phase>=18 ? Anchor : col) : -1;
    }
}

public partial class Model3DRenderer
{
    string CeilingMode => CeilingProbe.Mode;
    float CeilingElapsed => CeilingProbe.TimeSec;

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    bool TryCeilingTarget()
    {
        if (CeilingMode!="A" && CeilingMode!="B" && CeilingMode!="D") return false;
        float t=CeilingElapsed;
        _m17Facing = t<20 ? 0 : t<70 ? 32 : t<93 ? 83 : t<125 ? -28 : 0;
        _m18Cancel=false;
        M18Goal goal=default;
        CeilingReference(t,CeilingMode,ref goal);
        bool sent=SubmitBodyGoal(goal);
        string path=Path.Combine(DailyMotion.Profile,"control.csv");
        if (!File.Exists(path))
            File.WriteAllText(path,"elapsed,frame,facing,operation,side,reach,lift,pair,spread,bend,incline,offset,depth,sent,requested,published\n");
        File.AppendAllText(path,FormattableString.Invariant($"{t:F5},{Time.frameCount},{_m17Facing},{_m17.Operation},{goal.Side},{goal.Reach:F4},{goal.Lift:F4},{goal.Pair:F4},{goal.Spread:F4},{goal.Bend:F4},{goal.Incline:F4},{goal.Offset:F4},{goal.Depth:F4},{(sent?1:0)},{_m17.RequestedGeneration},{_m17.PublishedGeneration}\n"));
        return true;
    }
#endif
}
#endif