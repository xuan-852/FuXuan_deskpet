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
    private readonly IdlePostureVariation _variation;
    private readonly HandReachPrior _handReach;
    private readonly System.Random _handStyleRandom;
    private Vector2 _handStyle;
    private float _age, _loopClock, _releaseWeight, _replyWeight, _accent;
    private float _height, _hipHeight;
    private float _leftYawSign;
    private float _liveEnergy = 0.5f, _liveCuriosity = 0.5f, _stimulusPulse;
    private bool _responding, _activityOwnsAttention;

    public PerchPoseSource(Transform root, Animator rig, Vector3 localForward, int? variationSeed = null)
    {
        _root = root;
        _hips = rig.GetBoneTransform(HumanBodyBones.Hips);
        _localForward = localForward;
        _variation = new IdlePostureVariation(variationSeed);
        _handReach = HandReachPrior.LoadDefault();
        _handStyleRandom = variationSeed.HasValue
            ? new System.Random(variationSeed.Value ^ 0x2ae175d) : new System.Random();
        _standing.Bind(root, rig);
    }

    public CompanionActivity Activity { get; private set; }
    public PerchPhase Phase { get; private set; }
    public bool Active => Phase != PerchPhase.Inactive;
    public bool Seated => Active && Activity == CompanionActivity.PerchRest;
    internal PoseFrame StandingPose => _standing;
    public float ResponseWeight => _replyWeight;
    internal Vector2 IdleEyeOffset => Phase == PerchPhase.Loop
        ? new Vector2(_variation.Side * _leftYawSign * 8f, _variation.Gesture == IdleGesture.InspectHand ? 6f : 1f) * _variation.Eyes
        : Vector2.zero;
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
        Vector3 left = Bone(_standing, HumanBodyBones.LeftUpperArm) - Bone(_standing, HumanBodyBones.RightUpperArm);
        _leftYawSign = Mathf.Sign(Vector3.SignedAngle(_root.TransformDirection(_localForward), left, Vector3.up));
        Activity = activity;
        Phase = PerchPhase.Enter;
        _age = _loopClock = _replyWeight = _accent = 0;
        _responding = false;
        _variation.Begin();
        return true;
    }

    public void Advance(float dt)
    {
        if (!Active) return;
        _age += dt;
        _loopClock += dt;
        _replyWeight = Mathf.MoveTowards(_replyWeight, _responding ? 1 : 0, dt * (_responding ? 4.8f : 1.8f));
        _accent = Mathf.MoveTowards(_accent, 0f, dt * .8f);
        if (Phase == PerchPhase.Loop)
        {
            var previous = _variation.Gesture;
            _variation.Advance(dt, Activity, !_responding && !_activityOwnsAttention, _liveEnergy, _liveCuriosity);
            if (_variation.Gesture == IdleGesture.InspectHand && previous != IdleGesture.InspectHand)
            {
                _handStyle = new Vector2(SampleHandStyle(), SampleHandStyle());
                if (_handReach != null && ChatManager.IsTestMode)
                    Debug.Log(System.FormattableString.Invariant($"[HandReach] pose={Activity} side={_variation.Side} style={_handStyle.x:F3},{_handStyle.y:F3}"));
            }
        }
        if (_age < TransitionSeconds) return;
        if (Phase == PerchPhase.Enter) Phase = PerchPhase.Loop;
        if (Phase == PerchPhase.Exit) Phase = PerchPhase.Handoff;
    }

    public void Respond(bool active) => _responding = active;
    public void Accent() => _accent = 1;
    public void SetLiveBias(float energy, float curiosity, float stimulusPulse, bool activityOwnsAttention)
    {
        _liveEnergy = Mathf.Clamp01(energy);
        _liveCuriosity = Mathf.Clamp01(curiosity);
        _stimulusPulse = Mathf.Clamp01(stimulusPulse);
        _activityOwnsAttention = activityOwnsAttention;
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
        float look = _variation.Look;
        float hand = _variation.Hand;
        float shift = _variation.Shift * _variation.Side;
        float lookYaw = _leftYawSign * _variation.Side * (Activity == CompanionActivity.QuietWatch ? 7f : 18f) * look;
        float handPitch = 14f * hand;
        if (Seated)
        {
            float seatSupport = _variation.SupportSide;
            float exitU = Phase == PerchPhase.Exit ? Mathf.Clamp01(_age / TransitionSeconds) : 0f;
            float pushOff = Phase == PerchPhase.Exit ? Mathf.Sin(Mathf.Clamp01(exitU / 0.58f) * Mathf.PI) * _releaseWeight : 0f;
            if (Phase == PerchPhase.Exit)
                frame.LeftFootContact = frame.RightFootContact = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(exitU / 0.45f));

            Vector3 localDown = _hips != null ? _hips.parent.InverseTransformVector(Vector3.down) : Vector3.down;
            Vector3 localSide = _hips != null ? _hips.parent.InverseTransformVector(anatomicalLeft) : anatomicalLeft;
            frame.HipsLocalPosition += (localDown * SeatDrop + localSide * (_height * (.025f * seatSupport + .010f * shift))) * w;
            float seatYaw = 16f * w;
            Quaternion turn = Quaternion.AngleAxis(seatYaw, Vector3.up);
            frame.AddWorldRotation(HumanBodyBones.Hips, Vector3.up, seatYaw);
            right = turn * right;
            forward = turn * forward;
            Leg(frame, right, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 1, w,
                _variation.Side > 0f ? _variation.Swing : _variation.Swing * .18f, seatSupport, shift);
            Leg(frame, right, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, -1, w,
                _variation.Side < 0f ? _variation.Swing : _variation.Swing * .18f, seatSupport, shift);
            float torsoSway = (4f + breath * (1f + 0.35f * _liveEnergy) + 13f * pushOff) * torsoW;
            frame.AddWorldRotation(HumanBodyBones.Spine, right, torsoSway);
            frame.AddWorldRotation(HumanBodyBones.Chest, forward, (-6f * seatSupport - 3f * shift) * torsoW);
            frame.AddWorldRotation(HumanBodyBones.Head, Vector3.up, (-8f + 2f * breath + lookYaw) * headW - 16f * _replyWeight * w);
            frame.AddWorldRotation(HumanBodyBones.Head, right, handPitch * quietHead);
            frame.AddWorldRotation(HumanBodyBones.Head, forward, (.7f * breath + 2.2f * _accent + 2.4f * _stimulusPulse * Mathf.Sin(_loopClock * 1.1f)) * headW);
            float lapShiftL = Mathf.Sin(_loopClock * 0.85f) * (0.008f + 0.008f * _liveEnergy) * pauseEnvelope * (1f - _replyWeight);
            float lapShiftR = Mathf.Sin(_loopClock * 0.72f + 1.4f) * (0.008f + 0.008f * _liveEnergy + 0.006f * _stimulusPulse) * pauseEnvelope * (1f - _replyWeight);
            SeatHand(frame, true, anatomicalLeft, forward, armW, wristW, lapShiftL, pushOff, _variation.Side > 0f ? hand : 0f, seatSupport);
            SeatHand(frame, false, -anatomicalLeft, forward, armW, wristW, lapShiftR, pushOff, _variation.Side < 0f ? hand : 0f, -seatSupport);
            return;
        }

        float support = _variation.SupportSide * w;
        ApplyStandingSupport(frame, forward, anatomicalLeft, support);
        float supportRoll = support * Mathf.Sign(Vector3.Dot(Vector3.Cross(anatomicalLeft, forward), Vector3.up));
        frame.AddWorldRotation(HumanBodyBones.Spine, forward, -4.6f * supportRoll);
        frame.AddWorldRotation(HumanBodyBones.Head, forward, 2.2f * supportRoll);
        float armRestHeight = _variation.ArmRestHeight;
        if (Activity == CompanionActivity.QuietWatch)
        {
            float watchSide = _variation.RestSide;
            frame.AddWorldRotation(HumanBodyBones.Chest, forward, (-4f * watchSide * armRestHeight - 4f * shift) * quietTorso);
            frame.AddWorldRotation(HumanBodyBones.Neck, Vector3.up, (-9f + lookYaw) * quietHead);
            frame.AddWorldRotation(HumanBodyBones.Head, forward, (-7f * watchSide * armRestHeight + breath) * quietHead);
            WatchArms(frame, watchSide > 0f, anatomicalLeft * watchSide, forward, armRestHeight, quietArm, wristW * (1 - _replyWeight));
        }
        else
        {
            frame.AddWorldRotation(HumanBodyBones.Chest, right, (2f + breath) * quietTorso);
            frame.AddWorldRotation(HumanBodyBones.Chest, forward, -5f * shift * quietTorso);
            frame.AddWorldRotation(HumanBodyBones.Head, right, (7f + breath * 2 + _accent * 2 + handPitch) * quietHead);
            frame.AddWorldRotation(HumanBodyBones.Head, Vector3.up, lookYaw * quietHead);
            DivineHand(frame, true, anatomicalLeft, forward, quietArm, wristW * (1 - _replyWeight),
                _variation.Side > 0f ? hand : 0f, shift, _variation.RestSide > 0f ? armRestHeight : .30f);
            DivineHand(frame, false, -anatomicalLeft, forward, quietArm, wristW * (1 - _replyWeight),
                _variation.Side < 0f ? hand : 0f, -shift, _variation.RestSide < 0f ? armRestHeight : .30f);
        }
    }

    private void ApplyStandingSupport(PoseFrame frame, Vector3 forward, Vector3 anatomicalLeft, float support)
    {
        if (Mathf.Abs(support) < .001f || _hips == null ||
            !frame.HasBone(HumanBodyBones.LeftFoot) || !frame.HasBone(HumanBodyBones.RightFoot)) return;

        var left = new StandingLeg(frame, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, forward);
        var right = new StandingLeg(frame, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, forward);
        float span = Mathf.Abs(Vector3.Dot(left.Ankle - right.Ankle, anatomicalLeft));
        float reach = Mathf.Min(.30f * span, .042f * _height);
        Vector3 lateral = anatomicalLeft * (reach * support);
        float drop = Mathf.Max(left.RequiredDrop(lateral), right.RequiredDrop(lateral));
        frame.HipsLocalPosition += _hips.parent.InverseTransformVector(lateral - Vector3.up * drop);
        frame.SolveLeg(0, left.Ankle, left.KneePole, plantedRotation: left.Sole);
        frame.SolveLeg(1, right.Ankle, right.KneePole, plantedRotation: right.Sole);
    }

    private readonly struct StandingLeg
    {
        private readonly Vector3 _hip;
        private readonly float _reach;
        public readonly Vector3 Ankle, KneePole;
        public readonly Quaternion Sole;

        public StandingLeg(PoseFrame frame, HumanBodyBones thigh, HumanBodyBones shin, HumanBodyBones foot, Vector3 forward)
        {
            _hip = Bone(frame, thigh);
            Vector3 knee = Bone(frame, shin);
            Ankle = Bone(frame, foot);
            Sole = frame.WorldRotation(foot);
            _reach = Vector3.Distance(_hip, knee) + Vector3.Distance(knee, Ankle) - .00015f;
            Vector3 originalBend = Vector3.ProjectOnPlane(knee - _hip, Ankle - _hip);
            KneePole = originalBend.sqrMagnitude > .0000001f ? originalBend.normalized : forward;
        }

        public float RequiredDrop(Vector3 hipShift)
        {
            Vector3 reach = _hip + hipShift - Ankle;
            float planar = Vector3.ProjectOnPlane(reach, Vector3.up).sqrMagnitude;
            float availableHeight = Mathf.Sqrt(Mathf.Max(0f, _reach * _reach - planar));
            return Mathf.Max(0f, reach.y - availableHeight);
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
        int side, float w, float swing, float support, float shift)
    {
        float asymmetry = side * (2.2f + 9f * support + 3f * shift);
        float tuck = Mathf.Max(0f, -side * support);
        frame.AddWorldRotation(thigh, axis, (-83f + asymmetry + swing * 3.5f) * w);
        frame.AddWorldRotation(shin, axis, (89f - asymmetry * .6f + 13f * tuck + swing * 15f) * w);
        frame.AddWorldRotation(foot, axis, (10f - 4f * tuck - swing * 5f) * w);
    }

    private void SeatHand(PoseFrame frame, bool left, Vector3 side, Vector3 forward, float armWeight, float wristWeight,
        float lapShift, float pushOff, float examine, float support)
    {
        HumanBodyBones thigh = left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
        HumanBodyBones knee = left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
        Vector3 target = Vector3.Lerp(Bone(frame, thigh), Bone(frame, knee), .46f) + _height *
            (Vector3.up * (.018f - .014f * pushOff) + side * .036f + forward * lapShift);
        Vector3 rail = Bone(frame, HumanBodyBones.Hips) + _height * (side * .14f - Vector3.up * .062f + forward * .04f);
        float railWeight = Mathf.Max(0f, support) * .86f;
        target = Vector3.Lerp(target, rail, railWeight);
        Vector3 fingerDir = forward + Vector3.down * (.18f + .12f * pushOff) - side * (.08f - lapShift * 3f);
        target = ReachInspectionTarget(frame, target, side, forward, examine);
        fingerDir = Vector3.Lerp(fingerDir, Vector3.up + forward * .45f - side * .2f, examine);
        Arm(frame, left, target, side, forward, fingerDir, armWeight * .94f, wristWeight * .88f);
        Vector3 thighAxis = Bone(frame, knee) - Bone(frame, thigh);
        Vector3 lapNormal = Vector3.ProjectOnPlane(Vector3.up + side * .35f, thighAxis).normalized;
        Vector3 normal = Vector3.Slerp(lapNormal, Vector3.up, railWeight);
        PublishHandSupport(frame, left, target, normal, wristWeight * (1f - examine));
    }

    private void DivineHand(PoseFrame frame, bool left, Vector3 side, Vector3 forward,
        float armWeight, float wristWeight, float examine, float settle, float restHeight)
    {
        var upper = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
        var lower = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
        var wrist = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        Vector3 shoulder = Bone(frame, upper);
        Vector3 elbow = Bone(frame, lower);
        float armLength = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, Bone(frame, wrist));
        // Gravity gives an unsupported hand its rest direction. Small weight shifts keep the sides distinct.
        Vector3 hanging = (Vector3.down + side * (.13f + .025f * settle) + forward * (.04f + .14f * restHeight)).normalized;
        Vector3 rest = shoulder + hanging * (armLength * Mathf.Lerp(.967f, .927f, restHeight));
        Vector3 target = ReachInspectionTarget(frame, rest, side, forward, examine);
        Vector3 fingers = Vector3.Lerp(hanging, Vector3.up + forward * .45f - side * .2f, examine);
        Vector3 elbowGuide = Vector3.Lerp(side * .30f - forward * .65f,
            side * .45f + Vector3.down + forward * .15f, examine);
        Arm(frame, left, target, side, forward, fingers, armWeight, wristWeight,
            elbowGuide, Mathf.Lerp(24f, 48f, examine));
    }

    private void WatchArms(PoseFrame frame, bool left, Vector3 side, Vector3 forward, float lift, float weight, float wristWeight)
    {
        var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        var forearm = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
        var otherHand = left ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand;
        Vector3 chin = Bone(frame, HumanBodyBones.Head) + _height *
            (Vector3.down * .049f + side * .054f + forward * .046f);
        Vector3 resting = Bone(frame, hand) + _height * (forward * .048f - side * .030f);
        Vector3 handFacing = Vector3.Lerp(Vector3.down + forward * .3f, Vector3.up - side * .2f, lift);
        Arm(frame, left, Vector3.Lerp(resting, chin, lift), side, forward, handFacing, weight, wristWeight);
        Quaternion headTurn = frame.WorldRotation(HumanBodyBones.Head) *
            Quaternion.Inverse(_standing.WorldRotation(HumanBodyBones.Head));
        PublishHandSupport(frame, left, chin, headTurn * (side + forward * .45f).normalized, lift * lift * wristWeight);

        // The free hand follows the actual elbow only as the other arm rises into a supported pose.
        float support = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.40f, .90f, lift));
        Vector3 elbow = Bone(frame, forearm) + _height * (-side * .024f + Vector3.down * .035f + forward * .023f);
        Vector3 free = Bone(frame, otherHand) + _height * (forward * .037f + side * .034f);
        Vector3 freeFacing = Vector3.Lerp(Vector3.down + forward * .3f, side + forward * .2f, support);
        Arm(frame, !left, Vector3.Lerp(free, elbow, support), -side, forward, freeFacing, weight * .88f, wristWeight * .88f);
        PublishHandSupport(frame, !left, elbow, (Vector3.down - side * .36f).normalized, support * wristWeight);
    }

    private void PublishHandSupport(PoseFrame frame, bool left, Vector3 wristTarget, Vector3 normal, float weight)
    {
        // A visual support plane slightly below the wrist leaves space for the cloth.
        frame.SetHandSupport(left, new PoseFrame.HandSupport(wristTarget,
            wristTarget - normal * (.012f * _height), normal, weight));
    }

    private Vector3 InspectionTarget(PoseFrame frame, Vector3 side, Vector3 forward) => Bone(frame, HumanBodyBones.Chest) +
        _height * (forward * .18f + side * .13f + Vector3.up * .025f);

    private Vector3 ReachInspectionTarget(PoseFrame frame, Vector3 from, Vector3 side, Vector3 forward, float examine)
    {
        if (examine <= 0f) return from;
        Vector3 target = InspectionTarget(frame, side, forward);
        if (_handReach == null) return Vector3.Lerp(from, target, examine);
        float extent = Mathf.Max(examine, _variation.Amount);
        Vector2 style = _handStyle * Mathf.Lerp(.6f, 1f, _liveCuriosity);
        return _handReach.Evaluate(from, Vector3.Lerp(from, target, extent), side, forward, examine / extent, style);
    }

    private float SampleHandStyle() =>
        (float)(_handStyleRandom.NextDouble() + _handStyleRandom.NextDouble() - 1.0) * 1.8f;

    private static void Arm(PoseFrame frame, bool left, Vector3 target, Vector3 side, Vector3 forward,
        Vector3 fingersToward, float weight, float wristWeight, Vector3? elbowGuide = null, float wristBendLimit = 48f)
    {
        var upper = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
        var lower = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
        var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        frame.SolveTwoBone(upper, lower, hand, target,
            elbowGuide ?? side * .45f + Vector3.down + forward * .15f, weight);
        HumanBodyBones fingers = left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal;
        if (!frame.HasBone(fingers)) return;
        Vector3 wrist = Bone(frame, hand);
        Vector3 alongHand = Bone(frame, fingers) - wrist;
        Vector3 forearm = wrist - Bone(frame, lower);
        if (alongHand.sqrMagnitude < 1e-8f || forearm.sqrMagnitude < 1e-8f || fingersToward.sqrMagnitude < 1e-8f) return;
        Vector3 goal = Vector3.RotateTowards(forearm.normalized, fingersToward.normalized, wristBendLimit * Mathf.Deg2Rad, 0f);
        Quaternion align = Quaternion.FromToRotation(alongHand, goal);
        align.ToAngleAxis(out float turn, out Vector3 axis);
        frame.AddWorldRotation(hand, axis, Mathf.Min(turn, 80f) * wristWeight);
    }

    private static Vector3 Bone(PoseFrame frame, HumanBodyBones joint) => frame.WorldMatrix(joint).GetColumn(3);
    private static float Ease(float age) => Mathf.SmoothStep(0, 1, Mathf.Clamp01(age / TransitionSeconds));
}
