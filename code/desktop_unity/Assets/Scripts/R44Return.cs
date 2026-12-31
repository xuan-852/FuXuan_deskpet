#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

public static partial class FxRuntime
{
    [FxExport("notice.resume44")]
    static FxUnit Resume44()=>FxUnit.Provide("notice.resume44",FxDomain.Startup,Think41,
        _=>features=>new R41Notice(features,true,new R42Reach()) { Interrupted=new R44Return() });
}

// Single unfinished question, with a verified anchor on the same exhibit.
// No hand, pose, previous gaze duration or authority survives preemption.
public sealed class R44Return
{
    public int Subject { get; private set; }=-1;
    public int Handle { get; private set; }=-1;
    public bool Pending=>Subject>=0;
    public bool Observed {get;private set;}
    public int Saved {get;private set;}
    public int Seen {get;private set;}
    public int Bids {get;private set;}
    Vector3 anchor;
    float since;
    long epoch;

    public void Forget()
    {
        Subject=Handle=-1;
        Observed=false;
        anchor=default;
        since=0;
    }

    public void Pause(int subject,int handle,Vector3 at,float t,long control,
        bool contact,float stroke)
    {
        if(Pending || !contact || subject<0 || handle<0 || !(stroke>=0 && stroke<.058f)
           || !(at.sqrMagnitude<1e8f) || !(t>=0 && t<1e8f)) return;
        Subject=subject;Handle=handle;anchor=at;since=t;epoch=control;Saved++;
    }

    public void Check(bool present,Vector3 at,float t,long control)
    {
        if(Pending && (!present || epoch!=control || !((at-anchor).sqrMagnitude<.20f*.20f)
           || !(t>=since && t-since<8f))) Forget();
    }

    public void Witness(int current,int confirmed)
    {
        if(!Pending || Observed || current!=Subject || confirmed!=current) return;
        Observed=true;Seen++;
    }

    public bool Reconsider(int current,int handle)
        =>Pending && Observed && current==Subject && Handle==handle;

    public void Bid(int current,int handle)
    {
        if(Reconsider(current,handle)) Bids++;
        Forget();
    }
}
#endif
