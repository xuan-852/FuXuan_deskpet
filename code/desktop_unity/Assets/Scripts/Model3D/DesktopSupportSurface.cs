using UnityEngine;

// Isolated support fixture. Geometry can constrain an existing movement; it does not select a gesture.
internal sealed class DesktopSupportSurface : System.IDisposable
{
    private const float PalmRadius = .018f;
    private readonly BoxCollider _edge;
    private readonly SphereCollider _palm;
    private readonly bool[] _touching = new bool[2];
    private readonly Vector3[] _lastPalm = new Vector3[2];
    private int _version;
    private float _previousTime;
    private int _previousMask;
    private float _nextTrace;
    private bool _disposed;
    internal static bool LastCalibrationPassed { get; private set; }
    internal bool HasContact => _touching[0] || _touching[1];

    internal DesktopSupportSurface(Vector3 floor, Vector3 forward, float height)
    {
        var table = new GameObject("Isolated desktop support surface");
        table.transform.SetPositionAndRotation(floor + forward * .24f + Vector3.up * (height - .025f), Quaternion.LookRotation(forward));
        _edge = table.AddComponent<BoxCollider>();
        _edge.size = new Vector3(.8f, .05f, .38f);
        _edge.isTrigger = false;
        _palm = new GameObject("Committed palm contact probe").AddComponent<SphereCollider>();
        _palm.radius = PalmRadius;
        _palm.isTrigger = true;
        _palm.enabled = true;
        _palm.transform.position = floor + Vector3.down * 10f;
        Physics.SyncTransforms();
        Vector3 top = table.transform.position + Vector3.up * (_edge.size.y * .5f);
        bool positive = Contact(top + Vector3.up * (PalmRadius * .5f), out _, out float measured);
        bool negative = Contact(top + Vector3.up * (PalmRadius * 2f), out _, out _);
        LastCalibrationPassed = positive && !negative && measured > 0f;
        Debug.Log($"[SupportCalibration] height={height:F3} positive={positive} separated={negative} depth={measured:F4}");
    }

    private bool Contact(Vector3 palm, out Vector3 normal, out float depth)
    {
        normal = Vector3.zero;
        depth = 0f;
        if (_disposed || _edge == null || _palm == null) return false;
        return Physics.ComputePenetration(_palm, palm, Quaternion.identity, _edge, _edge.transform.position,
            _edge.transform.rotation, out normal, out depth);
    }

    internal bool ProbeContact(Vector3 palm, out Vector3 normal, out float depth) => Contact(palm, out normal, out depth);

    private static Vector3 Palm(PoseFrame frame, bool left)
    {
        var wrist = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        var knuckle = left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal;
        return Vector3.Lerp(frame.WorldMatrix(wrist).GetColumn(3), frame.WorldMatrix(knuckle).GetColumn(3), .65f);
    }

    internal void Constrain(PoseFrame frame, bool left)
    {
        if (_disposed) return;
        var wrist = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        var elbow = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
        var shoulder = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
        if (!frame.HasBone(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal)) return;
        Vector3 palm = Palm(frame,left);
        if (!_edge.Raycast(new Ray(palm + Vector3.up * .12f, Vector3.down), out var hit, .15f)) return;
        float correction = hit.point.y + PalmRadius - .001f - palm.y;
        if (correction <= 0 || correction > .10f) return;
        Vector3 pos = frame.WorldMatrix(wrist).GetColumn(3);
        Vector3 pole = Vector3.ProjectOnPlane((Vector3)frame.WorldMatrix(elbow).GetColumn(3) - pos,
            (Vector3)frame.WorldMatrix(shoulder).GetColumn(3) - pos);
        Vector3 target = pos + hit.normal * correction;
        frame.SolveTwoBone(shoulder, elbow, wrist, target, pole, 1f, frame.WorldRotation(wrist));
        frame.SetHandSupport(left, new PoseFrame.HandSupport(target, hit.point, hit.normal, 1f));
    }

    internal void Observe(PoseFrame frame, string intent, string provider, string authority, long epoch, bool responding)
    {
        if (_disposed) return;
        _version++;
        // The EditMode fixture has no game frame clock. Its wait and its
        // contact samples must use the same monotonic clock.
        float now = Application.isPlaying ? Time.unscaledTime : Time.realtimeSinceStartup;
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            if (!frame.HasBone(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal)) continue;
            Vector3 palm = Palm(frame,left);
            bool touch = ProbeContact(palm, out Vector3 normal, out float depth);
            bool changed = touch != _touching[i];
            float slip = touch && _touching[i] && now > _previousTime ? Vector3.ProjectOnPlane(palm-_lastPalm[i],normal).magnitude/(now-_previousTime) : 0f;
            if (changed || now >= _nextTrace || _version == 1)
            {
                Vector3 point = touch ? palm - normal * (PalmRadius-depth) : Vector3.zero;
                var expected = left ? frame.LeftHandSupport : frame.RightHandSupport;
                Vector3 local = _edge.transform.InverseTransformPoint(palm);
                Debug.Log(System.FormattableString.Invariant($"[SupportReadback] utcMs={System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} version={_version} priorMask={_previousMask} intent={intent} source=MotionCerebellum provider={provider} authority={authority} epoch={epoch} responding={responding} hand={i} expected={expected.Weight:F3} observed={touch} changed={changed} point={point:F4} normal={normal:F3} palmX={local.x:F4} palmY={local.y:F4} palmZ={local.z:F4} slip={slip:F4} depth={depth:F4} loadKnown=False"));
            }
            _touching[i]=touch; _lastPalm[i]=palm;
        }
        _previousMask=(_touching[0]?1:0)|(_touching[1]?2:0);
        if (now >= _nextTrace) _nextTrace=now+.10f;
        _previousTime=now;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GameObject palmObject = _palm != null ? _palm.gameObject : null;
        GameObject edgeObject = _edge != null ? _edge.gameObject : null;
        if (palmObject != null)
        {
            if (Application.isPlaying) Object.Destroy(palmObject);
            else Object.DestroyImmediate(palmObject);
        }
        if (edgeObject != null)
        {
            if (Application.isPlaying) Object.Destroy(edgeObject);
            else Object.DestroyImmediate(edgeObject);
        }
    }
}
