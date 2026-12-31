#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;

// Private trial. An unordered set of samples, expressed in metres. The only
// receipt that can change the mask is a post-commit fingertip observation.
public sealed class R39Canvas
{
    public const float Radius = .012f;
    readonly Vector3[] points;
    readonly bool[] lit;
    readonly int[] misses;
    int lastFrame = -1;
    float stall, best;
    bool blocked;
    public int Target { get; private set; } = -1;
    public int Count { get; private set; }
    public int Retries { get; private set; }
    public bool Done => Count == points.Length;
    public bool Exhausted { get; private set; }
    public float MaxHit { get; private set; }
    internal bool[] Mask => lit;
    public Vector3 Goal => Target >= 0 ? points[Target] : Vector3.zero;
    public bool Filled(int i) => lit[i];

    public R39Canvas(Vector3[] samples)
    {
        if (samples == null || samples.Length == 0) throw new ArgumentException("No samples");
        points = (Vector3[])samples.Clone();
        foreach (var p in points)
            if (!Finite(p)) throw new ArgumentException("Invalid sample");
        lit = new bool[points.Length];
        misses = new int[points.Length];
    }

    static bool Finite(Vector3 p) => p.sqrMagnitude < 100f;
    static bool Earlier(Vector3 a,Vector3 b) => a.x != b.x ? a.x < b.x :
        a.y != b.y ? a.y < b.y : a.z < b.z;

    // Stay on the current stroke until it is reached or stops getting closer.
    // Choose by actual distance; array order and object identity carry no meaning.
    void Select(Vector3 tip)
    {
        Target = -1;
        float score = float.PositiveInfinity;
        for (int i=0;i<points.Length;++i)
        {
            if (lit[i] || misses[i]>=2) continue;
            float cost=(tip-points[i]).magnitude + .11f*misses[i];
            if (cost < score || (cost == score && Earlier(points[i],Goal)))
            {
                Target=i;
                score=cost;
            }
        }
        Exhausted = Target < 0 && !Done;
        best=float.PositiveInfinity;
        stall=0;
    }

    public int Observe(int frame, Vector3 tip, bool authorised, bool supported, float dt)
    {
        if (frame <= lastFrame) return 0;
        lastFrame=frame;
        if (!authorised || !supported || !Finite(tip))
        {
            Target=-1;
            return 0;
        }
        if (Done || Exhausted) return 0;
        if (Target < 0) { Select(tip); return 0; }
        int before=Count;
        for (int i=0;i<points.Length;++i)
        {
            if (lit[i]) continue;
            float sq=(tip-points[i]).sqrMagnitude;
            if (sq > Radius*Radius) continue;
            lit[i]=true;
            Count++;
            MaxHit=Mathf.Max(MaxHit,Mathf.Sqrt(sq));
        }
        // Evidence that the tool works again invalidates earlier estimates
        // of unreachable regions. Without a new mark, retries stay bounded.
        if (blocked && Count>before)
        {
            Array.Clear(misses,0,misses.Length);
            blocked=false;
        }
        float distance=(tip-Goal).magnitude;
        if (distance < best-.002f || Count!=before)
        {
            best=distance;
            stall=0;
        }
        else stall+=Mathf.Clamp(dt,0,.08f);
        if (lit[Target]) Select(tip);
        else if (stall>1.15f)
        {
            // Temporarily de-prioritise a whole blocked neighbourhood.
            for(int i=0;i<points.Length;i++)
                if ((points[i]-Goal).sqrMagnitude<.0016f && !lit[i]) misses[i]++;
            blocked=true;
            Retries++;
            Select(tip);
        }
        return Count-before;
    }
}
#endif
