using FuXuanPet.Core.Autonomy;
using UnityEngine;

public enum PerchPhase { Inactive, Enter, Loop, Exit, Handoff }

// Samples a resting posture for the motion executor.
public sealed class PerchPoseSource : IPoseSource
{
    private const float TransitionSeconds = 1f;
    private readonly PoseFrame _standing = new PoseFrame();
    private readonly Transform _root;
    private readonly Transform _hips;
    private readonly Vector3 _localForward;
    private float _age, _loopClock, _releaseWeight, _replyWeight, _accent;
    private float _height, _hipHeight;
    private bool _responding;

    public PerchPoseSource(Transform root, Animator rig, Vector3 localForward)
    {
        _root = root;
        _hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        _localForward = localForward;
        _standing.Bind(root, rig);
    }

    public CompanionActivity Activity { get; private set; }
    public PerchPhase Phase { get; private set; }
    public bool Active => Phase != PerchPhase.Inactive;
    public bool Seated => Active && Activity == CompanionActivity.PerchRest;
    internal PoseFrame StandingPose => _standing;
    public float ResponseWeight => _replyWeight;
    public float Weight => Phase == PerchPhase.Enter ? Ease(_age) : Phase == PerchPhase.Loop ? 1 :
        Phase == PerchPhase.Exit ? _releaseWeight * (1 - Ease(_age)) : 0;

    // Place the seated hip above the rail. The physics root stays on the same stage floor.
    public float SeatProjectionMeters => Seated ? Mathf.Max(0, _hipHeight - SeatDrop - .085f) * Weight : 0;
    private float SeatDrop => _height * .18f;

    public bool Start(CompanionActivity activity)
    {
        if (Active || activity < CompanionActivity.PerchRest || activity > CompanionActivity.QuietWatch) return false;
        _standing.CaptureVisiblePose();
        _height = Mathf.Max(.7f, (Bone(_standing, HumanBodyBones.Head) - _root.position).y);
        _hipHeight = (Bone(_standing, HumanBodyBones.Hips) - _root.position).y;
        Activity = activity;
        Phase = PerchPhase.Enter;
        _age = _loopClock = _replyWeight = _accent = 0;
        _responding = false;
        return true;
    }

    public void Advance(float dt)
    {
        if (!Active) return;
        _age += dt;
        _loopClock += dt;
        _replyWeight = Mathf.MoveTowards(_replyWeight, _responding ? 1 : 0, dt * (_responding ? 4.8f : 1.8f));
        _accent = Mathf.MoveTowards(_accent, 0f, dt * .8f);
        if (_age < TransitionSeconds) return;
        if (Phase == PerchPhase.Enter) Phase = PerchPhase.Loop;
        if (Phase == PerchPhase.Exit) Phase = PerchPhase.Handoff;
    }

    public void Respond(bool active) => _responding = active;
    public void Accent() => _accent = 1;

    public void Exit()
    {
        if (Phase != PerchPhase.Enter && Phase != PerchPhase.Loop) return;
        _releaseWeight = Weight;
        Phase = PerchPhase.Exit;
        _age = 0;
    }

    public void Release()
    {
        Phase = PerchPhase.Inactive;
        _responding = false;
        _replyWeight = 0;
    }

    public void WriteStandingPose(PoseFrame frame) => frame.CopyFrom(_standing);

    public void WritePose(PoseFrame frame)
    {
        if (!Active) return;
        WriteStandingPose(frame);
        float w = Weight;
        frame.LeftFootContact = frame.RightFootContact = Seated ? 1f - w : 1f;
        if (w <= 0) return;

        Vector3 forward = Vector3.ProjectOnPlane(_root.TransformDirection(_localForward), Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        Vector3 anatomicalLeft = (Bone(frame, HumanBodyBones.LeftUpperArm) - Bone(frame, HumanBodyBones.RightUpperArm)).normalized;
        float breath = Mathf.Sin(_loopClock * 1.7f);
        float quiet = w * (1 - _replyWeight);
        if (Seated)
        {
            Vector3 localDown = _hips != null ? _hips.parent.InverseTransformVector(Vector3.down) : Vector3.down;
            frame.HipsLocalPosition += localDown * (SeatDrop * w);
            Quaternion turn = Quaternion.AngleAxis(24f * w, Vector3.up);
            frame.AddWorldRotation(HumanBodyBones.Hips, Vector3.up, 24f * w);
            right = turn * right;
            forward = turn * forward;
            Leg(frame, right, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 1, w);
            Leg(frame, right, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, -1, w);
            frame.AddWorldRotation(HumanBodyBones.Spine, right, (4 + breath) * w);
            frame.AddWorldRotation(HumanBodyBones.Head, Vector3.up, (-8 + 2 * breath) * w - 16 * _replyWeight * w);
            frame.AddWorldRotation(HumanBodyBones.Head, forward, (.7f * breath + 2.2f * _accent) * w);
            SeatHand(frame, true, anatomicalLeft, forward, w);
            SeatHand(frame, false, -anatomicalLeft, forward, w);
            return;
        }

        Vector3 chest = Bone(frame, HumanBodyBones.Chest);
        if (Activity == CompanionActivity.QuietWatch)
        {
            frame.AddWorldRotation(HumanBodyBones.Chest, forward, -5f * quiet);
            frame.AddWorldRotation(HumanBodyBones.Neck, Vector3.up, -9f * quiet);
            frame.AddWorldRotation(HumanBodyBones.Head, forward, (-9f + breath) * quiet);
            Vector3 chin = Bone(frame, HumanBodyBones.Head) + _height *
                (Vector3.down * .049f - anatomicalLeft * .054f + forward * .046f);
            Arm(frame, false, chin, -anatomicalLeft, forward, Vector3.up + anatomicalLeft * .2f, quiet);
            Vector3 belowElbow = Bone(frame, HumanBodyBones.RightLowerArm) + _height *
                (anatomicalLeft * .024f + Vector3.down * .035f + forward * .023f);
            Arm(frame, true, belowElbow, anatomicalLeft, forward, -anatomicalLeft + forward * .2f, quiet * .88f);
        }
        else
        {
            frame.AddWorldRotation(HumanBodyBones.Chest, right, (2f + breath) * quiet);
            frame.AddWorldRotation(HumanBodyBones.Head, right, (7f + breath * 2 + _accent * 2) * quiet);
            Vector3 hands = chest + _height * (Vector3.down * .105f + forward * .151f);
            Arm(frame, true, hands + _height * (anatomicalLeft * .054f + Vector3.down * .012f), anatomicalLeft,
                forward, -anatomicalLeft + forward * .45f, quiet);
            Arm(frame, false, hands - _height * anatomicalLeft * (.045f + .012f * breath), -anatomicalLeft,
                forward, anatomicalLeft + forward * .4f, quiet);
        }
    }

    private void Leg(PoseFrame frame, Vector3 axis, HumanBodyBones thigh, HumanBodyBones shin, HumanBodyBones foot,
        int side, float w)
    {
        float swing = Mathf.Sin(_loopClock * 2.45f + side * 1.2f);
        frame.AddWorldRotation(thigh, axis, (-83f + swing * 2.5f) * w);
        frame.AddWorldRotation(shin, axis, (89f + swing * 8f) * w);
        frame.AddWorldRotation(foot, axis, (10f - swing * 3f) * w);
    }

    private void SeatHand(PoseFrame frame, bool left, Vector3 side, Vector3 forward, float weight)
    {
        HumanBodyBones thigh = left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
        HumanBodyBones knee = left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
        Vector3 target = Vector3.Lerp(Bone(frame, thigh), Bone(frame, knee), .44f) + _height *
            (Vector3.up * .054f + side * .067f);
        Arm(frame, left, target, side, forward, forward + Vector3.down * .12f, weight * .8f);
    }

    private static void Arm(PoseFrame frame, bool left, Vector3 target, Vector3 side, Vector3 forward,
        Vector3 fingersToward, float weight)
    {
        var upper = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
        var lower = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
        var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        frame.SolveTwoBone(upper, lower, hand, target, side * .45f + Vector3.down + forward * .15f, weight);
        HumanBodyBones fingers = left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal;
        if (!frame.HasBone(fingers)) return;
        Vector3 wrist = Bone(frame, hand);
        Vector3 alongHand = Bone(frame, fingers) - wrist;
        if (alongHand.sqrMagnitude < 1e-8f) return;
        Quaternion align = Quaternion.FromToRotation(alongHand, fingersToward);
        align.ToAngleAxis(out float turn, out Vector3 axis);
        frame.AddWorldRotation(hand, axis, Mathf.Min(turn, 80f) * weight);
    }

    private static Vector3 Bone(PoseFrame frame, HumanBodyBones joint) => frame.WorldMatrix(joint).GetColumn(3);
    private static float Ease(float age) => Mathf.SmoothStep(0, 1, Mathf.Clamp01(age / TransitionSeconds));
}
