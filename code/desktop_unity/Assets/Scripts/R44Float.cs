#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

// Material variant. Air resistance and afterglow depend on the seed and
// its received impulse. Neither the character nor target choice is input.
internal sealed partial class R41Bloom
{
    [FxExport("ink.float44")]
    static FxUnit Float44()=>FxUnit.Provide("ink.float44",FxDomain.Startup,FxRuntime.Ink41,
        _=>()=>new R41Bloom().WithFireflies(true).WithFloat44());

    // Suppress the private wind and telemetry even when testing the daily graph in C.
    internal static R41Bloom DailyFloat46()=>new R41Bloom().WithFireflies(dew:true,integrated:true).WithFloat44();

    R41Bloom WithFloat44()
    {
        for(int i=0;i<field.Seeds.Length;i++)
        {
            ref var s=ref field.Seeds[i];
            if(!s.Fixed && s.Looseness>.40f)
                s.Float=SmoothStep(0,1,InverseLerp(.68f,.97f,s.Patience));
        }
        return this;
    }
}

public static class R44Float
{
    public static float Intensity(float affinity,in R43Flight.Light l)
        =>affinity*SmoothStep(0,1,InverseLerp(.07f,.19f,l.Excursion))
          *SmoothStep(0,1,InverseLerp(.18f,1.36f,l.Freedom));

    public static void Coast(ref R43Flight.Light l,float affinity,bool pushed,float wind,float dt)
    {
        if(!(affinity>0 && dt>0 && dt<=.06001f)) return;
        // Energetic lights lose their initial velocity faster, then hover in
        // the ambient current before the ordinary spring takes over.
        if(pushed || wind>.035f)
            l.Freedom=Max(l.Freedom,3.16f*affinity*Clamp01(1.7f*l.Charge));
        float still=1-SmoothStep(0,1,InverseLerp(.04f,.67f,wind));
        if(!pushed && l.Freedom>.10f) l.Velocity*=Exp(-dt*3.28f*affinity*still);
    }
}
#endif
