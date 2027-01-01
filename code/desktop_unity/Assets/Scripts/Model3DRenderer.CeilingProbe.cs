#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.M2;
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

    static bool Burst(float t, float a, float b) => t>=a && t<b;

    // Pure external-input scripts for R37 context37 comparisons. None of these
    // reads StageCenter, Anchor, pet position or any model state: both profiles
    // receive the identical sequence of coarse cells, input ticks, carets and
    // coarse window rectangles at the same t.
    static void InputContextScenario(string scenario, float t, ref uint tick,
        out int x, out int y, out float caret, out VisibleDesktopWindow[] windows, out DesktopGeometry stage)
    {
        stage=new DesktopGeometry(new DesktopRect(0,0,640,360),64,36);
        x=32; y=18; caret=-1;
        windows=Array.Empty<VisibleDesktopWindow>();
        if (scenario=="dirprobe")
        {
            // Short direction ground-truth probe: pointer parked at an interior
            // neutral cell (x=30 -> .477) so pointer-facing does not swing root
            // yaw; keyboard rhythm drives Flow. Caret locus .03 (left of her
            // projected head ~.065) in phase 1, .88 (far right) in phase 2.
            float lx = t < 20 ? .03f : .88f;
            x = 30; y = 18; caret = lx;
            bool pkeys = Burst(t, 4, 14) || Burst(t, 26, 36);
            if (pkeys) ++tick;
            windows = new[]
            {
                new VisibleDesktopWindow(new DesktopRect(4, 50, 200, 330), stage),
                new VisibleDesktopWindow(new DesktopRect(330, 50, 626, 330), stage)
            };
            return;
        }
        if (scenario=="fixedwork")
        {
            // One fixed window on the right; locus transfers inside it at t=74
            // while no keys are pressed and cursor is moved smoothly.
            float lx=t<74 ? .87f : .67f;
            if (t>=73 && t<75) lx=Mathf.Lerp(.87f,.67f,(t-73f)/2f);
            x=Mathf.Clamp((int)(64*lx),0,63); y=30;
            caret=lx;
            bool keys=Burst(t,6,15)||Burst(t,20,26)||Burst(t,33,41)||Burst(t,47,55)||Burst(t,62,70)||
                Burst(t,78,88)||Burst(t,93,101)||Burst(t,110,120)||Burst(t,128,138)||Burst(t,144,154);
            if (keys) ++tick;
            if (t>=73 && t<75) ++tick;
            windows=new[]{new VisibleDesktopWindow(new DesktopRect(360,55,628,275),stage)};
            return;
        }
        if (scenario=="transfer")
        {
            // Two static windows; caret locus moves left -> right -> left, then
            // typing continues without any caret (weak spatial evidence).
            float lx=t<38 ? .234f : t<82 ? .766f : .234f;
            float cursorX=lx;
            if (t>=36 && t<40) cursorX=Mathf.Lerp(.234f,.766f,(t-36f)/4f);
            else if (t>=78 && t<82) cursorX=Mathf.Lerp(.766f,.234f,(t-78f)/4f);
            x=Mathf.Clamp((int)(64*cursorX),0,63); y=30;
            bool hasCaret=t<116;
            caret=hasCaret ? lx : -1;
            bool keys=Burst(t,4,16)||Burst(t,20,32)||Burst(t,44,58)||Burst(t,62,72)||
                Burst(t,88,102)||Burst(t,106,114)||Burst(t,118,132)||Burst(t,136,150);
            if (keys || (t>=36 && t<40) || (t>=78 && t<82)) ++tick;
            windows=new[]
            {
                new VisibleDesktopWindow(new DesktopRect(30,55,270,265),stage),
                new VisibleDesktopWindow(new DesktopRect(370,55,610,265),stage)
            };
            return;
        }
        if (scenario=="disjoint")
        {
            // Held-out spatial evidence test (never used for tuning):
            // Phase A pointer parked left (cell x=2), caret locus on right (.85).
            // Evidence gone [60,114) with keys and caret both absent.
            // Phase B pointer moves and parks far right (cell x=61), caret locus
            // on the LEFT of her actual projection (.02). Evidence gone [130,160).
            x=t<110 ? 2 : t<112 ? Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(2f,61f,(t-110f)/2f)),0,63) : 61;
            y=18;
            caret=(Burst(t,10,20)||Burst(t,32,42)||Burst(t,50,60)) ? .85f : Burst(t,116,128) ? .02f : -1f;
            bool dkeys=Burst(t,10,18)||Burst(t,30,38)||Burst(t,50,58)||Burst(t,116,126);
            if (dkeys || (t>=110 && t<112)) ++tick;
            windows=new[]
            {
                new VisibleDesktopWindow(new DesktopRect(12,50,225,330),stage),
                new VisibleDesktopWindow(new DesktopRect(330,50,626,330),stage)
            };
            return;
        }
        if (scenario=="visualonly" || scenario=="pixchange" || scenario=="pixheld" || scenario=="pixsep" || scenario=="pixtrail")
        {
            // Fixed window rectangle, fixed parked pointer, no caret. visualonly
            // has static pixels the whole time (negative); pixchange changes only
            // local pixel patterns in ScreenChanges, plus a keyboard-only Flow
            // segment [138,158) with caret still absent. Neither fabricates M15
            // window geometry pulses or locus positions.
            x=4; y=2; caret=-1;
            // Pure monotonic surrogate of input timestamps: 4 keyboard updates
            // per second in [138,158) with stationary cursor and no caret.
            if (scenario=="pixchange" && t>=138 && t<158) tick=(uint)(1+(int)((t-138f)*4f));
            if (scenario=="pixsep" && t>=148 && t<158) tick=(uint)(1+(int)((t-148f)*4f));
            windows=new[]{new VisibleDesktopWindow(new DesktopRect(40,40,600,320),stage)};
            return;
        }
        // events: zero typing, fixed cursor cell. Only window geometry changes.
        x=12; y=8;
        var list=new System.Collections.Generic.List<VisibleDesktopWindow>();
        list.Add(new VisibleDesktopWindow(new DesktopRect(440,30,630,170),stage)); // W_base
        if (t>=14 && t<56)
            list.Add(new VisibleDesktopWindow(new DesktopRect(t<36?20:0,t<36?30:10,t<36?220:240,t<36?170:190),stage));
        else
        {
            float u=Mathf.Clamp01((t-56f)/10f);
            int ml=Mathf.RoundToInt(110*u), mt=Mathf.RoundToInt(10+30*u);
            list.Add(new VisibleDesktopWindow(new DesktopRect(ml,mt,ml+240,mt+180),stage));
        }
        if (t>=84 && t<112)
            list.Add(new VisibleDesktopWindow(new DesktopRect(60,235,280,340),stage)); // W_second
        if (t>=132)
            list.Add(new VisibleDesktopWindow(new DesktopRect(430,230,630,345),stage)); // W_late
        windows=list.ToArray();
    }

    internal static bool IsPixelScenario => Scenario=="pixchange" || Scenario=="visualonly" || Scenario=="pixheld" || Scenario=="pixsep" || Scenario=="pixtrail";

    // Pixel region authorization schedule. visualonly is authorized for the
    // entire run so its zero-response result cannot be attributed to denial.
    internal static bool PixelRegionAuthorizedAt(float t) =>
        Scenario=="visualonly" || Scenario=="pixheld" || Scenario=="pixsep" || t < 90f || t >= 104f;

    // Bottom-up BGRA test pattern (same row convention as GetDIBits and
    // ScreenChanges.SampleBlocks). Pure function of t and buffer size: fixed
    // base image with optional local patches whose content/color changes only
    // on scripted transitions. ScreenChanges performs the real block diff.
    internal static byte[] RenderPixelPattern(float t, int rw, int rh)
    {
        if (Scenario=="pixheld") return RenderHeldPattern(t,rw,rh);
        if (Scenario=="pixsep" || Scenario=="pixtrail") return RenderSeparatedPixelPattern(t,rw,rh);
        byte[] bgra=new byte[rw*rh*4];
        int leftMode=0, rightMode=0; // 0=base, 1=amber(A), 2=cyan(B)
        if (Scenario=="pixchange")
        {
            if (t>=10 && t<26) leftMode=1;
            else if (t>=28 && t<48) rightMode=1;
            else if (t>=48 && t<72) leftMode=(Mathf.FloorToInt((t-48f))%2==0) ? 1 : 2;
            else if (t>=92 && t<104) { rightMode=2; if (t>=96) leftMode=2; }
            else if (t>=104 && t<108) { leftMode=2; rightMode=2; }
            else if (t>=108 && t<119) { leftMode=1; rightMode=2; }
            else if (t>=119 && t<140) { leftMode=1; rightMode=1; }
            else if (t>=140) { leftMode=2; rightMode=1; }
        }
        for (int py=0; py<rh; ++py)
        {
            int bufRow=rh-1-py; // bottom-up buffer row for logical top-down py
            for (int px=0; px<rw; ++px)
            {
                int c=px*24/rw, r=py*16/rh;
                int mode=0;
                if (c>=0 && c<3 && r>=5 && r<11) mode=leftMode;
                else if (c>=16 && c<20 && r>=5 && r<11) mode=rightMode;
                int o=(bufRow*rw+px)*4;
                byte b=40, g=44, rch=48;
                if (mode==1) { b=40; g=230; rch=240; }
                else if (mode==2) { b=240; g=225; rch=45; }
                bgra[o]=b; bgra[o+1]=g; bgra[o+2]=rch; bgra[o+3]=255;
            }
        }
        return bgra;
    }

    // Held-out NON-grid-aligned / thin-bar / striped / local-scroll test frames
    // (exact pixel coordinates inside an unaligned region; never used to tune).
    // Separated general pixel-change matrix. Pure function of t and buffer size;
    // every element freezes in place when it stops (no jump-back-to-base artefacts).
    // Local coordinates are relative to the authorized region top-left; with the
    // default region (x=0, y~.12H, w~.64W) these map to well-separated screen sites.
    static byte[] RenderSeparatedPixelPattern(float t, int rw, int rh)
    {
        byte[] bgra = new byte[rw*rh*4];
        for (int i=0; i<bgra.Length; i+=4) { bgra[i]=40; bgra[i+1]=44; bgra[i+2]=48; bgra[i+3]=255; }
        // A fixed window with a growing, then receding band. Only the newly
        // exposed edge changes, with no pointer, keyboard or actor feedback.
        if (Scenario=="pixtrail")
        {
            int k=Mathf.Clamp(Mathf.FloorToInt((t-24f)*2f)+1,0,4)
                - Mathf.Clamp(Mathf.FloorToInt((t-54f)*2f)+1,0,4);
            if (k>0) FillRect(bgra,rw,rh,(6-k)*rw/24,6*rh/16,6*rw/24,10*rh/16,40,230,240);
            return bgra;
        }
        // Persistent block C: A up to 62s, alternates A/B every 1.2s in [62,86),
        // freezes at B (k=19 parity) for t>=86 so stopping creates zero jump.
        byte cb=40, cg=230, cr=240;
        if (t>=86f) { cb=240; cg=225; cr=45; }
        else if (t>=62f && (((int)System.Math.Floor((t-62f)/1.2f))%2)==1) { cb=240; cg=225; cr=45; }
        FillRect(bgra,rw,rh,600,380,708,452,cb,cg,cr);

        // [10,20) left block A appears; [20,30) removed (vanish); [30,40) right block B.
        if (t>=10f && t<20f) FillRect(bgra,rw,rh,150,160,260,236,40,230,240);
        if (t>=30f && t<40f) FillRect(bgra,rw,rh,1260,220,1380,290,240,225,45);

        // [40,58) local scroll inside x=980..1160,y=80..320; [58,62) frozen in place.
        if (t>=40f && t<62f)
        {
            float ts = Mathf.Min(t, 58f);
            int off = (int)((ts-40f)*16f);
            for (int y=80; y<320; y++)
                if (((y+off)%29+29)%29 < 14)
                    for (int x=980; x<1160; x++) PutPx(bgra,rw,rh,x,y,240,225,45);
        }

        // [88,102) sparse random pixel noise (0.5% pixels per 2Hz slot) false-positive negative.
        if (t>=88f && t<102f)
        {
            int slot = (int)((t-88f)*2f);
            for (int y=560; y<800; y++)
            for (int x=1100; x<1500; x++)
            {
                unchecked
                {
                    int h = x*73856093 ^ y*19349663 ^ slot*83492791;
                    h = (h ^ (h >> 13)) * 1274126177;
                    h = h ^ (h >> 16);
                    if ((h & 1023) < 5) PutPx(bgra,rw,rh,x,y,240,230,240);
                }
            }
        }

        // [106,122) equal-energy jump: L <-> R swaps at 110, 114, 118 (pure t schedule).
        if (t>=106f && t<122f)
        {
            bool onLeft = t<110f || (t>=114f && t<118f);
            if (onLeft) FillRect(bgra,rw,rh,260,480,370,554,40,230,240);
            else FillRect(bgra,rw,rh,900,480,1010,554,40,230,240);
        }

        // [124,144) held-out diagonal band movement (never tuned on); [144,148) frozen.
        if (t>=124f && t<148f)
        {
            float ts = Mathf.Min(t, 144f);
            int off = (int)((ts-124f)*24f);
            for (int y=180; y<390; y++)
            for (int x=760; x<980; x++)
                if (((x-y+off)%43+43)%43 < 17) PutPx(bgra,rw,rh,x,y,40,230,240);
        }

        // [150,160) new pixel block appearing during keyboard-only Flow [148,158).
        if (t>=150f) FillRect(bgra,rw,rh,1450,500,1566,582,40,230,240);
        return bgra;
    }

    static byte[] RenderHeldPattern(float t, int rw, int rh)
    {
        byte[] bgra=new byte[rw*rh*4];
        // Base fill
        for (int i=0; i<bgra.Length; i+=4) { bgra[i]=40; bgra[i+1]=44; bgra[i+2]=48; bgra[i+3]=255; }
        if (t<12) return bgra; // static hold negative
        if (t<28)
        {
            FillRect(bgra,rw,rh,283,137,381,201,40,230,240); // irregular 98x64 patch at unaligned (283,137)
            return bgra;
        }
        if (t<44)
        {
            // Thin high-contrast bar 317x11 at arbitrary y offset (BlueLake's miss-prone case)
            FillRect(bgra,rw,rh,173,211,490,222,40,230,240);
            return bgra;
        }
        if (t<62)
        {
            // 4px bright stripes every 10px, shifting phase by 4px at t=49 and t=53
            int shift=(t<49 ? 0 : t<53 ? 4 : 8);
            for (int y=160; y<360; y++)
                if (((y+shift)%10)<4)
                    for (int x=210; x<530; x++) PutPx(bgra,rw,rh,x,y,40,230,240);
            return bgra;
        }
        if (t<84)
        {
            // Local vertical scroll inside a fixed sub-rectangle at ~22 px/s
            int off=(int)((t-62f)*22f);
            for (int y=180; y<380; y++)
                for (int x=560; x<664; x++)
                    if (((y+off)%29)<14) PutPx(bgra,rw,rh,x,y,240,225,45);
            return bgra;
        }
        return bgra; // [84,..) static base recovery tail
    }

    static void PutPx(byte[] bgra, int rw, int rh, int px, int py, byte b, byte g, byte r)
    {
        if (px<0 || px>=rw || py<0 || py>=rh) return;
        int o=((rh-1-py)*rw+px)*4;
        bgra[o]=b; bgra[o+1]=g; bgra[o+2]=r; bgra[o+3]=255;
    }

    static void FillRect(byte[] bgra, int rw, int rh, int x0, int y0, int x1, int y1, byte b, byte g, byte r)
    {
        for (int y=y0; y<y1; y++) for (int x=x0; x<x1; x++) PutPx(bgra,rw,rh,x,y,b,g,r);
    }

    internal static void Input(float t, ref uint tick, out int x, out int y,
        out float caret, out VisibleDesktopWindow[] windows, out DesktopGeometry stage)
    {
        if (Scenario=="fixedwork" || Scenario=="transfer" || Scenario=="events" || Scenario=="disjoint" || Scenario=="visualonly" || Scenario=="pixchange" || Scenario=="pixheld" || Scenario=="pixsep" || Scenario=="pixtrail" || Scenario=="dirprobe")
        {
            InputContextScenario(Scenario,t,ref tick,out x,out y,out caret,out windows,out stage);
            return;
        }
        float phase=t-(Round(t)==0?0:Round(t)==1?32:82);
        // A paired diagnostic. Move only the synthetic caret during a burst,
        // let the pointer expire without a caret, then restore a live caret.
        bool cross=Scenario=="cross";
        bool transfer=cross && Round(t)==0;
        bool stale=cross && Round(t)==1;
        // r46work reuses just the first 32 s of work, shifted to round 1.
        // Prepare snapshots the anchor once at 32 s. Before 32 s and from 64 s
        // onward the input is identical to quiet, independent of actor choices.
        // The later probe uses the same sampled window and input at the third
        // fixed epoch. No reference to the resident, chosen goal or artwork.
        bool delayedWork=Scenario=="r46work" && Burst(t,32f,64f) ||
            (Scenario=="r47work" || Scenario=="twoscreens" || Scenario=="secondwork") && Burst(t,82f,114f);
        // Short input at a fixed column, without moving a window or cursor.
        // No internal trigger, ticket, target or progress dependency.
        bool pulse=Scenario=="r47pulse" && Burst(t,82f,83.75f);
        bool occupied=cross || delayedWork || Scenario=="work" || Scenario=="fallback" || Scenario=="far";
        bool window=occupied || Scenario=="window";
        bool keys=pulse || occupied && (stale ? phase>=18 && phase<36 : phase>=6 && phase<24);
        bool drag=window && phase>=2 && phase<11;
        // Move the same rectangle during the first four seconds with no typing,
        // and the next five while typing. Use a second position after the pause.
        int offset=drag ? (int)((phase-2)*9):0;
        int left=70+Math.Abs(offset%48-24)*9;
        stage=new DesktopGeometry(new DesktopRect(0,0,640,360),64,36);
        windows=window ? new[]{new VisibleDesktopWindow(new DesktopRect(left,50,left+300,270),stage)}
            : Array.Empty<VisibleDesktopWindow>();
        float col=pulse ? .85f : Scenario=="far" || transfer ? (Anchor>.5f?.15f:.85f) : Anchor;
        x=window && phase>=4 ? Mathf.Clamp((int)(64*col),0,63) : 4;
        y=window && phase>=4 ? 33 : 2;
        if (keys || window && phase>=4 && phase<4.25f) ++tick;
        caret=keys && !stale && Scenario!="fallback" ? (transfer && phase>=18 ? Anchor : col) : -1;
    }
}

public partial class Model3DRenderer
{
    int _ceilingPixelSamples;

    // Isolated pixel-diff driver for Ceiling C only. Uses the production
    // ScreenChanges Authorize/TryBegin/Submit/TryConsume and ReceiveDesktopHit
    // path. Never calls GDI TryCaptureScreenRegion on the private desktop and
    // never enables ambient radar or new permissions.
    // Probe supplies ONLY region grant/revoke. Sampling and hotspot consumption
    // run through production PollScreenPerception + UpdateScreenObservation.
    void PollCeilingPixelAuthorization()
    {
        float t=CeilingElapsed;
        if (!CeilingProbe.PixelRegionAuthorizedAt(t))
        {
            if (ScreenRegionAuthorized)
            {
                _screenChanges.Revoke();
                _desktopHit=null;
                _desktopFresh=false;
            }
            return;
        }
        int W=Mathf.Max(640,Screen.width), H=Mathf.Max(480,Screen.height);
        var sysSize=WindowsScreenInput.Size;
        int availW=sysSize.x>0 ? Mathf.Min(W,sysSize.x) : W;
        int availH=sysSize.y>0 ? Mathf.Min(H,sysSize.y) : H;
        RectInt region;
        if (CeilingProbe.Scenario=="pixheld")
        {
            int rw=Mathf.Min(907,availW-137), rh=Mathf.Min(613,availH-113);
            region=new RectInt(137,113,rw,rh);
        }
        else
        {
            int rw=(int)(availW*.64f), rh=(int)(availH*.56f);
            rw-=rw%24; rh-=rh%16;
            region=new RectInt(0,(int)(availH*.12f),rw,rh);
        }
        _authorizedDisplaySize=sysSize;
        if (!ScreenRegionAuthorized || !_screenChanges.Region.Value.Equals(region))
        {
            if (_screenChanges.Authorize(region,new Vector2Int(W,H)))
            {
                _desktopHit=null; _desktopFresh=false;
            }
        }
    }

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