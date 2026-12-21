#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;
using Sample = M9Sample;

// Calibration and pose map from 9815041f G5MotionPose, with world translation restored.
public sealed class M9Sample {
    public int i;
    public bool calibration, stale;
    public float[][] pos, quat;
    public float[] force;
    public float x,z,yaw,speed;
}

/// <summary>
/// Fitted retarget from the continuous G5.3 host experiment.
/// Calibrate to this instance's rest rotations and limb lengths. Never write transforms.
/// Restore the planar world displacement exactly once at the fitted leg scale.
/// </summary>
public sealed class M9Retarget
{
    // Parent before child. The wrist/hand slots in LiveMap are aliases.
    private static readonly H[] Map = {
        H.Hips, H.LeftUpperLeg, H.LeftLowerLeg, H.LeftFoot, H.LeftToes,
        H.RightUpperLeg, H.RightLowerLeg, H.RightFoot, H.RightToes,
        H.Spine, H.LastBone, H.Chest, H.Neck, H.Head,
        H.LeftShoulder, H.LeftUpperArm, H.LeftLowerArm, H.LeftHand, H.LastBone,
        H.RightShoulder, H.RightUpperArm, H.RightLowerArm, H.RightHand, H.LastBone
    };
    private readonly PoseFrame _rest = new PoseFrame();
    private readonly PoseFrame _start = new PoseFrame();
    private readonly Quaternion[] _offset = new Quaternion[24];
    private readonly Transform _root;
    private readonly Quaternion _facing;
    private readonly Vector3 _anchor;
    private Vector3 _lever;
    private float _baseY, _shift;
    private bool _ready;
    public float Scale { get; private set; }
    public int Presented { get; private set; }

    public M9Retarget(BodyPoseCommit body, Vector3 anchor, float frontYaw)
    {
        _root = body.transform;
        _facing = Quaternion.Euler(0f, frontYaw, 0f);
        _anchor = anchor;
        _rest.Bind(_root, body.Rig);
        _start.Bind(_root, body.Rig);
        _rest.SetRootPose(Vector3.zero, Quaternion.identity);
    }

    public static Vector3 Point(float[] p) => new Vector3(-p[1], p[2], p[0]);
    public static Quaternion Orientation(float[] q) => new Quaternion(q[2], -q[3], -q[1], q[0]).normalized;
    private static Vector3 P(Sample s, int i) => Point(s.pos[i]);
    private Vector3 B(int i) => _rest.WorldMatrix(Map[i]).GetColumn(3);
    private static Vector3 Center(Sample s) => (P(s, 1) + P(s, 5)) * .5f;
    private readonly Quaternion[] _align = new Quaternion[24];

    private void Align(Sample s, int i, bool horizontal = false)
    {
        if (!_rest.HasBone(Map[i]) || !_rest.HasBone(Map[i + 1])) return;
        Vector3 oldAxis = B(i + 1) - B(i);
        Vector3 newAxis = P(s, i + 1) - P(s, i);
        if (horizontal) oldAxis.y = newAxis.y = 0;
        if (oldAxis.sqrMagnitude > 1e-8f && newAxis.sqrMagnitude > 1e-8f)
            _align[i] = Quaternion.FromToRotation(oldAxis, newAxis);
    }

    public bool Calibrate(Sample reference)
    {
        if (_ready || reference == null || !reference.calibration) return false;
        for (int i = 0; i < Map.Length; i++)
        {
            _align[i] = Quaternion.identity;
            if (Map[i] != H.LastBone && !_rest.HasBone(Map[i]) &&
                (i == 0 || i == 1 || i == 2 || i == 3 || i == 5 || i == 6 || i == 7 ||
                 i == 13 || i == 15 || i == 16 || i == 17 || i == 20 || i == 21 || i == 22)) return false;
        }
        float src = 0, dst = 0;
        _shift = 0;
        for (int side = 0; side < 2; side++)
        {
            int hip = 1 + 4 * side, knee = hip + 1, ankle = hip + 2, arm = 15 + 5 * side;
            Align(reference, hip);
            Align(reference, knee);
            Align(reference, ankle, true);
            _align[ankle + 1] = _align[ankle];
            Align(reference, arm);
            Align(reference, arm + 1);
            _align[arm + 2] = _align[arm + 1];
            Vector3 thigh = B(knee) - B(hip), calf = B(ankle) - B(knee);
            src += Vector3.Distance(P(reference, hip), P(reference, knee)) +
                   Vector3.Distance(P(reference, knee), P(reference, ankle));
            dst += thigh.magnitude + calf.magnitude;
            _shift += (B(ankle) - (B(hip) + _align[hip] * thigh + _align[knee] * calf)).y * .5f;
        }
        Scale = dst / src;
        if (!(Scale >= .3f && Scale <= 1.6f && Mathf.Abs(_shift) < .2f)) return false;
        _lever = (B(1) + B(5)) * .5f - B(0);
        _baseY = Center(reference).y;
        for (int i = 0; i < Map.Length; i++)
            if (Map[i] != H.LastBone && _rest.HasBone(Map[i]))
                _offset[i] = Quaternion.Inverse(Orientation(reference.quat[i])) * _align[i] * _rest.WorldRotation(Map[i]);
        _ready = true;
        return true;
    }

    public void Begin() => _start.CaptureVisiblePose();

    public bool Write(PoseFrame frame, Sample sample, float weight) =>
        Write(frame, sample, weight, _root.rotation);

    // Fixed-step adapters have the upcoming heading before the host commits its
    // visible transform. Use that heading throughout the same uncommitted pose.
    internal bool Write(PoseFrame frame, Sample sample, float weight, Quaternion heading)
    {
        if (!_ready || sample == null || sample.stale || sample.calibration || weight <= 0) return false;
        Quaternion hips = Orientation(sample.quat[0]) * _offset[0] * Quaternion.Inverse(_rest.WorldRotation(H.Hips));
        Vector3 center = Center(sample);
        Vector3 travel = new Vector3(0, center.y - _baseY, 0) * Scale + _lever - hips * _lever + Vector3.up * _shift;
        if (travel.sqrMagnitude > .45f * .45f) return false;
        // Start from the currently visible body. Root yaw is already applied by the host.
        frame.SetRootPose(_anchor + new Vector3(-sample.x,0,-sample.z) * Scale + (_facing * travel) * weight, heading);
        for (int i = 0; i < Map.Length; i++)
        {
            H h = Map[i];
            if (h == H.LastBone || !frame.HasBone(h)) continue;
            Quaternion target = _facing * Orientation(sample.quat[i]) * _offset[i];
            frame.SetRotation(h, frame.GetRotation(h) * Quaternion.Inverse(frame.WorldRotation(h)) * target);
        }
        if (weight < 1) frame.BlendLocalPoseFrom(_start, 1 - weight);
        frame.LeftFootContact = sample.force[0] > 1f ? 1f : 0f;
        frame.RightFootContact = sample.force[1] > 1f ? 1f : 0f;
        Presented++;
        return true;
    }
}
#endif
