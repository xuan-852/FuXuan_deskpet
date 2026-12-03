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
    private float _liveEnergy = 0.5f, _liveCuriosity = 0.5f, _stimulusPulse;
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
    public void SetLiveBias(float energy, float curiosity, float stimulusPulse)
    {
        _liveEnergy = Mathf.Clamp01(energy);
        _liveCuriosity = Mathf.Clamp01(curiosity);
        _stimulusPulse = Mathf.Clamp01(stimulusPulse);
    }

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
        // Non-periodic living rhythm: combines slow breathing with natural pause modulation (not a mechanical sine metronome).
        float breath = Mathf.Sin(_loopClock * 1.45f) * 0.68f + Mathf.Sin(_loopClock * 0.53f + 0.9f) * 0.32f;
        float pauseEnvelope = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(0.55f + 0.65f * Mathf.Sin(_loopClock * 0.42f)));
        float headW = StaggerWeight(0.00f, 0.55f);
        float torsoW = StaggerWeight(0.10f, 0.72f);
        float armW = StaggerWeight(0.20f, 0.85f);
        float wristW = StaggerWeight(0.32f, 1.00f);
        float quietHead = headW * (1 - _replyWeight);
        float quietTorso = torsoW * (1 - _replyWeight);
        float quietArm = armW * (1 - _replyWeight);
        if (Seated)
        {
            float exitU = Phase == PerchPhase.Exit ? Mathf.Clamp01(_age / TransitionSeconds) : 0f;
            float pushOff = Phase == PerchPhase.Exit ? Mathf.Sin(Mathf.Clamp01(exitU / 0.58f) * Mathf.PI) * _releaseWeight : 0f;
            if (Phase == PerchPhase.Exit)
                frame.LeftFootContact = frame.RightFootContact = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(exitU / 0.45f));

            Vector3 localDown = _hips != null ? _hips.parent.InverseTransformVector(Vector3.down) : Vector3.down;
            frame.HipsLocalPosition += localDown * (SeatDrop * torsoW);
            Quaternion turn = Quaternion.AngleAxis(24f * torsoW, Vector3.up);
            frame.AddWorldRotation(HumanBodyBones.Hips, Vector3.up, 24f * torsoW);
            right = turn * right;
            forward = turn * forward;
            Leg(frame, right, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 1, torsoW, pauseEnvelope);
            Leg(frame, right, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, -1, torsoW, pauseEnvelope);
            float torsoSway = (4f + breath * (1f + 0.35f * _liveEnergy) + 13f * pushOff) * torsoW;
            frame.AddWorldRotation(HumanBodyBones.Spine, right, torsoSway);
            float curiosityLook = Mathf.Sin(_loopClock * 0.62f + 0.4f) * (3.5f + 4.5f * _liveCuriosity + 4f * _stimulusPulse) * pauseEnvelope;
            frame.AddWorldRotation(HumanBodyBones.Head, Vector3.up, (-8f + 2f * breath + curiosityLook) * headW - 16f * _replyWeight * w);
            frame.AddWorldRotation(HumanBodyBones.Head, forward, (.7f * breath + 2.2f * _accent + 2.4f * _stimulusPulse * Mathf.Sin(_loopClock * 1.1f)) * headW);
            float lapShiftL = Mathf.Sin(_loopClock * 0.85f) * (0.008f + 0.008f * _liveEnergy) * pauseEnvelope * (1f - _replyWeight);
            float lapShiftR = Mathf.Sin(_loopClock * 0.72f + 1.4f) * (0.008f + 0.008f * _liveEnergy + 0.006f * _stimulusPulse) * pauseEnvelope * (1f - _replyWeight);
            SeatHand(frame, true, anatomicalLeft, forward, armW, wristW, lapShiftL, pushOff);
            SeatHand(frame, false, -anatomicalLeft, forward, armW, wristW, lapShiftR, pushOff);
            return;
        }

        Vector3 chest = Bone(frame, HumanBodyBones.Chest);
        if (Activity == CompanionActivity.QuietWatch)
        {
            frame.AddWorldRotation(HumanBodyBones.Chest, forward, -5f * quietTorso);
            frame.AddWorldRotation(HumanBodyBones.Neck, Vector3.up, -9f * quietHead);
            frame.AddWorldRotation(HumanBodyBones.Head, forward, (-9f + breath) * quietHead);
            Vector3 chin = Bone(frame, HumanBodyBones.Head) + _height *
                (Vector3.down * .049f - anatomicalLeft * .054f + forward * .046f);
            Arm(frame, false, chin, -anatomicalLeft, forward, Vector3.up + anatomicalLeft * .2f, quietArm, wristW * (1 - _replyWeight));
            Vector3 belowElbow = Bone(frame, HumanBodyBones.RightLowerArm) + _height *
                (anatomicalLeft * .024f + Vector3.down * .035f + forward * .023f);
            Arm(frame, true, belowElbow, anatomicalLeft, forward, -anatomicalLeft + forward * .2f, quietArm * .88f, wristW * (1 - _replyWeight) * .88f);
        }
        else
        {
            frame.AddWorldRotation(HumanBodyBones.Chest, right, (2f + breath) * quietTorso);
            frame.AddWorldRotation(HumanBodyBones.Head, right, (7f + breath * 2 + _accent * 2) * quietHead);
            Vector3 hands = chest + _height * (Vector3.down * .105f + forward * .151f);
            Arm(frame, true, hands + _height * (anatomicalLeft * .054f + Vector3.down * .012f), anatomicalLeft,
                forward, -anatomicalLeft + forward * .45f, quietArm, wristW * (1 - _replyWeight));
            Arm(frame, false, hands - _height * anatomicalLeft * (.045f + .012f * breath), -anatomicalLeft,
                forward, anatomicalLeft + forward * .4f, quietArm, wristW * (1 - _replyWeight));
        }
    }

    private float StaggerWeight(float startNorm, float endNorm)
    {
        if (Phase == PerchPhase.Loop) return 1f;
        if (Phase == PerchPhase.Exit) return _releaseWeight * (1f - Ease(_age));
        if (Phase != PerchPhase.Enter) return 0f;
        float u = Mathf.Clamp01((_age / TransitionSeconds - startNorm) / Mathf.Max(0.05f, endNorm - startNorm));
        // Gentle 4% overshoot settle on distal segments for organic lead-follow feel
        float s = Mathf.SmoothStep(0f, 1f, u);
        return s + 0.04f * Mathf.Sin(u * Mathf.PI) * (1f - u);
    }

    private void Leg(PoseFrame frame, Vector3 axis, HumanBodyBones thigh, HumanBodyBones shin, HumanBodyBones foot,
        int side, float w, float pauseEnvelope)
    {
        float swing = Mathf.Sin(_loopClock * 2.15f + side * 1.2f) * (0.25f + 0.75f * pauseEnvelope);
        frame.AddWorldRotation(thigh, axis, (-83f + swing * 2.5f) * w);
        frame.AddWorldRotation(shin, axis, (89f + swing * 8f) * w);
        frame.AddWorldRotation(foot, axis, (10f - swing * 3f) * w);
    }

    private void SeatHand(PoseFrame frame, bool left, Vector3 side, Vector3 forward, float armWeight, float wristWeight,
        float lapShift, float pushOff)
    {
        HumanBodyBones thigh = left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
        HumanBodyBones knee = left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
        Vector3 target = Vector3.Lerp(Bone(frame, thigh), Bone(frame, knee), .46f) + _height *
            (Vector3.up * (.018f - .014f * pushOff) + side * .036f + forward * lapShift);
        Vector3 fingerDir = forward + Vector3.down * (.18f + .12f * pushOff) - side * (.08f - lapShift * 3f);
        Arm(frame, left, target, side, forward, fingerDir, armWeight * .94f, wristWeight * .88f);
    }

    private static void Arm(PoseFrame frame, bool left, Vector3 target, Vector3 side, Vector3 forward,
        Vector3 fingersToward, float weight, float wristWeight)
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
        frame.AddWorldRotation(hand, axis, Mathf.Min(turn, 80f) * wristWeight);
    }

    private static Vector3 Bone(PoseFrame frame, HumanBodyBones joint) => frame.WorldMatrix(joint).GetColumn(3);
    private static float Ease(float age) => Mathf.SmoothStep(0, 1, Mathf.Clamp01(age / TransitionSeconds));
}
