#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

// Reuse the same pose writer. The moving subject supplies the last submitted
// pad as an initial condition instead of starting from the unshaped sleeve.
internal readonly struct R44Pad
{
    internal readonly bool Live;
    internal readonly Vector3 Last;

    internal R44Pad(Vector3 p)
    {
        Live=p.sqrMagnitude<1e8f;
        Last=p;
    }

    internal float Speed(Vector3 cursor,Vector3 goal,bool contact)
    {
        if(contact) return .195f;
        if(!Live) return .60f;
        float remaining=(goal-cursor).magnitude;
        return Lerp(.47f,.94f,SmoothStep(0,1,InverseLerp(.018f,.32f,remaining)));
    }
}
#endif
