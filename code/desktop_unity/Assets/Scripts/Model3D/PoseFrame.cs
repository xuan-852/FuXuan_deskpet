using System.Collections.Generic;
using UnityEngine;

/// <summary>One humanoid body pose and its stage-motion request for a rendered frame.</summary>
public sealed class PoseFrame
{
    // Per-presentation context. Never copied with the base/rest pose.
    internal int PoiseTick37 = -1;
    internal bool PoiseFree37, PoiseRest37, PoiseHandsFree37;
    internal bool PoiseGlance45, PoiseRelease45;
    internal float PoiseWeight37;
#if UNITY_EDITOR || FX_DAILY
    // Current measured arm request, consumed by the optional poise layer.
    internal int MotionTick51 = -1;
    internal long MotionEpoch51;
    internal bool Transfer51;
    internal int ChinSide48;
    internal bool Pensive48;
    internal int StudioTick38 = -1;
    internal bool StudioHold38, StudioEdit38;
    internal float StudioTurn38;
    internal R39Request Brush39;
    internal R40Intent Cast40;
    internal R41Intent Study41;
    internal int Touched41 = -1;
    internal int BrushSolved39 = -1;
    internal Vector3 BrushCoarse39;
    internal bool BrushFine39;

    // Proposal storage is never shared with a subsequent frame or the committed skeleton.
    internal void CopyPresentation51(PoseFrame src)
    {
        CopyFrom(src);
        Transfer51 = src.Transfer51;
        PoiseTick37 = src.PoiseTick37; PoiseFree37 = src.PoiseFree37;
        PoiseRest37 = src.PoiseRest37; PoiseHandsFree37 = src.PoiseHandsFree37;
        PoiseGlance45 = src.PoiseGlance45; PoiseRelease45 = src.PoiseRelease45;
        PoiseWeight37 = src.PoiseWeight37;
        MotionTick51 = src.MotionTick51; MotionEpoch51 = src.MotionEpoch51;
        ChinSide48 = src.ChinSide48; Pensive48 = src.Pensive48;
        StudioTick38 = src.StudioTick38; StudioHold38 = src.StudioHold38;
        StudioEdit38 = src.StudioEdit38; StudioTurn38 = src.StudioTurn38;
        Brush39 = src.Brush39; Cast40 = src.Cast40; Study41 = src.Study41;
        Touched41 = src.Touched41; BrushSolved39 = src.BrushSolved39;
        BrushCoarse39 = src.BrushCoarse39; BrushFine39 = src.BrushFine39;
    }
#endif

    public const int BoneCount = (int)HumanBodyBones.LastBone;

    public readonly struct HandSupport
    {
        public readonly Vector3 WristTarget;
        public readonly Vector3 SurfacePoint;
        public readonly Vector3 SurfaceNormal;
        public readonly float Weight;

        public HandSupport(Vector3 wristTarget, Vector3 surfacePoint, Vector3 surfaceNormal, float weight)
        {
            WristTarget = wristTarget;
            SurfacePoint = surfacePoint;
            SurfaceNormal = surfaceNormal.normalized;
            Weight = Mathf.Clamp01(weight);
        }
    }

    private readonly Transform[] _bones = new Transform[BoneCount];
    private readonly Quaternion[] _rotations = new Quaternion[BoneCount];
    private readonly Quaternion[] _restRotations = new Quaternion[BoneCount];
    private readonly Vector3[] _positions = new Vector3[BoneCount];
    private readonly Vector3[] _restPositions = new Vector3[BoneCount];
    private Transform _root;
    private PoseFrame _baseFrame;
    private int _hips = (int)HumanBodyBones.Hips;

    public Vector3 HipsLocalPosition { get; set; }
    public Vector3 RootDelta { get; set; }
    public float YawDelta { get; set; }
    public bool HasRootPose { get; private set; }
    public Vector3 RootWorldPosition { get; private set; }
    public Quaternion RootWorldRotation { get; private set; }
    public float LeftFootContact { get; set; }
    public float RightFootContact { get; set; }
    public HandSupport LeftHandSupport { get; private set; }
    public HandSupport RightHandSupport { get; private set; }

    public void SetHandSupport(bool left, HandSupport support)
    {
        if (left) LeftHandSupport = support;
        else RightHandSupport = support;
    }

    public bool HasBone(HumanBodyBones bone) => IsBodyBone(bone) && _bones[(int)bone] != null;

    public Quaternion GetRotation(HumanBodyBones bone) => _rotations[(int)bone];

    public void SetRotation(HumanBodyBones bone, Quaternion rotation)
    {
        int index = (int)bone;
        if (IsBodyBone(bone) && _bones[index] != null) _rotations[index] = rotation;
    }

    public void SetRotation(Transform bone, Quaternion rotation)
    {
        if (TryGetHumanBodyBone(bone, out HumanBodyBones id)) SetRotation(id, rotation);
    }

    public void AddWorldRotation(HumanBodyBones bone, Vector3 worldAxis, float degrees)
    {
        if (Mathf.Abs(degrees) < 0.005f || !TryGetBone(bone, out Transform transform)) return;
        Quaternion parentRotation = ParentWorldMatrix(transform).rotation;
        Quaternion current = GetRotation(bone);
        Quaternion baseline = _baseFrame != null ? _baseFrame.GetRotation(bone) : Quaternion.identity;
        Quaternion delta = current * Quaternion.Inverse(baseline);
        Quaternion worldRotation = parentRotation * delta * baseline;
        Quaternion nextWorld = Quaternion.AngleAxis(degrees, worldAxis) * worldRotation;
        SetRotation(bone, Quaternion.Inverse(parentRotation) * nextWorld);
    }

    public void AddWorldRotation(Transform bone, Vector3 worldAxis, float degrees)
    {
        if (TryGetHumanBodyBone(bone, out HumanBodyBones id)) AddWorldRotation(id, worldAxis, degrees);
    }

    public Matrix4x4 WorldMatrix(HumanBodyBones bone)
    {
        return TryGetBone(bone, out Transform transform) ? BoneWorldMatrix(transform) : Matrix4x4.identity;
    }

    public Quaternion WorldRotation(HumanBodyBones bone) => WorldMatrix(bone).rotation;

    public Quaternion GetRotation(Transform bone) =>
        TryGetHumanBodyBone(bone, out HumanBodyBones id) ? GetRotation(id) : Quaternion.identity;

    public void SetRootPose(Vector3 worldPosition, Quaternion worldRotation)
    {
        HasRootPose = true;
        RootWorldPosition = worldPosition;
        RootWorldRotation = worldRotation;
        RootDelta = worldPosition - _root.position;
        YawDelta = Mathf.DeltaAngle(_root.eulerAngles.y, worldRotation.eulerAngles.y);
    }

    internal bool TryGetHumanBodyBone(Transform transform, out HumanBodyBones bone)
    {
        int index = System.Array.IndexOf(_bones, transform);
        if (index >= 0 && IsBodyBone((HumanBodyBones)index))
        {
            bone = (HumanBodyBones)index;
            return true;
        }
        bone = HumanBodyBones.LastBone;
        return false;
    }

    internal void SetLocalPose(Transform transform, Vector3 worldPosition, Quaternion worldRotation)
    {
        if (!TryGetHumanBodyBone(transform, out HumanBodyBones bone)) return;
        Quaternion parentRotation = ParentWorldMatrix(transform).rotation;
        SetRotation(bone, Quaternion.Inverse(parentRotation) * worldRotation);
        if (bone == HumanBodyBones.Hips)
            HipsLocalPosition = _root.InverseTransformPoint(worldPosition);
    }

    public void SetWorldPose(Transform transform, Vector3 worldPosition, Quaternion worldRotation)
    {
        if (transform == _root)
        {
            SetRootPose(worldPosition, worldRotation);
            return;
        }
        if (!TryGetHumanBodyBone(transform, out HumanBodyBones bone)) return;
        Matrix4x4 parent = ParentWorldMatrix(transform);
        int index = (int)bone;
        _positions[index] = parent.inverse.MultiplyPoint3x4(worldPosition);
        SetRotation(bone, Quaternion.Inverse(parent.rotation) * worldRotation);
        if (bone == HumanBodyBones.Hips) HipsLocalPosition = _positions[index];
    }

    internal float SolveLeg(int side, Vector3 target, Vector3 forward, float weight = 1f,
        Quaternion? plantedRotation = null)
    {
        HumanBodyBones thigh = side == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
        HumanBodyBones shin = side == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
        HumanBodyBones foot = side == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot;
        return SolveTwoBone(thigh, shin, foot, target, forward, weight, plantedRotation);
    }

    public float SolveTwoBone(HumanBodyBones thigh, HumanBodyBones shin, HumanBodyBones foot,
        Vector3 target, Vector3 forward, float weight, Quaternion? plantedRotation = null)
        => SolveTwoBoneCore(thigh, shin, foot, target, forward, weight, plantedRotation, false);

    // For planted feet a sub-degree correction can be larger than the ankle
    // error allowance. Preserve that rotation near parallel, where FromToRotation
    // may round it to identity. All other callers retain the old solve.
    static Quaternion AimSegment(Vector3 from, Vector3 to, bool precise)
    {
        if (precise && Vector3.Dot(from, to) > 0f)
        {
            Vector3 a = from.normalized, b = to.normalized;
            Vector3 axis = Vector3.Cross(a, b);
            return new Quaternion(axis.x, axis.y, axis.z, 1f + Vector3.Dot(a, b)).normalized;
        }
        return Quaternion.FromToRotation(from, to);
    }

    internal float SolveTwoBoneCore(HumanBodyBones thigh, HumanBodyBones shin, HumanBodyBones foot,
        Vector3 target, Vector3 forward, float weight, Quaternion? plantedRotation, bool precise)
    {
        if (!TryGetBone(thigh, out Transform upper) || !TryGetBone(shin, out Transform lower) ||
            !TryGetBone(foot, out Transform ankle)) return 0f;

        Matrix4x4 upperBefore = WorldMatrix(thigh);
        Vector3 hipPosition = upperBefore.GetColumn(3);
        Vector3 kneePosition = WorldMatrix(shin).GetColumn(3);
        Matrix4x4 ankleBefore = WorldMatrix(foot);
        Vector3 anklePosition = ankleBefore.GetColumn(3);
        Quaternion ankleRotation = ankleBefore.rotation;
        Vector3 requested = Vector3.Lerp(anklePosition, target, Mathf.Clamp01(weight));
        Vector3 line = requested - hipPosition;
        Vector3 fromKnee = kneePosition - hipPosition;
        Vector3 fromAnkle = anklePosition - kneePosition;
        float thighLength = fromKnee.magnitude;
        float shinLength = fromAnkle.magnitude;
        float distance = line.magnitude;
        if (line.sqrMagnitude < 1e-8f || thighLength < 0.001f || shinLength < 0.001f)
            return Vector3.Distance(anklePosition, target);

        Vector3 axis = line / distance;
        Vector3 pole = Vector3.ProjectOnPlane(forward, axis);
        if (pole.sqrMagnitude < 1e-8f) pole = Vector3.ProjectOnPlane(Vector3.up, axis);
        distance = Mathf.Clamp(distance, Mathf.Abs(thighLength - shinLength) + 0.0001f,
            thighLength + shinLength - 0.0001f);
        float along = (thighLength * thighLength + distance * distance - shinLength * shinLength) /
            (2f * distance);
        float away = Mathf.Sqrt(Mathf.Max(0f, thighLength * thighLength - along * along));
        Vector3 solvedKnee = hipPosition + axis * along + pole.normalized * away;
        Vector3 solvedAnkle = hipPosition + axis * distance;

        Quaternion upperRotation = upperBefore.rotation;
        SetWorldRotation(upper, AimSegment(kneePosition - hipPosition,
            solvedKnee - hipPosition, precise) * upperRotation);

        // Rotating the upper bone changes both descendant matrices.
        Matrix4x4 lowerAfterUpper = WorldMatrix(shin);
        kneePosition = lowerAfterUpper.GetColumn(3);
        anklePosition = WorldMatrix(foot).GetColumn(3);
        Quaternion lowerRotation = lowerAfterUpper.rotation;
        SetWorldRotation(lower, AimSegment(anklePosition - kneePosition,
            solvedAnkle - solvedKnee, precise) * lowerRotation);
        SetWorldRotation(ankle, plantedRotation ?? ankleRotation);
        return Vector3.Distance(solvedAnkle, requested);
    }

    internal void Bind(Transform root, Animator animator)
    {
        _root = root;
        for (int i = 0; i < BoneCount; i++)
        {
            HumanBodyBones id = (HumanBodyBones)i;
            Transform bone = animator.GetBoneTransform(id);
            _bones[i] = bone;
            if (bone != null)
            {
                _restPositions[i] = bone.localPosition;
                _restRotations[i] = bone.localRotation;
                _positions[i] = bone.localPosition;
            }
        }
        if (_bones[_hips] != null) HipsLocalPosition = _bones[_hips].localPosition;
        CaptureRestPose();
    }

    internal void SetBaseFrame(PoseFrame frame) => _baseFrame = frame;

    public void AdditiveRotation(HumanBodyBones bone, Quaternion delta)
    {
        SetRotation(bone, delta * GetRotation(bone));
    }

    internal void CaptureRestPose()
    {
        for (int i = 0; i < BoneCount; i++)
        {
            if (_bones[i] == null) continue;
            _rotations[i] = _restRotations[i];
            _positions[i] = _restPositions[i];
        }
        if (_bones[_hips] != null) HipsLocalPosition = _positions[_hips] = _restPositions[_hips];
        RootDelta = Vector3.zero;
        YawDelta = 0f;
        HasRootPose = false;
        LeftFootContact = RightFootContact = 0f;
        LeftHandSupport = RightHandSupport = default;
    }

    internal void CaptureVisiblePose()
    {
        for (int i = 0; i < BoneCount; i++)
            if (_bones[i] != null)
            {
                _rotations[i] = _bones[i].localRotation;
                _positions[i] = _bones[i].localPosition;
            }
        if (_bones[_hips] != null) HipsLocalPosition = _positions[_hips] = _bones[_hips].localPosition;
        RootDelta = Vector3.zero;
        YawDelta = 0f;
        HasRootPose = false;
        LeftHandSupport = RightHandSupport = default;
    }

    internal void CopyFrom(PoseFrame source)
    {
        if (source == null) return;
        for (int i = 0; i < BoneCount; i++)
            if (_bones[i] != null && source._bones[i] != null)
            {
                _rotations[i] = source._rotations[i];
                _positions[i] = source._positions[i];
            }
        HipsLocalPosition = source.HipsLocalPosition;
        RootDelta = source.RootDelta;
        YawDelta = source.YawDelta;
        HasRootPose = source.HasRootPose;
        RootWorldPosition = source.RootWorldPosition;
        RootWorldRotation = source.RootWorldRotation;
        LeftFootContact = source.LeftFootContact;
        RightFootContact = source.RightFootContact;
        LeftHandSupport = source.LeftHandSupport;
        RightHandSupport = source.RightHandSupport;
    }

    internal void BlendLocalPoseFrom(PoseFrame source, float weight)
    {
        if (weight <= 0) return;
        for (int i = 0; i < BoneCount; i++)
        {
            if (_bones[i] == null || source._bones[i] == null) continue;
            _rotations[i] = Quaternion.Slerp(_rotations[i], source._rotations[i], weight);
            _positions[i] = Vector3.Lerp(_positions[i], source._positions[i], weight);
        }
        HipsLocalPosition = Vector3.Lerp(HipsLocalPosition, source.HipsLocalPosition, weight);
    }

    internal void Commit()
    {
        for (int i = 0; i < BoneCount; i++)
        {
            Transform bone = _bones[i];
            if (bone == null) continue;
            Vector3 position = i == _hips ? HipsLocalPosition : _positions[i];
            bone.SetLocalPositionAndRotation(position, _rotations[i]);
        }
    }

    private bool TryGetBone(HumanBodyBones bone, out Transform transform)
    {
        int index = (int)bone;
        if (index < 0 || index >= BoneCount)
        {
            transform = null;
            return false;
        }
        transform = _bones[index];
        return transform != null;
    }

    private void SetWorldRotation(Transform bone, Quaternion worldRotation)
    {
        Quaternion parentRotation = ParentWorldMatrix(bone).rotation;
        if (TryGetHumanBodyBone(bone, out HumanBodyBones id))
            SetRotation(id, Quaternion.Inverse(parentRotation) * worldRotation);
    }

    private Matrix4x4 BoneWorldMatrix(Transform bone)
    {
        if (bone == _root) return RootMatrix;
        if (!bone.IsChildOf(_root)) return bone.localToWorldMatrix;
        bool isHumanoid = TryGetHumanBodyBone(bone, out HumanBodyBones id);
        int index = (int)id;
        Vector3 position = isHumanoid
            ? (index == _hips ? HipsLocalPosition : _positions[index])
            : bone.localPosition;
        Quaternion rotation = isHumanoid ? _rotations[index] : bone.localRotation;
        Matrix4x4 local = Matrix4x4.TRS(position, rotation, bone.localScale);
        Transform parentTransform = bone.parent;
        Matrix4x4 parent = parentTransform == _root || parentTransform.IsChildOf(_root)
            ? BoneWorldMatrix(parentTransform) : parentTransform.localToWorldMatrix;
        return parent * local;
    }

    private Matrix4x4 ParentWorldMatrix(Transform bone)
    {
        Transform parent = bone.parent;
        return parent == _root || parent.IsChildOf(_root)
            ? BoneWorldMatrix(parent) : parent.localToWorldMatrix;
    }

    private Matrix4x4 RootMatrix => HasRootPose
        ? Matrix4x4.TRS(RootWorldPosition, RootWorldRotation, _root.lossyScale)
        : _root.localToWorldMatrix;

    private static bool IsBodyBone(HumanBodyBones bone) => bone != HumanBodyBones.LastBone &&
        bone != HumanBodyBones.Jaw;
}
